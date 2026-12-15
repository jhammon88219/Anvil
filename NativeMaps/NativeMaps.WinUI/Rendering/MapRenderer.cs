using System.Numerics;
using System.Reflection;
using NativeMaps.Core.Cameras;
using NativeMaps.Core.Labels;
using NativeMaps.Core.Meshes;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Styles.StyleLayers;
using NativeMaps.Core.Text;
using NativeMaps.Core.Tiles;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace NativeMaps.WinUI.Rendering
{
	/// <summary>
	/// Draws the map with Direct3D 11 and hands each finished frame to a <see cref="MapSurface"/>, the compositor surface
	/// the view shows.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Each frame: clear to the background colour, then for every style layer in order, draw that layer's part of every
	/// tile. Going layer by layer (not tile by tile) keeps a road in one tile above the water in the next.
	/// </para>
	/// <para>
	/// Tiles carry a little geometry past their edges, and a tile still loading is stood in for by its parent (drawn
	/// larger) or its children, so drawn tiles can overlap. Each tile is therefore clipped to the part of the screen it
	/// owns using the stencil buffer, a per-pixel number the GPU can test before drawing: first every tile's square is
	/// drawn into the stencil, numbered so that finer tiles win where they overlap coarser ones; then each tile's
	/// drawing only lands where the stencil holds its own number. This works at any rotation and tilt, where a simple
	/// clipping rectangle cannot.
	/// </para>
	/// <para>
	/// Edges are smoothed with 4x multisampling: the frame is drawn into a multisampled texture and then "resolved"
	/// (averaged) into a plain texture, which is copied into the compositor's surface (that surface cannot be
	/// multisampled, and may be a part of a larger texture).
	/// Everything here must run on one thread, the UI thread.
	/// </para>
	/// </remarks>
	internal sealed class MapRenderer : IDisposable
	{
		private const Format BackBufferFormat = Format.B8G8R8A8_UNorm;
		private const Format StencilFormat = Format.D24_UNorm_S8_UInt;
		private const int MaxGpuTiles = 384;

		// The stencil holds 8 bits, so at most 255 tiles can each own their pixels in one frame.
		private const int MaxFrameTiles = 255;

		// How many zoom levels up to look for a loaded parent to show while a tile loads.
		private const int MaxFallbackLevels = 5;

		private readonly ID3D11Device _device;
		private readonly ID3D11DeviceContext _context;
		private readonly ID3D11VertexShader _fillShader;
		private readonly ID3D11VertexShader _lineShader;
		private readonly ID3D11PixelShader _colorShader;
		private readonly ID3D11VertexShader _circleShader;
		private readonly ID3D11PixelShader _circlePixelShader;
		private readonly ID3D11InputLayout _fillLayout;
		private readonly ID3D11InputLayout _lineLayout;
		private readonly ID3D11InputLayout _circleLayout;
		private readonly ID3D11PixelShader _lineDashShader;
		private readonly ImageRenderer _images;
		private readonly ID3D11VertexShader _fillPatternShader;
		private readonly ID3D11PixelShader _hatchPixelShader;
		private readonly ID3D11VertexShader _iconShader;
		private readonly ID3D11PixelShader _iconPixelShader;
		private readonly ID3D11InputLayout _iconLayout;
		private readonly ID3D11DepthStencilState _anywhere;
		private readonly ID3D11Buffer _constants;
		private readonly ID3D11Buffer _squareVertices;
		private readonly ID3D11Buffer _squareIndices;
		private readonly ID3D11BlendState _blend;
		private readonly ID3D11BlendState _knockout;
		private readonly ID3D11BlendState _noColor;
		private readonly ID3D11DepthStencilState _claimSquare;
		private readonly ID3D11DepthStencilState _insideSquare;
		private readonly ID3D11RasterizerState _rasterizer;
		private readonly int _sampleCount;
		private readonly Dictionary<(string Source, TileCoord Tile), GpuTile> _gpuTiles = new();
		private readonly Dictionary<string, List<FrameTile>> _frameTiles = new();
		private readonly HashSet<VisibleTile> _frameTileSet = new();
		private readonly List<(VisibleTile, TileMesh)> _labelTiles = new();
		private readonly ITextEngine _textEngine;
		private readonly GlyphAtlas _glyphAtlas;
		private readonly LabelPlacer _labelPlacer;
		private readonly TextRenderer _textRenderer;

		private ID3D11Texture2D? _target;
		// The finished frame, single-sampled: _target resolved into it. Null without multisampling, where _target is it.
		private ID3D11Texture2D? _resolved;
		private ID3D11RenderTargetView? _targetView;
		private ID3D11Texture2D? _stencil;
		private ID3D11DepthStencilView? _stencilView;
		private int _pixelWidth;
		private int _pixelHeight;
		private double _pixelsPerDip = 1;
		private long _frame;
		private int _newGpuTiles;

		/// <summary>The last <see cref="Render"/>'s parts (its <c>Total</c> is left for the view to fill in).</summary>
		public MapDrawTimings LastTimings { get; private set; }

		/// <summary>Zoom trace: the sources still waiting for tiles in the last draw, "name=ready/wanted partN bareN" (bare =
		/// tiles with nothing at all drawn in their place, part = only some of their children).</summary>
		internal List<string> TraceWaiting { get; } = new();

		/// <param name="textEngine">Shapes and draws label glyphs.</param>
		/// <param name="glyphAtlas">The label glyphs' distance fields; kept by the caller so it outlives a GPU reset.</param>
		public MapRenderer(ITextEngine textEngine, GlyphAtlas glyphAtlas)
		{
			_textEngine = textEngine;
			_glyphAtlas = glyphAtlas;
			_labelPlacer = new LabelPlacer(textEngine);
			(_device, _context) = CreateDevice();
			// The compositor uses this device too (MapSurface), on its own thread, so every call into it must be guarded.
			using (var multithread = _context.QueryInterface<ID3D11Multithread>())
				multithread.SetMultithreadProtected(true);
			_textRenderer = new TextRenderer(_device, glyphAtlas);

			var source = ReadShaderSource();
			var fillCode = Compiler.Compile(source, "FillVS", "Map.hlsl", "vs_5_0");
			var lineCode = Compiler.Compile(source, "LineVS", "Map.hlsl", "vs_5_0");
			var colorCode = Compiler.Compile(source, "ColorPS", "Map.hlsl", "ps_5_0");
			_fillShader = _device.CreateVertexShader(fillCode.Span);
			_lineShader = _device.CreateVertexShader(lineCode.Span);
			_colorShader = _device.CreatePixelShader(colorCode.Span);
			var circleCode = Compiler.Compile(source, "CircleVS", "Map.hlsl", "vs_5_0");
			var circlePixelCode = Compiler.Compile(source, "CirclePS", "Map.hlsl", "ps_5_0");
			_circleShader = _device.CreateVertexShader(circleCode.Span);
			_circlePixelShader = _device.CreatePixelShader(circlePixelCode.Span);
			_circleLayout = _device.CreateInputLayout(
				[
					new InputElementDescription("POSITION", 0, Format.R32G32_Float, 0, 0),
					new InputElementDescription("CORNER", 0, Format.R32G32_Float, 8, 0),
				],
				circleCode.Span);
			// A hatched fill reads the same vertices as a solid one (POSITION only), so it shares the fill input layout.
			_fillPatternShader = _device.CreateVertexShader(Compiler.Compile(source, "FillPatternVS", "Map.hlsl", "vs_5_0").Span);
			_hatchPixelShader = _device.CreatePixelShader(Compiler.Compile(source, "HatchPS", "Map.hlsl", "ps_5_0").Span);
			var iconCode = Compiler.Compile(source, "IconVS", "Map.hlsl", "vs_5_0");
			var iconPixelCode = Compiler.Compile(source, "IconPS", "Map.hlsl", "ps_5_0");
			_iconShader = _device.CreateVertexShader(iconCode.Span);
			_iconPixelShader = _device.CreatePixelShader(iconPixelCode.Span);
			_iconLayout = _device.CreateInputLayout(
				[
					new InputElementDescription("POSITION", 0, Format.R32G32_Float, 0, 0),
					new InputElementDescription("OFFSET", 0, Format.R32G32_Float, 8, 0),
					new InputElementDescription("COLOR", 0, Format.R32G32B32A32_Float, 16, 0),
				],
				iconCode.Span);

			_fillLayout = _device.CreateInputLayout(
				[new InputElementDescription("POSITION", 0, Format.R32G32_Float, 0, 0)],
				fillCode.Span);
			_lineLayout = _device.CreateInputLayout(
				[
					new InputElementDescription("POSITION", 0, Format.R32G32_Float, 0, 0),
					new InputElementDescription("EXTRUSION", 0, Format.R32G32_Float, 8, 0),
					new InputElementDescription("DISTANCE", 0, Format.R32_Float, 16, 0),
				],
				lineCode.Span);
			_lineDashShader = _device.CreatePixelShader(Compiler.Compile(source, "LineDashPS", "Map.hlsl", "ps_5_0").Span);
			_images = new ImageRenderer(_device, source);

			_constants = _device.CreateBuffer(new BufferDescription(
				(uint)System.Runtime.CompilerServices.Unsafe.SizeOf<DrawConstants>(), BindFlags.ConstantBuffer));

			// A whole tile's square, for claiming its pixels in the stencil.
			const float extent = TileMesh.Extent;
			Vector2[] square = [new(0, 0), new(extent, 0), new(extent, extent), new(0, extent)];
			uint[] squareIndices = [0, 1, 2, 0, 2, 3];
			_squareVertices = _device.CreateBuffer(square, BindFlags.VertexBuffer);
			_squareIndices = _device.CreateBuffer(squareIndices, BindFlags.IndexBuffer);

			// Premultiplied alpha: the pixel shader outputs colour already multiplied by alpha.
			_blend = _device.CreateBlendState(new BlendDescription(Blend.One, Blend.InverseSourceAlpha));
			// A knockout fill (FillStyleLayer.Knockout) REPLACES the pixel, transparency included: source * 1 + destination * 0.
			_knockout = _device.CreateBlendState(new BlendDescription(Blend.One, Blend.Zero));
			var noColor = new BlendDescription(Blend.One, Blend.Zero);
			noColor.RenderTarget[0].RenderTargetWriteMask = ColorWriteEnable.None;
			_noColor = _device.CreateBlendState(noColor);

			// Claiming: write the tile's number wherever it is higher than what is there (finer tiles have higher numbers).
			_claimSquare = _device.CreateDepthStencilState(StencilState(ComparisonFunction.Greater, StencilOperation.Replace));
			// Drawing: only where the stencil holds this tile's own number.
			_insideSquare = _device.CreateDepthStencilState(StencilState(ComparisonFunction.Equal, StencilOperation.Keep));
			// Dots: anywhere, ignoring the stencil. Each dot comes only from the tile that owns its point, and is drawn whole
			// even where it pokes over that tile's edge.
			var anywhere = StencilState(ComparisonFunction.Always, StencilOperation.Keep);
			anywhere.StencilEnable = false;
			_anywhere = _device.CreateDepthStencilState(anywhere);

			_rasterizer = _device.CreateRasterizerState(new RasterizerDescription(CullMode.None, FillMode.Solid)
			{
				MultisampleEnable = true,
			});

			_sampleCount = _device.CheckMultisampleQualityLevels(BackBufferFormat, 4) > 0 &&
				_device.CheckMultisampleQualityLevels(StencilFormat, 4) > 0 ? 4 : 1;
		}

		/// <summary>Drops cached text measurements, after a font is replaced.</summary>
		public void ForgetShapedText() => _labelPlacer.ClearCache();

		/// <summary>The Direct3D device, for the <see cref="MapSurface"/> the frames are handed to.</summary>
		public ID3D11Device Device => _device;

		/// <summary>
		/// Sizes the frame: <paramref name="pixelWidth"/> by <paramref name="pixelHeight"/> physical pixels, at
		/// <paramref name="pixelsPerDip"/> physical pixels per device-independent pixel (1.5 at 150%). Call before the
		/// first <see cref="Render"/>.
		/// </summary>
		public void Resize(int pixelWidth, int pixelHeight, double pixelsPerDip)
		{
			pixelWidth = Math.Max(1, pixelWidth);
			pixelHeight = Math.Max(1, pixelHeight);
			if (_target == null || pixelWidth != _pixelWidth || pixelHeight != _pixelHeight)
			{
				DisposeTargets();
				_context.ClearState();
				_context.Flush();
				_pixelWidth = pixelWidth;
				_pixelHeight = pixelHeight;
				CreateTargets();
			}
			_pixelsPerDip = pixelsPerDip;
		}

		/// <summary>
		/// Draws one frame from <paramref name="sources"/> (one tile cache per named source, each built for
		/// <paramref name="style"/>) into each of <paramref name="panes"/>, and hands it to <paramref name="surface"/>.
		/// Returns false if the GPU was lost (driver update, sleep) and the renderer must be recreated.
		/// </summary>
		/// <remarks>
		/// Every pane is the same size and shows the same camera, so the tiles are gathered and the labels placed once, then
		/// the layers are drawn once per pane with the GPU's viewport moved onto that pane. The gaps between panes keep the
		/// background colour.
		/// </remarks>
		public bool Render(MapCamera camera, MapStyle style, IReadOnlyList<TileMeshCache> sources, IReadOnlyList<PaneDraw> panes,
			MapSurface surface)
		{
			if (_targetView == null || _target == null || _stencilView == null)
				return true;
			_frame++;
			_newGpuTiles = 0;
			var started = System.Diagnostics.Stopwatch.GetTimestamp();

			_context.OMSetRenderTargets(_targetView, _stencilView);
			_context.ClearRenderTargetView(_targetView, BackgroundColor(style, camera.Zoom));

			foreach (var list in _frameTiles.Values)
				list.Clear();
			TraceWaiting.Clear(); // zoom trace
			foreach (var source in sources)
				CollectTiles(camera, source);
			var tilesDone = System.Diagnostics.Stopwatch.GetTimestamp();

			_images.BeginFrame();
			var labels = PlaceLabels(camera, style);
			var (labelsBelow, labelsAbove) = SplitLabels(labels);
			var labelsDone = System.Diagnostics.Stopwatch.GetTimestamp();
			foreach (var pane in panes)
			{
				SetCommonState(pane);
				DrawLayers(camera, style, aboveLabels: false, pane.Hidden);
				DrawLabels(camera, labelsBelow, pane.Hidden);
				// Layers that must cover the labels (a mask, say). The text renderer leaves its own state set, so restore ours.
				SetCommonState(pane);
				DrawLayers(camera, style, aboveLabels: true, pane.Hidden);
				// Text that belongs to those layers (a marker's name on its marker) goes on top of them.
				if (labelsAbove.Count > 0)
					DrawLabels(camera, labelsAbove, pane.Hidden);
			}
			TrimGpuTiles();
			_images.ReleaseUnused();
			var layersDone = System.Diagnostics.Stopwatch.GetTimestamp();

			if (_resolved != null)
				_context.ResolveSubresource(_resolved, 0, _target, 0, BackBufferFormat);
			// A frame the surface could not take (the GPU was reset) is skipped; the check below starts again.
			surface.Draw(_context, _resolved ?? _target);
			var presentDone = System.Diagnostics.Stopwatch.GetTimestamp();
			LastTimings = new MapDrawTimings(TimeSpan.Zero,
				System.Diagnostics.Stopwatch.GetElapsedTime(started, tilesDone),
				System.Diagnostics.Stopwatch.GetElapsedTime(tilesDone, labelsDone),
				System.Diagnostics.Stopwatch.GetElapsedTime(labelsDone, layersDone),
				System.Diagnostics.Stopwatch.GetElapsedTime(layersDone, presentDone), _newGpuTiles);
			return _device.DeviceRemovedReason.Success;
		}

		public void Dispose()
		{
			foreach (var tile in _gpuTiles.Values)
				tile.Dispose();
			_gpuTiles.Clear();
			_textRenderer.Dispose();
			DisposeTargets();
			_rasterizer.Dispose();
			_anywhere.Dispose();
			_insideSquare.Dispose();
			_claimSquare.Dispose();
			_noColor.Dispose();
			_blend.Dispose();
			_knockout.Dispose();
			_squareIndices.Dispose();
			_squareVertices.Dispose();
			_constants.Dispose();
			_iconLayout.Dispose();
			_iconPixelShader.Dispose();
			_iconShader.Dispose();
			_hatchPixelShader.Dispose();
			_fillPatternShader.Dispose();
			_lineDashShader.Dispose();
			_images.Dispose();
			_circleLayout.Dispose();
			_lineLayout.Dispose();
			_fillLayout.Dispose();
			_circlePixelShader.Dispose();
			_circleShader.Dispose();
			_colorShader.Dispose();
			_lineShader.Dispose();
			_fillShader.Dispose();
			_context.ClearState();
			_context.Flush();
			_context.Dispose();
			_device.Dispose();
		}

		private static (ID3D11Device, ID3D11DeviceContext) CreateDevice()
		{
			FeatureLevel[] levels = [FeatureLevel.Level_11_1, FeatureLevel.Level_11_0, FeatureLevel.Level_10_1, FeatureLevel.Level_10_0];
			// BGRA support lets the device share surfaces with the Windows compositor. If no GPU driver can be used,
			// WARP (Microsoft's software rasterizer) still draws the map, slowly.
			foreach (var driver in new[] { DriverType.Hardware, DriverType.Warp })
			{
				var result = D3D11.D3D11CreateDevice(null, driver, DeviceCreationFlags.BgraSupport, levels, out var device, out _, out var context);
				if (result.Success && device != null && context != null)
					return (device, context);
			}
			throw new InvalidOperationException("Direct3D 11 is not available on this computer.");
		}

		private static string ReadShaderSource()
		{
			const string name = "NativeMaps.WinUI.Rendering.Shaders.Map.hlsl";
			using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
				?? throw new InvalidOperationException($"The shader resource {name} is missing from the assembly.");
			using var reader = new StreamReader(stream);
			return reader.ReadToEnd();
		}

		private static DepthStencilDescription StencilState(ComparisonFunction test, StencilOperation onPass)
		{
			var face = new DepthStencilOperationDescription
			{
				StencilFailOp = StencilOperation.Keep,
				StencilDepthFailOp = StencilOperation.Keep,
				StencilPassOp = onPass,
				StencilFunc = test,
			};
			return new DepthStencilDescription
			{
				DepthEnable = false,
				DepthWriteMask = DepthWriteMask.Zero,
				DepthFunc = ComparisonFunction.Always,
				StencilEnable = true,
				StencilReadMask = 0xFF,
				StencilWriteMask = 0xFF,
				FrontFace = face,
				BackFace = face,
			};
		}

		private void CreateTargets()
		{
			_target = _device.CreateTexture2D(new Texture2DDescription(
				BackBufferFormat, (uint)_pixelWidth, (uint)_pixelHeight, 1, 1, BindFlags.RenderTarget,
				ResourceUsage.Default, CpuAccessFlags.None, (uint)_sampleCount, 0));
			_targetView = _device.CreateRenderTargetView(_target);
			_stencil = _device.CreateTexture2D(new Texture2DDescription(
				StencilFormat, (uint)_pixelWidth, (uint)_pixelHeight, 1, 1, BindFlags.DepthStencil,
				ResourceUsage.Default, CpuAccessFlags.None, (uint)_sampleCount, 0));
			_stencilView = _device.CreateDepthStencilView(_stencil);
			if (_sampleCount > 1)
			{
				_resolved = _device.CreateTexture2D(new Texture2DDescription(
					BackBufferFormat, (uint)_pixelWidth, (uint)_pixelHeight, 1, 1, BindFlags.ShaderResource,
					ResourceUsage.Default, CpuAccessFlags.None, 1, 0));
			}
		}

		private void DisposeTargets()
		{
			_stencilView?.Dispose();
			_stencil?.Dispose();
			_targetView?.Dispose();
			_target?.Dispose();
			_resolved?.Dispose();
			_resolved = null;
			_stencilView = null;
			_stencil = null;
			_targetView = null;
			_target = null;
		}

		private static Color4 BackgroundColor(MapStyle style, double zoom)
		{
			foreach (var layer in style.Layers)
			{
				if (layer is BackgroundStyleLayer background && background.IsVisibleAt(zoom))
				{
					// Premultiplied, like everything drawn: a see-through background lets what is behind the map show.
					var c = background.Color;
					var a = Math.Clamp(c.A, 0, 1);
					return new Color4(c.R * a, c.G * a, c.B * a, a);
				}
			}
			return new Color4(0.9f, 0.9f, 0.9f, 1);
		}

		// Picks what to draw from one source: every visible tile that is ready, and for each one still loading, its
		// loaded children and nearest loaded parent as stand-ins. Asking the cache for a visible tile also starts loading it.
		private void CollectTiles(MapCamera camera, TileMeshCache tiles)
		{
			if (!_frameTiles.TryGetValue(tiles.SourceName, out var frameTiles))
				_frameTiles[tiles.SourceName] = frameTiles = new List<FrameTile>();
			_frameTileSet.Clear();
			int wanted = 0, ready = 0, part = 0, bare = 0; // zoom trace

			foreach (var visible in camera.GetVisibleTiles(tiles.Source.MinZoom, tiles.Source.MaxZoom))
			{
				wanted++; // zoom trace
				if (tiles.TryGet(visible.Tile, out var mesh))
				{
					ready++; // zoom trace
					// Added even when empty, so a blank tile still hides the parent behind it.
					AddFrameTile(frameTiles, tiles.SourceName, visible, mesh);
					continue;
				}

				// Zooming out: the finer tiles from before may still be loaded.
				var tile = visible.Tile;
				var (children, hasParent) = (0, false); // zoom trace
				if (tile.Z < TileCoord.MaxZoom)
				{
					for (var child = 0; child < 4; child++)
					{
						var childTile = new TileCoord(tile.Z + 1, tile.X * 2 + (child & 1), tile.Y * 2 + (child >> 1));
						if (tiles.TryPeek(childTile, out var childMesh))
						{
							AddFrameTile(frameTiles, tiles.SourceName, visible with { Tile = childTile }, childMesh);
							children++; // zoom trace
						}
					}
				}

				// Zooming in, or filling whatever the children do not cover: the nearest loaded parent, drawn larger.
				for (var up = 1; up <= MaxFallbackLevels && tile.Z - up >= 0; up++)
				{
					var parent = new TileCoord(tile.Z - up, tile.X >> up, tile.Y >> up);
					if (tiles.TryPeek(parent, out var parentMesh))
					{
						AddFrameTile(frameTiles, tiles.SourceName, visible with { Tile = parent }, parentMesh);
						hasParent = true; // zoom trace
						break;
					}
				}
				// zoom trace
				if (!hasParent && children == 0) bare++;
				else if (!hasParent && children < 4) part++;
			}
			if (MapTrace.Sink != null && ready < wanted) // zoom trace
				TraceWaiting.Add($"{tiles.SourceName}={ready}/{wanted} part{part} bare{bare}");

			// Coarse tiles first, so finer tiles get the higher stencil numbers and win where they overlap.
			frameTiles.Sort((a, b) => a.Visible.Tile.Z.CompareTo(b.Visible.Tile.Z));
			for (var i = 0; i < frameTiles.Count; i++)
				frameTiles[i] = frameTiles[i] with { StencilNumber = (uint)(i + 1) };
		}

		private void AddFrameTile(List<FrameTile> frameTiles, string source, VisibleTile visible, TileMesh mesh)
		{
			if (frameTiles.Count >= MaxFrameTiles || !_frameTileSet.Add(visible))
				return;
			if (!_gpuTiles.TryGetValue((source, visible.Tile), out var gpu) || !ReferenceEquals(gpu.Mesh, mesh))
			{
				gpu?.Dispose();
				gpu = new GpuTile(_device, mesh);
				_newGpuTiles++;
				_gpuTiles[(source, visible.Tile)] = gpu;
			}
			gpu.LastUsedFrame = _frame;
			frameTiles.Add(new FrameTile(visible, gpu, 0));
		}

		private void SetCommonState(PaneDraw pane)
		{
			_context.RSSetViewport(new Viewport(pane.X, pane.Y, Math.Max(1, pane.Width), Math.Max(1, pane.Height)));
			_context.RSSetState(_rasterizer);
			_context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
			_context.VSSetConstantBuffer(0, _constants);
			_context.PSSetConstantBuffer(0, _constants);
			_context.PSSetShader(_colorShader);
		}

		// Clears the stencil and writes each of one source's tiles' numbers into it over its square, without touching the
		// colour. Tiles of different sources overlap completely, so each source claims the stencil afresh before its layers.
		private void ClaimTileSquares(MapCamera camera, List<FrameTile> frameTiles)
		{
			_context.ClearDepthStencilView(_stencilView!, DepthStencilClearFlags.Stencil, 1, 0);
			_context.OMSetBlendState(_noColor);
			_context.VSSetShader(_fillShader);
			_context.IASetInputLayout(_fillLayout);
			_context.IASetVertexBuffer(0, _squareVertices, (uint)System.Runtime.CompilerServices.Unsafe.SizeOf<Vector2>());
			_context.IASetIndexBuffer(_squareIndices, Format.R32_UInt, 0);

			var constants = new DrawConstants();
			foreach (var frameTile in frameTiles)
			{
				constants.TileToClip = camera.GetTileToClip(frameTile.Visible, TileMesh.Extent);
				_context.UpdateSubresource(constants, _constants);
				_context.OMSetDepthStencilState(_claimSquare, frameTile.StencilNumber);
				_context.DrawIndexed(6, 0, 0);
			}
		}

		// One pass over the style's fills and lines: those drawn in their place (under the labels), or those marked
		// DrawsAboveLabels (over them).
		private void DrawLayers(MapCamera camera, MapStyle style, bool aboveLabels, IReadOnlySet<string>? hidden)
		{
			var zoom = camera.Zoom;
			var constants = new DrawConstants();
			string? claimedSource = null;

			for (var styleIndex = 0; styleIndex < style.Layers.Count; styleIndex++)
			{
				var layer = style.Layers[styleIndex];
				if (layer.DrawsAboveLabels != aboveLabels || !layer.IsVisibleAt(zoom) || hidden?.Contains(layer.Id) == true)
					continue;
				if (layer is ImageStyleLayer { Image: { } image } imageLayer)
				{
					// Not tiled: drawn whole, anywhere (no tile squares to keep to).
					var imageOpacity = (float)Math.Clamp(imageLayer.Opacity.Evaluate(zoom), 0, 1);
					if (imageOpacity > 0)
					{
						_context.OMSetBlendState(_blend);
						_context.OMSetDepthStencilState(_anywhere, 0);
						_images.Draw(_context, camera, image, imageOpacity, _constants);
					}
					continue;
				}
				if (layer is not (FillStyleLayer or LineStyleLayer or CircleStyleLayer or IconStyleLayer))
					continue;
				var source = ((SourceStyleLayer)layer).Source;
				if (!_frameTiles.TryGetValue(source, out var frameTiles) || frameTiles.Count == 0)
					continue;
				if (source != claimedSource)
				{
					ClaimTileSquares(camera, frameTiles);
					claimedSource = source;
				}
				_context.OMSetBlendState(_blend);

				TileMeshDrawKind kind;
				FillHatch? hatch = null;
				switch (layer)
				{
					case FillStyleLayer fill:
						kind = TileMeshDrawKind.Fill;
						if (fill.Knockout)
							_context.OMSetBlendState(_knockout);
						constants.Color = ToVector(fill.Color, fill.Opacity.Evaluate(zoom));
						constants.HalfWidth = 0;
						hatch = fill.Hatch is { Lines: not HatchLines.None, TileSize: > 0, LineWidth: > 0 } ? fill.Hatch : null;
						constants.PatternTile = hatch?.TileSize ?? 0;
						constants.PatternWidth = hatch?.LineWidth ?? 0;
						constants.PatternLines = hatch is null ? 0 : (float)(int)hatch.Lines;
						constants.PatternStretch = (float)HatchZoom.Stretch(camera.Zoom);
						_context.VSSetShader(hatch is null ? _fillShader : _fillPatternShader);
						_context.PSSetShader(hatch is null ? _colorShader : _hatchPixelShader);
						_context.IASetInputLayout(_fillLayout);
						break;
					case LineStyleLayer line:
						kind = TileMeshDrawKind.Line;
						constants.Color = ToVector(line.Color, line.Opacity.Evaluate(zoom));
						constants.HalfWidth = (float)(line.OuterWidthAt(zoom) / 2);
						var dashCount = Math.Min(line.Dashes?.Count ?? 0, 4);
						constants.DashCount = dashCount;
						constants.Dashes = new Vector4(
							dashCount > 0 ? line.Dashes![0] : 0, dashCount > 1 ? line.Dashes![1] : 0,
							dashCount > 2 ? line.Dashes![2] : 0, dashCount > 3 ? line.Dashes![3] : 0);
						_context.VSSetShader(_lineShader);
						_context.PSSetShader(dashCount >= 2 ? _lineDashShader : _colorShader);
						_context.IASetInputLayout(_lineLayout);
						break;
					case CircleStyleLayer circle:
					{
						kind = TileMeshDrawKind.Circle;
						var opacity = circle.Opacity.Evaluate(zoom);
						constants.Color = ToVector(circle.Color, opacity);
						constants.StrokeColor = ToVector(circle.StrokeColor, opacity);
						constants.Radius = (float)Math.Max(0, circle.Radius.Evaluate(zoom));
						constants.StrokeWidth = (float)Math.Max(0, circle.StrokeWidth.Evaluate(zoom));
						_context.VSSetShader(_circleShader);
						_context.PSSetShader(_circlePixelShader);
						_context.IASetInputLayout(_circleLayout);
						break;
					}
					case IconStyleLayer icon:
						kind = TileMeshDrawKind.Icon;
						// The icon's own colours are in its vertices; the constant colour only carries the layer's opacity.
						constants.Color = new Vector4(1, 1, 1, (float)Math.Clamp(icon.Opacity.Evaluate(zoom), 0, 1));
						constants.IconOnScreen = icon.Alignment == IconAlignment.Viewport ? 1 : 0;
						constants.ViewportSize = new Vector2((float)camera.ViewportWidth, (float)camera.ViewportHeight);
						_context.VSSetShader(_iconShader);
						_context.PSSetShader(_iconPixelShader);
						_context.IASetInputLayout(_iconLayout);
						break;
					default:
						continue;
				}
				// Important: a KNOCKOUT fill is never invisible, however transparent its colour: it replaces what is under it,
				// so a fully transparent one clears those pixels. Anvil's state isolation mask and its lakes over land are
				// knockouts in the water colour, which is fully transparent at a 0% Water tint; skipping them there drew the
				// map straight through the mask (2026-12-06).
				var invisible = kind switch
				{
					TileMeshDrawKind.Line => constants.Color.W <= 0 || constants.HalfWidth <= 0,
					TileMeshDrawKind.Circle => (constants.Color.W <= 0 || constants.Radius <= 0) && (constants.StrokeColor.W <= 0 || constants.StrokeWidth <= 0),
					_ => constants.Color.W <= 0 && layer is not FillStyleLayer { Knockout: true },
				};
				if (invisible)
					continue;

				foreach (var frameTile in frameTiles)
				{
					var gpu = frameTile.Gpu;
					if (!TryFindDraw(gpu.Mesh, styleIndex, out var draw))
						continue;

					constants.TileToClip = camera.GetTileToClip(frameTile.Visible, TileMesh.Extent);
					constants.TileUnitsPerPixel = (float)camera.GetTileUnitsPerPixel(frameTile.Visible, TileMesh.Extent);
					if (hatch != null)
						constants.PatternOrigin = PatternOrigin(camera, frameTile.Visible, hatch.TileSize);
					_context.UpdateSubresource(constants, _constants);

					switch (kind)
					{
						case TileMeshDrawKind.Fill:
							_context.OMSetDepthStencilState(_insideSquare, frameTile.StencilNumber);
							_context.IASetVertexBuffer(0, gpu.FillVertices!, (uint)System.Runtime.CompilerServices.Unsafe.SizeOf<Vector2>());
							_context.IASetIndexBuffer(gpu.FillIndices!, Format.R32_UInt, 0);
							break;
						case TileMeshDrawKind.Line:
							_context.OMSetDepthStencilState(_insideSquare, frameTile.StencilNumber);
							_context.IASetVertexBuffer(0, gpu.LineVertices!, (uint)GpuTile.LineVertexStride);
							_context.IASetIndexBuffer(gpu.LineIndices!, Format.R32_UInt, 0);
							break;
						case TileMeshDrawKind.Circle:
							_context.OMSetDepthStencilState(_anywhere, 0);
							_context.IASetVertexBuffer(0, gpu.CircleVertices!, (uint)GpuTile.CircleVertexStride);
							_context.IASetIndexBuffer(gpu.CircleIndices!, Format.R32_UInt, 0);
							break;
						default:
							_context.OMSetDepthStencilState(_anywhere, 0);
							_context.IASetVertexBuffer(0, gpu.IconVertices!, (uint)GpuTile.IconVertexStride);
							_context.IASetIndexBuffer(gpu.IconIndices!, Format.R32_UInt, 0);
							break;
					}
					_context.DrawIndexed((uint)draw.IndexCount, (uint)draw.IndexStart, 0);
				}
			}
		}

		// Labels go on top of every layer. Placement uses this frame's tiles, stand-ins included, so names show while
		// finer tiles load; each label is taken only from the tile that owns its point, so none appears twice. Every pane
		// shows the same camera, so they are placed once a frame and drawn in each pane.
		private IReadOnlyList<PlacedLabel> PlaceLabels(MapCamera camera, MapStyle style)
		{
			_labelTiles.Clear();
			foreach (var frameTiles in _frameTiles.Values)
			{
				foreach (var frameTile in frameTiles)
					_labelTiles.Add((frameTile.Visible, frameTile.Gpu.Mesh));
			}
			return _labelPlacer.Place(camera, style, _labelTiles);
		}

		// The labels drawn in their place (under the layers marked DrawsAboveLabels) and those whose layer is marked so too
		// (drawn last, over those layers). Most styles mark none, and then the list is handed on as it is.
		private (IReadOnlyList<PlacedLabel> Below, IReadOnlyList<PlacedLabel> Above) SplitLabels(IReadOnlyList<PlacedLabel> labels)
		{
			var any = false;
			foreach (var label in labels)
			{
				if (label.Layer.DrawsAboveLabels)
				{
					any = true;
					break;
				}
			}
			if (!any)
				return (labels, Array.Empty<PlacedLabel>());
			var below = new List<PlacedLabel>(labels.Count);
			var above = new List<PlacedLabel>();
			foreach (var label in labels)
				(label.Layer.DrawsAboveLabels ? above : below).Add(label);
			return (below, above);
		}

		private void DrawLabels(MapCamera camera, IReadOnlyList<PlacedLabel> labels, IReadOnlySet<string>? hidden)
		{
			if (hidden is { Count: > 0 } && labels.Any(label => hidden.Contains(label.Layer.Id)))
				labels = labels.Where(label => !hidden.Contains(label.Layer.Id)).ToList();
			_textRenderer.Draw(_context, labels, _glyphAtlas, _textEngine, camera.ViewportWidth, camera.ViewportHeight, _pixelsPerDip);
		}

		// Where a tile's top-left corner falls in a hatch pattern: its place in map pixels at the whole zoom level below the
		// view's, modulo the repeat (HatchZoom). Worked out in doubles, so the shader adds only a small number and the lines
		// join exactly across tile seams at any zoom.
		private static Vector2 PatternOrigin(MapCamera camera, VisibleTile visible, float repeat)
		{
			var tilesPerSide = (double)(1L << visible.Tile.Z);
			var (x, y) = HatchZoom.Phase(visible.Tile.X / tilesPerSide, visible.Tile.Y / tilesPerSide,
				camera.Zoom, camera.WorldSize, repeat);
			return new Vector2((float)x, (float)y);
		}

		private static bool TryFindDraw(TileMesh mesh, int styleIndex, out TileMeshDraw draw)
		{
			foreach (var candidate in mesh.Draws)
			{
				if (candidate.StyleLayerIndex == styleIndex)
				{
					draw = candidate;
					return true;
				}
			}
			draw = default;
			return false;
		}

		private static Vector4 ToVector(ColorRgba color, double opacity) =>
			new(color.R, color.G, color.B, (float)(color.A * Math.Clamp(opacity, 0, 1)));

		// Releases the GPU buffers of the tiles drawn least recently once there are too many.
		private void TrimGpuTiles()
		{
			if (_gpuTiles.Count <= MaxGpuTiles)
				return;
			foreach (var (key, gpu) in _gpuTiles.OrderBy(pair => pair.Value.LastUsedFrame).Take(_gpuTiles.Count - MaxGpuTiles).ToList())
			{
				if (gpu.LastUsedFrame == _frame)
					break;
				gpu.Dispose();
				_gpuTiles.Remove(key);
			}
		}

		// A tile drawn this frame: where, its GPU buffers, and the stencil number that marks the pixels it owns.
		private readonly record struct FrameTile(VisibleTile Visible, GpuTile Gpu, uint StencilNumber);
	}

	/// <summary>
	/// One pane to draw the map into: its place on the frame in physical pixels, and the ids of style layers it leaves
	/// out (null for none).
	/// </summary>
	internal readonly record struct PaneDraw(int X, int Y, int Width, int Height, IReadOnlySet<string>? Hidden);
}
