using System.Numerics;
using System.Runtime.InteropServices;

namespace NativeMaps.WinUI.Rendering
{
	/// <summary>
	/// The per-draw values the shaders read (cbuffer DrawConstants in Map.hlsl). The field order and sizes must match
	/// the HLSL exactly; the total (208 bytes) is a multiple of 16, as Direct3D requires for constant buffers.
	/// </summary>
	[StructLayout(LayoutKind.Sequential)]
	internal struct DrawConstants
	{
		public Matrix4x4 TileToClip;
		public Vector4 Color;
		public float HalfWidth;
		public float TileUnitsPerPixel;
		public float Radius;
		public float StrokeWidth;
		public Vector4 StrokeColor;
		public Vector2 ViewportSize;
		public float IconOnScreen;
		public float Padding;
		public Vector2 PatternOrigin;
		public float PatternTile;
		public float PatternWidth;
		public float PatternLines;
		public float PatternStretch;
		public Vector2 Padding2;
		public Vector4 Dashes;
		public float DashCount;
		public Vector3 Padding3;
	}
}
