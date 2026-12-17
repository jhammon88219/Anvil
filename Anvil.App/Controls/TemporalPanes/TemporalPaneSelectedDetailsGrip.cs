using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Controls;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>
	/// The Selected Details section's drag edge, under its text (declared in TemporalPaneSelectedDetails.xaml, which also owns
	/// the drag). A plain Grid; the class exists ONLY for the up-down cursor: ProtectedCursor can't be set from XAML, only
	/// from a subclass (TemporalPaneNowCastWarningCardsGrip's reason).
	/// </summary>
	public sealed partial class TemporalPaneSelectedDetailsGrip : Grid
	{
		public TemporalPaneSelectedDetailsGrip()
		{
			ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeNorthSouth);
		}
	}
}
