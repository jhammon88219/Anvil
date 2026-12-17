using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Controls;

namespace Anvil.Controls.Composites
{
	/// <summary>
	/// The map card's drag surface: it lies behind the header's words and buttons (declared in MapPopupCard.xaml, which also
	/// owns the drag). A plain Grid; the class exists ONLY for the move cursor: ProtectedCursor can't be set from XAML, only
	/// from a subclass (TemporalPaneSelectedDetailsGrip's reason).
	/// </summary>
	public sealed partial class MapPopupCardGrip : Grid
	{
		public MapPopupCardGrip()
		{
			ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeAll);
		}
	}
}
