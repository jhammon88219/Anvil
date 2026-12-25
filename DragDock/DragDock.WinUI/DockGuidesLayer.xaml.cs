using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace DragDock.WinUI
{
	/// <summary>The nine dock guides (see the XAML header). A guide's number is its place in the XAML.</summary>
	internal sealed partial class DockGuidesLayer : UserControl
	{
		internal DockGuidesLayer()
		{
			InitializeComponent();
		}

		/// <summary>Shows one guide with its middle here (logical px).</summary>
		internal void Place(int index, Point middle)
		{
			var guide = Guide(index);
			Canvas.SetLeft(guide, middle.X - DockGuide.Size / 2);
			Canvas.SetTop(guide, middle.Y - DockGuide.Size / 2);
			guide.Visibility = Visibility.Visible;
		}

		internal void Remove(int index) => Guide(index).Visibility = Visibility.Collapsed;

		internal void SetLit(int index, bool lit) => Guide(index).SetLit(lit);

		private DockGuide Guide(int index) => (DockGuide)DockGuidesLayerCanvas.Children[index];
	}
}
