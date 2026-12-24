using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace DragDock.WinUI
{
	/// <summary>Puts each child exactly where its data says (<see cref="DockPlace.Rect"/>). The panel of <see cref="DockHost"/>'s
	/// lists. Code because the places are worked out by the dock tree, which no XAML panel can do.</summary>
	internal sealed partial class DockPlacePanel : Panel
	{
		protected override Size MeasureOverride(Size availableSize)
		{
			foreach (var child in Children)
			{
				var rect = RectOf(child);
				child.Measure(new Size(rect.Width, rect.Height));
			}
			return new Size(0, 0); // it takes the room it is given and asks for none
		}

		protected override Size ArrangeOverride(Size finalSize)
		{
			foreach (var child in Children) child.Arrange(RectOf(child));
			return finalSize;
		}

		// An ItemsControl wraps each item in a ContentPresenter.
		private static Rect RectOf(UIElement child) => child is ContentPresenter { Content: DockPlace place } ? place.Rect : default;
	}

	/// <summary>Gives every child the same part of the width: a section's tabs.</summary>
	internal sealed partial class DockTabsPanel : Panel
	{
		protected override Size MeasureOverride(Size availableSize)
		{
			double height = 0;
			foreach (var child in Children)
			{
				child.Measure(new Size(availableSize.Width / Children.Count, availableSize.Height));
				height = Math.Max(height, child.DesiredSize.Height);
			}
			return new Size(0, height);
		}

		protected override Size ArrangeOverride(Size finalSize)
		{
			for (int i = 0; i < Children.Count; i++)
			{
				// Each edge rounded, so neighbors meet with no gap.
				var left = Math.Round(finalSize.Width * i / Children.Count);
				var right = Math.Round(finalSize.Width * (i + 1) / Children.Count);
				Children[i].Arrange(new Rect(left, 0, right - left, finalSize.Height));
			}
			return finalSize;
		}
	}
}
