using System.Collections.Generic;
using NativeMaps.Core.Mvt;
using NativeMaps.Core.Styles.StyleLayers;

namespace NativeMaps.Core.Features
{
	/// <summary>
	/// A feature found under a point on the map (see <see cref="FeatureQuery"/>): which style layer drew it, from which
	/// source, its kind of shape, and its properties.
	/// </summary>
	/// <param name="LayerIndex">The layer's position in the style; a higher number is drawn on top.</param>
	/// <param name="Properties">
	/// The feature's properties as plain values: string, long (whole numbers), double (other numbers, and whole numbers too
	/// big for a long) or bool.
	/// </param>
	public sealed record FeatureHit(
		SourceStyleLayer Layer,
		int LayerIndex,
		string Source,
		MvtGeometryType GeometryType,
		IReadOnlyDictionary<string, object> Properties);
}
