using System;

namespace DragDock
{
	/// <summary>The forms a section takes by its size. Only one with <see cref="DockItem.Compact"/> is ever anything but a Section.</summary>
	public enum DockShape
	{
		/// <summary>A title row on top, and the view under it.</summary>
		Section,

		/// <summary>Too low for a title row: the grip to drag it by is at the left end, the view beside it.</summary>
		Strip,

		/// <summary>Too narrow for a title: the grip is on top, the view under it.</summary>
		Column,
	}

	/// <summary>
	/// Lets a section get as thin as a toolbar: lower or narrower than its title row needs, with a grip in the title's place. Set on
	/// <see cref="DockItem.Compact"/>. Sizes are of the whole section, frame included, in the units of <see cref="DockTree.Arrange"/>.
	/// </summary>
	/// <remarks>
	/// <para>
	/// THE SIZE DECIDES the shape, never the place, so it changes while the user drags the section's edge.
	/// </para>
	/// <para>
	/// ALONE IN ITS PLACE only. With tabs it has the least width and height of any other section; dragged too low for both a title row and
	/// tabs, it keeps the tabs, which name it and move it.
	/// </para>
	/// <para>
	/// AS THIN AS IT GETS, IT STAYS THAT: it keeps <see cref="Thickness"/> when the window grows, and it never shuts, as it has no title row to
	/// shut to. Dropped beside the background or at the window's edge, that is how it starts.
	/// </para>
	/// </remarks>
	/// <param name="Thickness">The lowest a strip gets, and the narrowest a column.</param>
	/// <param name="TitleFromHeight">From this height on there is a title row. Also what it starts at when it is dropped into a stack.</param>
	/// <param name="TitleFromWidth">From this width on there is one. 0 = it is never a column: it gets low, but no narrower than any other
	/// section, and left or right of the background it starts as wide as they do.</param>
	/// <param name="ViewWidth">How wide its view would like to be, for a floating window made from a strip or a column.</param>
	/// <param name="ViewHeight">How high.</param>
	public sealed record DockCompact(double Thickness, double TitleFromHeight, double TitleFromWidth, double ViewWidth, double ViewHeight)
	{
		// Sizes come from shares, so one meant to be exactly at the limit can be a hair under it.
		private const double Slack = 0.5;

		/// <summary>True if it gets thinner than other sections across (a column) or down (a strip, always).</summary>
		internal bool GetsThin(bool isAcross) => !isAcross || TitleFromWidth > 0;

		/// <summary>The shape at this size.</summary>
		/// <param name="width">Its width.</param>
		/// <param name="height">Its height.</param>
		/// <param name="tabsHeight">What its tabs take of the height. 0 = it has none.</param>
		public DockShape ShapeAt(double width, double height, double tabsHeight = 0)
		{
			bool isLow = height - tabsHeight < TitleFromHeight - Slack;
			// The tabs need the width, so there is no column with tabs. Too low for the view and the tabs, only the title row is left.
			if (tabsHeight > 0) return isLow && height - tabsHeight >= Thickness - Slack ? DockShape.Strip : DockShape.Section;
			if (width < TitleFromWidth - Slack && height >= Math.Min(width, TitleFromHeight)) return DockShape.Column;
			return isLow ? DockShape.Strip : DockShape.Section;
		}
	}
}
