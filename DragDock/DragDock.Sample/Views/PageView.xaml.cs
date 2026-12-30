using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace DragDock.Sample.Views
{
	/// <summary>See the XAML header.</summary>
	public sealed partial class PageView : UserControl
	{
		public PageView()
		{
			InitializeComponent();
		}

		/// <summary>Keeps the text in this part of the page. Null = all of it.</summary>
		public void KeepTo(Rect? room) => PageScroller.Margin = room is { } r
			? new Thickness(r.X, r.Y, Math.Max(0, ActualWidth - r.Right), Math.Max(0, ActualHeight - r.Bottom))
			: default;
	}
}
