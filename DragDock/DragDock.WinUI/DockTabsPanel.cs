using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace DragDock.WinUI
{
	/// <summary>
	/// A section's tabs side by side, each as wide as its name (<see cref="DockTabWidths"/> shares the room out when they do not
	/// fit). Code because no XAML panel can do that sharing. It writes each tab's place into its <see cref="DockTabPlace"/>, for the
	/// frame that goes around the one in front.
	/// </summary>
	internal sealed partial class DockTabsPanel : Panel
	{
		// The menu's button (DockHostCell.xaml), and the least of a title worth showing with the tab's own 20 of padding.
		private const double MoreWidth = 28;
		private const double LeastTab = 64;

		private double[] _widths = [];

		protected override Size MeasureOverride(Size availableSize)
		{
			var needs = new DockTabNeed[Children.Count];
			int active = 0;
			for (int i = 0; i < needs.Length; i++)
			{
				if (TabOf(Children[i]) is not { } tab) continue;
				tab.Cell.TabsPanel = this;
				if (tab.IsActive) active = i;
				Children[i].Measure(new Size(double.PositiveInfinity, availableSize.Height)); // the label notes its group's width on the way
				var full = Children[i].DesiredSize.Width;
				var brief = tab.KeepsGroup ? full : full - tab.GroupWidth;
				needs[i] = new DockTabNeed(full, brief, Math.Min(brief, LeastTab + (tab.KeepsGroup ? tab.GroupWidth : 0)));
			}
			_widths = needs.Length == 0 ? [] : DockTabWidths.Fit(needs, active, availableSize.Width, MoreWidth);

			double height = 0;
			for (int i = 0; i < _widths.Length; i++)
			{
				Children[i].Measure(new Size(_widths[i], availableSize.Height));
				height = Math.Max(height, Children[i].DesiredSize.Height);
			}
			return new Size(0, height);
		}

		protected override Size ArrangeOverride(Size finalSize)
		{
			double at = 0;
			var hasMore = false;
			var moved = false;
			DockCellPlace? cell = null;
			for (int i = 0; i < Children.Count && i < _widths.Length; i++)
			{
				// Each edge rounded, so neighbors meet with no gap.
				double left = Math.Round(at), right = Math.Round(at += _widths[i]);
				var rect = new Rect(left, 0, right - left, finalSize.Height);
				Children[i].Arrange(rect);
				if (TabOf(Children[i]) is not { } tab) continue;
				cell = tab.Cell;
				tab.HasPlace = _widths[i] > 0;
				hasMore |= !tab.HasPlace;
				moved |= tab.Rect != rect;
				tab.Rect = rect;
			}
			if (cell is not null)
			{
				cell.HasMoreTabs = hasMore;
				if (moved) cell.Host.ShowFrame(cell);
			}
			return finalSize;
		}

		// An ItemsControl wraps each item in a ContentPresenter.
		private static DockTabPlace? TabOf(UIElement child) => (child as ContentPresenter)?.Content as DockTabPlace;
	}

	/// <summary>
	/// The words on a tab: two children, the group and the title. Given less than both need, the group goes first and then the
	/// title is cut, unless the tab must keep its group. Code because no XAML panel drops a child for lack of room.
	/// </summary>
	internal sealed partial class DockTabLabel : Panel
	{
		private const double Gap = 5;

		private double _groupWidth;
		private bool _hasGroup;

		/// <summary>The tab it names.</summary>
		public DockTabPlace? Tab { get; set; }

		protected override Size MeasureOverride(Size availableSize)
		{
			if (Children.Count < 2) return default;
			var endless = new Size(double.PositiveInfinity, availableSize.Height);
			Children[0].Measure(endless);
			Children[1].Measure(endless);
			_groupWidth = Children[0].DesiredSize.Width is > 0 and var w ? w + Gap : 0;
			if (Tab is not null) Tab.GroupWidth = _groupWidth;

			// Half a px: text is measured on whole physical px, so a room that was made to fit can come out a hair short.
			_hasGroup = Tab is { KeepsGroup: true } || _groupWidth + Children[1].DesiredSize.Width <= availableSize.Width + 0.5;
			var before = _hasGroup ? _groupWidth : 0;
			if (before + Children[1].DesiredSize.Width > availableSize.Width)
			{
				Children[1].Measure(new Size(Math.Max(0, availableSize.Width - before), availableSize.Height));
			}
			return new Size(
				Math.Min(before + Children[1].DesiredSize.Width, availableSize.Width),
				Math.Max(Children[0].DesiredSize.Height, Children[1].DesiredSize.Height));
		}

		protected override Size ArrangeOverride(Size finalSize)
		{
			if (Children.Count < 2) return finalSize;
			var before = _hasGroup ? _groupWidth : 0;
			// Not Visibility, which would measure it as nothing and lose the width it needs to come back.
			Children[0].Opacity = _hasGroup ? 1 : 0;
			Place(Children[0], 0, Children[0].DesiredSize.Width);
			Place(Children[1], before, Math.Max(0, finalSize.Width - before));
			return finalSize;

			void Place(UIElement child, double left, double width) =>
				child.Arrange(new Rect(left, (finalSize.Height - child.DesiredSize.Height) / 2, width, child.DesiredSize.Height));
		}
	}
}
