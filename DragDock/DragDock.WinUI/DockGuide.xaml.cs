using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DragDock.WinUI
{
	/// <summary>The dock guide's picture (see the XAML header). Lit = the pointer is on it.</summary>
	internal sealed partial class DockGuide : UserControl
	{
		/// <summary>The guide's size, logical px (DockGuide.xaml's Width and Height).</summary>
		internal const double Size = 44;

		public DockGuide()
		{
			InitializeComponent();
		}

		/// <summary>Which place it stands for: only its picture depends on it. Set in XAML, before it loads.</summary>
		public DockSide Side { get; set; }

		// The XAML gives the DockSide by its number.
		private Visibility IsSide(int side) => (int)Side == side ? Visibility.Visible : Visibility.Collapsed;

		internal void SetLit(bool lit) => VisualStateManager.GoToState(this, lit ? "DockGuideLit" : "DockGuideIdle", false);
	}
}
