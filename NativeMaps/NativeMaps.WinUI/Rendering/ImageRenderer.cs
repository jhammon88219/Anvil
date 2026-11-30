using System.Numerics;
using System.Runtime.InteropServices;
using NativeMaps.Core.Cameras;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Tiles;
using Vortice.D3DCompiler;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace NativeMaps.WinUI.Rendering
{
	/// <summary>
	/// Draws <see cref="MapImage"/>s for image style layers: each mesh, image and palette is uploaded the first time it is
	/// drawn and kept while it is still drawn, so an animation uploads only each new frame's codes.
	/// </summary>
	/// <remarks>
	/// The mesh is in world coordinates, so it is drawn with the world tile's matrix (tile 0/0/0, 1 unit across), once
	/// for each copy of the world the view can show. GPU objects not drawn in a frame are released after it
	/// (<see cref="ReleaseUnused"/>), so a stopped animation frees its frames.
	/// </remarks>
	internal sealed class ImageRenderer : IDisposable
	{
		private readonly ID3D11Device _device;
		private readonly ID3D11VertexShader _vertexShader;
		private readonly ID3D11PixelShader _pixelShader;
		private readonly ID3D11InputLayout _layout;
		private readonly Dictionary<MapImageMesh, GpuMesh> _meshes = new(ReferenceEqualityComparer.Instance);
		private readonly Dictionary<MapImage, GpuTexture> _codes = new(ReferenceEqualityComparer.Instance);
		private readonly Dictionary<IReadOnlyList<ColorRgba>, GpuTexture> _palettes = new(ReferenceEqualityComparer.Instance);
		private long _frame;

		public ImageRenderer(ID3D11Device device, string shaderSource)
		{
			_device = device;
			var vertexCode = Compiler.Compile(shaderSource, "ImageVS", "Map.hlsl", "vs_5_0");
			_vertexShader = device.CreateVertexShader(vertexCode.Span);
			_pixelShader = device.CreatePixelShader(Compiler.Compile(shaderSource, "ImagePS", "Map.hlsl", "ps_5_0").Span);
			_layout = device.CreateInputLayout(
				[
					new InputElementDescription("POSITION", 0, Format.R32G32_Float, 0, 0),
					new InputElementDescription("TEXCOORD", 0, Format.R32G32_Float, 8, 0),
				],
				vertexCode.Span);
		}

		/// <summary>Starts a frame: what is drawn from here on counts as in use.</summary>
		public void BeginFrame() => _frame++;

		/// <summary>
		/// Draws one image with the renderer's constant buffer (its matrix and opacity are set here). The caller has set the
		/// blend and depth-stencil state.
		/// </summary>
		public void Draw(ID3D11DeviceContext context, MapCamera camera, MapImage image, float opacity, ID3D11Buffer constants)
		{
			var mesh = MeshFor(image.Mesh);
			var codes = CodesFor(context, image);
			var palette = PaletteFor(context, image.Palette);

			context.VSSetShader(_vertexShader);
			context.PSSetShader(_pixelShader);
			context.IASetInputLayout(_layout);
			context.IASetVertexBuffer(0, mesh.Vertices, (uint)Marshal.SizeOf<ImageVertex>());
			context.IASetIndexBuffer(mesh.Indices, Format.R32_UInt, 0);
			context.PSSetShaderResource(0, codes.View);
			context.PSSetShaderResource(1, palette.View);

			// The main copy of the world, and the copies either side when the view reaches past the antimeridian.
			var drawConstants = new DrawConstants { Color = new Vector4(1, 1, 1, opacity) };
			foreach (var copy in new[] { 0, -1, 1 })
			{
				drawConstants.TileToClip = camera.GetTileToClip(new VisibleTile(new TileCoord(0, 0, 0), copy), 1);
				context.UpdateSubresource(drawConstants, constants);
				context.DrawIndexed((uint)mesh.Count, 0, 0);
			}
			context.PSSetShaderResource(0, null!);
			context.PSSetShaderResource(1, null!);
		}

		/// <summary>Releases what was not drawn this frame.</summary>
		public void ReleaseUnused()
		{
			Release(_meshes);
			Release(_codes);
			Release(_palettes);
		}

		public void Dispose()
		{
			foreach (var mesh in _meshes.Values) mesh.Dispose();
			foreach (var texture in _codes.Values.Concat(_palettes.Values)) texture.Dispose();
			_meshes.Clear();
			_codes.Clear();
			_palettes.Clear();
			_layout.Dispose();
			_pixelShader.Dispose();
			_vertexShader.Dispose();
		}

		private void Release<TKey, TValue>(Dictionary<TKey, TValue> cache) where TKey : notnull where TValue : IUsed
		{
			foreach (var key in cache.Where(pair => pair.Value.LastUsedFrame != _frame).Select(pair => pair.Key).ToList())
			{
				cache[key].Dispose();
				cache.Remove(key);
			}
		}

		private GpuMesh MeshFor(MapImageMesh mesh)
		{
			if (!_meshes.TryGetValue(mesh, out var gpu))
			{
				var vertices = new ImageVertex[mesh.World.Length];
				for (var i = 0; i < vertices.Length; i++)
					vertices[i] = new ImageVertex(mesh.World[i], mesh.ImageCoordinates[i]);
				var indices = mesh.Indices.ToArray();
				gpu = new GpuMesh(
					_device.CreateBuffer(vertices, BindFlags.VertexBuffer),
					_device.CreateBuffer(indices, BindFlags.IndexBuffer),
					indices.Length);
				_meshes[mesh] = gpu;
			}
			gpu.LastUsedFrame = _frame;
			return gpu;
		}

		private GpuTexture CodesFor(ID3D11DeviceContext context, MapImage image)
		{
			if (!_codes.TryGetValue(image, out var gpu))
			{
				var texture = _device.CreateTexture2D(new Texture2DDescription(
					Format.R8_UNorm, (uint)image.Width, (uint)image.Height, 1, 1, BindFlags.ShaderResource));
				context.UpdateSubresource(image.Codes.Span, texture, 0, (uint)image.Width, 0, new Box(0, 0, 0, image.Width, image.Height, 1));
				gpu = new GpuTexture(texture, _device.CreateShaderResourceView(texture));
				_codes[image] = gpu;
			}
			gpu.LastUsedFrame = _frame;
			return gpu;
		}

		private GpuTexture PaletteFor(ID3D11DeviceContext context, IReadOnlyList<ColorRgba> palette)
		{
			if (!_palettes.TryGetValue(palette, out var gpu))
			{
				var pixels = new byte[256 * 4];
				for (var i = 0; i < 256; i++)
				{
					var c = palette[i];
					pixels[i * 4] = ToByte(c.R);
					pixels[i * 4 + 1] = ToByte(c.G);
					pixels[i * 4 + 2] = ToByte(c.B);
					pixels[i * 4 + 3] = ToByte(c.A);
				}
				var texture = _device.CreateTexture2D(new Texture2DDescription(
					Format.R8G8B8A8_UNorm, 256, 1, 1, 1, BindFlags.ShaderResource));
				context.UpdateSubresource(pixels.AsSpan(), texture, 0, 256 * 4, 0, new Box(0, 0, 0, 256, 1, 1));
				gpu = new GpuTexture(texture, _device.CreateShaderResourceView(texture));
				_palettes[palette] = gpu;
			}
			gpu.LastUsedFrame = _frame;
			return gpu;
		}

		private static byte ToByte(float channel) => (byte)Math.Clamp(MathF.Round(channel * 255), 0, 255);

		[StructLayout(LayoutKind.Sequential)]
		private readonly record struct ImageVertex(Vector2 Position, Vector2 TexCoord);

		private interface IUsed : IDisposable
		{
			long LastUsedFrame { get; }
		}

		private sealed class GpuMesh(ID3D11Buffer vertices, ID3D11Buffer indices, int count) : IUsed
		{
			public ID3D11Buffer Vertices { get; } = vertices;
			public ID3D11Buffer Indices { get; } = indices;
			public int Count { get; } = count;
			public long LastUsedFrame { get; set; }

			public void Dispose()
			{
				Vertices.Dispose();
				Indices.Dispose();
			}
		}

		private sealed class GpuTexture(ID3D11Texture2D texture, ID3D11ShaderResourceView view) : IUsed
		{
			public ID3D11Texture2D Texture { get; } = texture;
			public ID3D11ShaderResourceView View { get; } = view;
			public long LastUsedFrame { get; set; }

			public void Dispose()
			{
				View.Dispose();
				Texture.Dispose();
			}
		}
	}
}
