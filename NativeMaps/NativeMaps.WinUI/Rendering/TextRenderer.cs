using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using NativeMaps.Core.Labels;
using NativeMaps.Core.Text;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace NativeMaps.WinUI.Rendering
{
	/// <summary>
	/// Draws the frame's placed labels on top of the map: one quad per glyph, textured from the glyph atlas, which it
	/// keeps in step on the GPU by uploading only the rows that changed.
	/// </summary>
	internal sealed class TextRenderer : IDisposable
	{
		private readonly ID3D11Device _device;
		private readonly ID3D11VertexShader _vertexShader;
		private readonly ID3D11PixelShader _pixelShader;
		private readonly ID3D11InputLayout _layout;
		private readonly ID3D11Buffer _constants;
		private readonly ID3D11Texture2D _atlasTexture;
		private readonly ID3D11ShaderResourceView _atlasView;
		private readonly ID3D11SamplerState _sampler;
		private readonly ID3D11BlendState _blend;
		private readonly ID3D11DepthStencilState _noStencil;
		private readonly List<TextVertex> _vertices = new();
		private readonly List<uint> _indices = new();
		private ID3D11Buffer? _vertexBuffer;
		private ID3D11Buffer? _indexBuffer;
		private int _vertexCapacity;
		private int _indexCapacity;

		public TextRenderer(ID3D11Device device, GlyphAtlas atlas)
		{
			_device = device;
			var source = ReadShaderSource();
			var vertexCode = Compiler.Compile(source, "TextVS", "Text.hlsl", "vs_5_0");
			var pixelCode = Compiler.Compile(source, "TextPS", "Text.hlsl", "ps_5_0");
			_vertexShader = device.CreateVertexShader(vertexCode.Span);
			_pixelShader = device.CreatePixelShader(pixelCode.Span);
			_layout = device.CreateInputLayout(
				[
					new InputElementDescription("POSITION", 0, Format.R32G32_Float, 0, 0),
					new InputElementDescription("TEXCOORD", 0, Format.R32G32_Float, 8, 0),
					new InputElementDescription("COLOR", 0, Format.R32G32B32A32_Float, 16, 0),
					new InputElementDescription("COLOR", 1, Format.R32G32B32A32_Float, 32, 0),
					new InputElementDescription("FIELDPERPIXEL", 0, Format.R32_Float, 48, 0),
					new InputElementDescription("HALOWIDTH", 0, Format.R32_Float, 52, 0),
				],
				vertexCode.Span);

			_constants = device.CreateBuffer(new BufferDescription(16, BindFlags.ConstantBuffer));

			_atlasTexture = device.CreateTexture2D(new Texture2DDescription(
				Format.R8_UNorm, (uint)atlas.Width, (uint)atlas.Height, 1, 1, BindFlags.ShaderResource));
			_atlasView = device.CreateShaderResourceView(_atlasTexture);
			_sampler = device.CreateSamplerState(SamplerDescription.LinearClamp);

			_blend = device.CreateBlendState(new BlendDescription(Blend.One, Blend.InverseSourceAlpha));
			_noStencil = device.CreateDepthStencilState(DepthStencilDescription.None);

			// A new GPU texture starts empty: send the whole atlas next frame.
			atlas.Clear();
		}

		/// <summary>Draws <paramref name="labels"/>. The render target, viewport and rasterizer state must already be set.</summary>
		public void Draw(ID3D11DeviceContext context, IReadOnlyList<PlacedLabel> labels, GlyphAtlas atlas, ITextEngine engine, double viewportWidth, double viewportHeight, double pixelsPerDip)
		{
			_vertices.Clear();
			_indices.Clear();
			if (!LabelGeometry.Build(labels, atlas, engine, _vertices, _indices))
			{
				// The atlas filled up: start it afresh with only what this frame needs.
				atlas.Clear();
				_vertices.Clear();
				_indices.Clear();
				LabelGeometry.Build(labels, atlas, engine, _vertices, _indices);
			}

			UploadAtlas(context, atlas);
			if (_indices.Count == 0)
				return;
			UploadGeometry(context);

			var constants = new TextConstants
			{
				ViewportSize = new Vector2((float)viewportWidth, (float)viewportHeight),
				PixelsPerDip = (float)pixelsPerDip,
			};
			context.UpdateSubresource(constants, _constants);

			context.OMSetBlendState(_blend);
			context.OMSetDepthStencilState(_noStencil);
			context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
			context.IASetInputLayout(_layout);
			context.IASetVertexBuffer(0, _vertexBuffer!, (uint)Marshal.SizeOf<TextVertex>());
			context.IASetIndexBuffer(_indexBuffer!, Format.R32_UInt, 0);
			context.VSSetShader(_vertexShader);
			context.VSSetConstantBuffer(0, _constants);
			context.PSSetShader(_pixelShader);
			context.PSSetConstantBuffer(0, _constants);
			context.PSSetShaderResource(0, _atlasView);
			context.PSSetSampler(0, _sampler);
			context.DrawIndexed((uint)_indices.Count, 0, 0);
		}

		public void Dispose()
		{
			_indexBuffer?.Dispose();
			_vertexBuffer?.Dispose();
			_noStencil.Dispose();
			_blend.Dispose();
			_sampler.Dispose();
			_atlasView.Dispose();
			_atlasTexture.Dispose();
			_constants.Dispose();
			_layout.Dispose();
			_pixelShader.Dispose();
			_vertexShader.Dispose();
		}

		private void UploadAtlas(ID3D11DeviceContext context, GlyphAtlas atlas)
		{
			if (!atlas.TakeDirtyRows(out var top, out var bottom))
				return;
			var rows = bottom - top + 1;
			var region = new Box(0, top, 0, atlas.Width, bottom + 1, 1);
			context.UpdateSubresource(atlas.Pixels.AsSpan(top * atlas.Width, rows * atlas.Width), _atlasTexture, 0, (uint)atlas.Width, 0, region);
		}

		// Vertex and index buffers grow to fit the busiest frame so far, then are refilled each frame.
		private void UploadGeometry(ID3D11DeviceContext context)
		{
			if (_vertices.Count > _vertexCapacity)
			{
				_vertexBuffer?.Dispose();
				_vertexCapacity = Math.Max(_vertices.Count, _vertexCapacity * 2);
				_vertexBuffer = _device.CreateBuffer(new BufferDescription((uint)(_vertexCapacity * Marshal.SizeOf<TextVertex>()), BindFlags.VertexBuffer));
			}
			if (_indices.Count > _indexCapacity)
			{
				_indexBuffer?.Dispose();
				_indexCapacity = Math.Max(_indices.Count, _indexCapacity * 2);
				_indexBuffer = _device.CreateBuffer(new BufferDescription((uint)(_indexCapacity * sizeof(uint)), BindFlags.IndexBuffer));
			}

			var vertexBytes = _vertices.Count * Marshal.SizeOf<TextVertex>();
			context.UpdateSubresource(CollectionsMarshal.AsSpan(_vertices), _vertexBuffer!, 0, 0, 0, new Box(0, 0, 0, vertexBytes, 1, 1));
			context.UpdateSubresource(CollectionsMarshal.AsSpan(_indices), _indexBuffer!, 0, 0, 0, new Box(0, 0, 0, _indices.Count * sizeof(uint), 1, 1));
		}

		private static string ReadShaderSource()
		{
			const string name = "NativeMaps.WinUI.Rendering.Shaders.Text.hlsl";
			using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
				?? throw new InvalidOperationException($"The shader resource {name} is missing from the assembly.");
			using var reader = new StreamReader(stream);
			return reader.ReadToEnd();
		}

		[StructLayout(LayoutKind.Sequential)]
		private struct TextConstants
		{
			public Vector2 ViewportSize;
			public float PixelsPerDip;
			public float Padding;
		}
	}
}
