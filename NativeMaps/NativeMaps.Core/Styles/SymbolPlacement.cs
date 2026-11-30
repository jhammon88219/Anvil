namespace NativeMaps.Core.Styles
{
	/// <summary>Where a symbol layer puts its labels.</summary>
	public enum SymbolPlacement
	{
		/// <summary>Straight text centred on each point feature (towns, peaks).</summary>
		Point,

		/// <summary>
		/// Text that follows each line feature, letter by letter, repeated along long lines (street and river names).
		/// </summary>
		Line,
	}
}
