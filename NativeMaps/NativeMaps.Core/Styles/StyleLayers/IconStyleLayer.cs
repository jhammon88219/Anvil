using System.Numerics;

namespace NativeMaps.Core.Styles.StyleLayers
{
	/// <summary>Which way an icon's "up" points.</summary>
	public enum IconAlignment
	{
		/// <summary>Up is the top of the screen: the icon stays upright and flat to the viewer however the map turns or tilts.</summary>
		Viewport,

		/// <summary>Up is north: the icon lies on the map, turning and tilting with it, as an arrow along a road should.</summary>
		Map,
	}

	/// <summary>
	/// Draws <see cref="Icon"/> at every point of one tile layer's point features, optionally turned by a feature property
	/// (a storm's heading, a wind direction) and shifted off its point.
	/// </summary>
	/// <remarks>
	/// Icons are always drawn, however many overlap (MapLibre's icon-allow-overlap), and each is drawn whole by the one
	/// tile its point lies in. The icon's shape, turn and shift are built into the tile meshes, so changing them rebuilds
	/// the tiles; changing <see cref="Opacity"/> does not.
	/// </remarks>
	public sealed record IconStyleLayer(string Id, string Source, string SourceLayer, MapIcon Icon) : SourceStyleLayer(Id, Source, SourceLayer)
	{
		/// <summary>The opacity of the whole icon.</summary>
		public ZoomValue Opacity { get; init; } = 1;

		/// <summary>
		/// A numeric feature property turning the icon clockwise, in degrees from <see cref="Alignment"/>'s up (from north
		/// for <see cref="IconAlignment.Map"/>). Null, or a feature without it, leaves the icon unturned.
		/// </summary>
		public string? RotationProperty { get; init; }

		/// <summary>
		/// Shifts the icon off its point, in pixels (x right, y down), before it is turned, so the shift turns with it.
		/// </summary>
		public Vector2 Offset { get; init; }

		/// <summary>Upright on screen (the default, MapLibre's for points) or lying on the map.</summary>
		public IconAlignment Alignment { get; init; } = IconAlignment.Viewport;
	}
}
