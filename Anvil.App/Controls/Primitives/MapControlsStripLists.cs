using Microsoft.UI.Xaml.Controls.Primitives;

namespace Anvil.Controls.Primitives
{
	/// <summary>Which way the lists of Map Tools' tools open, and their carets point: up, or to the side from a column. x:Bind helpers for
	/// MapControlsStrip and its two pickers, so the three always agree. Windows turns a list round where there is no room.</summary>
	public static class MapControlsStripLists
	{
		/// <summary>Where a list opens. isLast = the tool at the right end, whose list lines up with its right side.</summary>
		public static FlyoutPlacementMode Placement(bool toSide, bool isLast) =>
			toSide ? FlyoutPlacementMode.RightEdgeAlignedTop
			: isLast ? FlyoutPlacementMode.TopEdgeAlignedRight
			: FlyoutPlacementMode.TopEdgeAlignedLeft;

		/// <summary>How far an upward caret is turned.</summary>
		public static double CaretAngle(bool toSide) => toSide ? 90 : 0;
	}
}
