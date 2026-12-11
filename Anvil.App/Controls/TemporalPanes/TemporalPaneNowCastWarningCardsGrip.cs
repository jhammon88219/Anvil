using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Controls;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>
	/// The NowCast warning cards' drag edge, under the tiles (declared in TemporalPaneNowCastContent.xaml, which also owns
	/// the drag). A plain Grid; the class exists ONLY for the up-down cursor: ProtectedCursor can't be set from XAML, only
	/// from a subclass (TemporalPaneResizeGrip's reason).
	/// </summary>
	public sealed partial class TemporalPaneNowCastWarningCardsGrip : Grid
	{
		public TemporalPaneNowCastWarningCardsGrip()
		{
			ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeNorthSouth);
		}
	}
}
