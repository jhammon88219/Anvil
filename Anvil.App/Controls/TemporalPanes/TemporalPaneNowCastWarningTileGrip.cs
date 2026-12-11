using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Controls;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>
	/// A warning tile's drag handle: the name side of its band (declared in TemporalPaneNowCastWarningTile.xaml). A plain
	/// Grid; the class exists ONLY for the four-way move cursor: ProtectedCursor can't be set from XAML, only from a
	/// subclass (TemporalPaneResizeGrip's reason).
	/// </summary>
	public sealed partial class TemporalPaneNowCastWarningTileGrip : Grid
	{
		public TemporalPaneNowCastWarningTileGrip()
		{
			ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeAll);
		}
	}
}
