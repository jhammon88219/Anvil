using System;

namespace NativeMaps.Core.Styles.StyleLayers
{
	/// <summary>
	/// Draws a round dot at every point of one tile layer's point features (storm reports, stations, places), in one
	/// colour, optionally ringed by a stroke.
	/// </summary>
	/// <param name="Radius">The dot's radius in pixels, not counting the stroke, which may change with zoom.</param>
	/// <remarks>
	/// The dot lies flat on the map like lines do, so on a tilted map it is squashed into an ellipse with distance.
	/// Each dot is drawn whole by the one tile its point lies in, so a dot on a tile edge is never cut in half.
	/// </remarks>
	public sealed record CircleStyleLayer(string Id, string Source, string SourceLayer, ColorRgba Color, ZoomValue Radius) : SourceStyleLayer(Id, Source, SourceLayer)
	{
		/// <summary>The opacity of the whole dot, stroke included.</summary>
		public ZoomValue Opacity { get; init; } = 1;

		/// <summary>The ring's colour.</summary>
		public ColorRgba StrokeColor { get; init; } = ColorRgba.FromHex("#000");

		/// <summary>The ring's width in pixels, drawn outside <see cref="CircleStyleLayer.Radius"/>. 0 (the default) for no ring.</summary>
		public ZoomValue StrokeWidth { get; init; } = 0;

		/// <summary>How far from the point the dot reaches, in pixels, at a zoom: the radius plus the ring.</summary>
		public double OuterRadiusAt(double zoom) => Radius.Evaluate(zoom) + Math.Max(0, StrokeWidth.Evaluate(zoom));
	}
}
