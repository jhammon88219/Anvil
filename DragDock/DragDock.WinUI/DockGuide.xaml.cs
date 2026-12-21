using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DragDock.WinUI
{
	/// <summary>The dock guide's picture (see the XAML header). Lit = the pointer is on it.</summary>
	internal sealed partial class DockGuide : UserControl
	{
		/// <summary>The guide's size, logical px (its window is made this size).</summary>
		internal const double Size = 44;

		internal DockGuide()
		{
			InitializeComponent();
		}

		internal void SetLit(bool lit) => VisualStateManager.GoToState(this, lit ? "DockGuideLit" : "DockGuideIdle", false);
	}
}
