using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Controls;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>
	/// A temporal pane's drag edge (declared in TemporalPane.xaml, which also owns the drag). It is a plain Grid; the
	/// class exists ONLY for the two-way resize cursor: a UIElement's cursor is ProtectedCursor, which XAML cannot set
	/// and only a subclass can, so this is the one line of code XAML can't do.
	/// </summary>
	public sealed partial class TemporalPaneResizeGrip : Grid
	{
		public TemporalPaneResizeGrip()
		{
			ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast);
		}
	}
}
