using System.Numerics;

namespace NativeMaps.Core.Styles.StyleLayers
{
	/// <summary>Which part of a point label sits on its point (MapLibre's text-anchor).</summary>
	public enum LabelAnchor
	{
		/// <summary>The middle of the text.</summary>
		Center,

		/// <summary>The middle of the top edge: the text hangs below the point.</summary>
		Top,

		/// <summary>The middle of the bottom edge: the text stands above the point.</summary>
		Bottom,

		/// <summary>The middle of the left edge: the text runs to the right of the point.</summary>
		Left,

		/// <summary>The middle of the right edge: the text ends at the point.</summary>
		Right,
	}

	/// <summary>
	/// Writes text labels from one tile layer: centred on point features (town names from "places") or along line
	/// features (street names from "roads"), depending on <see cref="Placement"/>. Labels keep their size and stay
	/// readable however the map turns; ones that would overlap a more important label are left out.
	/// </summary>
	/// <param name="TextField">The feature property holding the text, such as "name".</param>
	/// <param name="TextSize">The text size in pixels (the font's em size), which may change with zoom.</param>
	public sealed record SymbolStyleLayer(string Id, string Source, string SourceLayer, string TextField, ZoomValue TextSize, ColorRgba TextColor)
		: SourceStyleLayer(Id, Source, SourceLayer)
	{
		/// <summary>
		/// The font, by the name it was registered under. Noto Sans Regular, Medium and Italic are built in (see
		/// <see cref="LabelFonts"/>); an app can register others with the map view. An unknown name falls back to
		/// <see cref="LabelFonts.Default"/>.
		/// </summary>
		public string Font { get; init; } = LabelFonts.Default;

		/// <summary>The outline drawn around the letters to keep them readable over busy map detail.</summary>
		public ColorRgba HaloColor { get; init; }

		/// <summary>How far the halo reaches beyond the letters, in pixels; 0 for none.</summary>
		public double HaloWidth { get; init; }

		/// <summary>Writes the text in capitals, as maps do for countries and states.</summary>
		public bool Uppercase { get; init; }

		/// <summary>
		/// A numeric feature property ranking the labels of this layer: lower values are placed first and win when labels
		/// collide (Protomaps' "min_zoom", for example, is lower for bigger places). Null keeps tile order.
		/// </summary>
		public string? SortKey { get; init; }

		/// <summary>
		/// The property ranking a feature that lacks <see cref="SortKey"/>. Protomaps places, for example, rank by
		/// "sort_key" where the tiles have one and by "min_zoom" otherwise. Null for none.
		/// </summary>
		public string? SortKeyFallback { get; init; }

		/// <summary>Space kept clear around the label, in pixels, so neighbouring labels do not touch. It may change with zoom.</summary>
		public ZoomValue Padding { get; init; } = 2;

		/// <summary>For point labels: which part of the text sits on the point. Centred by default.</summary>
		public LabelAnchor Anchor { get; init; } = LabelAnchor.Center;

		/// <summary>For point labels: a shift on screen from the anchored place, in pixels (x right, y down).</summary>
		public Vector2 Offset { get; init; }

		/// <summary>
		/// For point labels: placed even where they overlap other labels, and never keeping others out (MapLibre's
		/// text-allow-overlap with text-ignore-placement). For data marks that must always show, such as a storm's name
		/// beside it. False by default: labels that collide are left out.
		/// </summary>
		public bool AllowOverlap { get; init; }

		/// <summary>Points (the default) or along lines.</summary>
		public SymbolPlacement Placement { get; init; } = SymbolPlacement.Point;

		/// <summary>
		/// For line labels: how far apart, in pixels, repeats of a label along one line are tried, and how close two labels
		/// with the same text may be. MapLibre's default is 250.
		/// </summary>
		public double Spacing { get; init; } = 250;

		/// <summary>
		/// For line labels: the sharpest bend, in degrees, allowed between neighbouring letters. Where a line turns more
		/// sharply under the text, that placement is skipped, since the letters would crowd or splay. MapLibre's default is 45.
		/// </summary>
		public double MaxAngle { get; init; } = 45;
	}
}
