using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Controls;

namespace Anvil.Controls.Composites
{
	/// <summary>
	/// The map card's bottom edge, dragged to show more or less of its text (declared in MapPopupCard.xaml, which also owns the
	/// drag). A plain Grid; the class exists ONLY for the up-down cursor: ProtectedCursor can't be set from XAML, only from a
	/// subclass (TemporalPaneSelectedDetailsGrip's reason).
	/// </summary>
	public sealed partial class MapPopupCardResizeGrip : Grid
	{
		public MapPopupCardResizeGrip()
		{
			ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeNorthSouth);
		}
	}
}
