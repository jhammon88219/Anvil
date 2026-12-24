using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DragDock.WinUI
{
	/// <summary>The dock guide's picture (see the XAML header). Lit = the pointer is on it.</summary>
	internal sealed partial class DockGuide : UserControl
	{
		/// <summary>The guide's size, logical px (its window is made this size).</summary>
		internal const double Size = 44;

		private readonly DockSide _side;

		/// <param name="side">Which place it stands for: only its picture depends on it.</param>
		internal DockGuide(DockSide side)
		{
			_side = side;
			InitializeComponent();
		}

		// The XAML gives the DockSide by its number.
		private Visibility IsSide(int side) => (int)_side == side ? Visibility.Visible : Visibility.Collapsed;

		internal void SetLit(bool lit) => VisualStateManager.GoToState(this, lit ? "DockGuideLit" : "DockGuideIdle", false);
	}
}
