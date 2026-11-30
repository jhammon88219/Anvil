using System.Numerics;

namespace NativeMaps.Core.Labels
{
	/// <summary>
	/// One corner of a glyph's quad, as the text shader reads it.
	/// </summary>
	/// <param name="Position">Screen position in pixels from the view's top-left.</param>
	/// <param name="TexCoord">Position in the glyph atlas, 0..1.</param>
	/// <param name="Color">Text colour, straight alpha.</param>
	/// <param name="HaloColor">Halo colour, straight alpha.</param>
	/// <param name="FieldPerPixel">How much the stored distance value (0..1) changes across one screen pixel at this text size.</param>
	/// <param name="HaloWidth">The halo's reach in screen pixels.</param>
	public readonly record struct TextVertex(Vector2 Position, Vector2 TexCoord, Vector4 Color, Vector4 HaloColor, float FieldPerPixel, float HaloWidth);
}
