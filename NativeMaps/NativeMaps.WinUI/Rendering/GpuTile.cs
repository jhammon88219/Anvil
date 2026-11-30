using NativeMaps.Core.Meshes;
using NativeMaps.Core.Tessellation;
using Vortice.Direct3D11;

namespace NativeMaps.WinUI.Rendering
{
	/// <summary>
	/// One tile mesh copied into GPU buffers. Uploaded once when the tile first appears, then drawn every frame from
	/// video memory until it falls out of use.
	/// </summary>
	internal sealed class GpuTile : IDisposable
	{
		public GpuTile(ID3D11Device device, TileMesh mesh)
		{
			Mesh = mesh;
			if (!mesh.FillIndices.IsEmpty)
			{
				FillVertices = device.CreateBuffer(mesh.FillVertices.Span, BindFlags.VertexBuffer);
				FillIndices = device.CreateBuffer(mesh.FillIndices.Span, BindFlags.IndexBuffer);
			}
			if (!mesh.LineIndices.IsEmpty)
			{
				LineVertices = device.CreateBuffer(mesh.LineVertices.Span, BindFlags.VertexBuffer);
				LineIndices = device.CreateBuffer(mesh.LineIndices.Span, BindFlags.IndexBuffer);
			}
			if (!mesh.CircleIndices.IsEmpty)
			{
				CircleVertices = device.CreateBuffer(mesh.CircleVertices.Span, BindFlags.VertexBuffer);
				CircleIndices = device.CreateBuffer(mesh.CircleIndices.Span, BindFlags.IndexBuffer);
			}
			if (!mesh.IconIndices.IsEmpty)
			{
				IconVertices = device.CreateBuffer(mesh.IconVertices.Span, BindFlags.VertexBuffer);
				IconIndices = device.CreateBuffer(mesh.IconIndices.Span, BindFlags.IndexBuffer);
			}
		}

		public TileMesh Mesh { get; }

		public ID3D11Buffer? FillVertices { get; }

		public ID3D11Buffer? FillIndices { get; }

		public ID3D11Buffer? LineVertices { get; }

		public ID3D11Buffer? LineIndices { get; }

		public ID3D11Buffer? CircleVertices { get; }

		public ID3D11Buffer? CircleIndices { get; }

		public ID3D11Buffer? IconVertices { get; }

		public ID3D11Buffer? IconIndices { get; }

		/// <summary>The last frame this tile was drawn in; the least recently drawn tiles are released first.</summary>
		public long LastUsedFrame { get; set; }

		public static int LineVertexStride => System.Runtime.CompilerServices.Unsafe.SizeOf<LineVertex>();

		public static int CircleVertexStride => System.Runtime.CompilerServices.Unsafe.SizeOf<CircleVertex>();

		public static int IconVertexStride => System.Runtime.CompilerServices.Unsafe.SizeOf<PlacedIconVertex>();

		public void Dispose()
		{
			IconVertices?.Dispose();
			IconIndices?.Dispose();
			CircleVertices?.Dispose();
			CircleIndices?.Dispose();
			FillVertices?.Dispose();
			FillIndices?.Dispose();
			LineVertices?.Dispose();
			LineIndices?.Dispose();
		}
	}
}
