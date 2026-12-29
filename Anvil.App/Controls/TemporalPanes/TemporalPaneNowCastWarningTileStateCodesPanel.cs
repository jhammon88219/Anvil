using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>
	/// A warning line's states side by side (the ItemsPanel of the list in <see cref="TemporalPaneNowCastWarningTileStateCodes"/>): as many as
	/// fit WHOLE. If that is not all, room is kept after them for the "+2". A Panel because "whole children only" is something no stock
	/// panel does.
	/// </summary>
	public sealed partial class TemporalPaneNowCastWarningTileStateCodesPanel : Panel
	{
		private int _shown;

		/// <summary>The room kept for "+2".</summary>
		internal const double MoreWidth = 26;

		/// <summary>How many there is no room for. 0 also when not even one fits: then none show.</summary>
		internal int Missing { get; private set; }

		/// <summary><see cref="Missing"/> changed.</summary>
		internal event EventHandler? MissingChanged;

		protected override Size MeasureOverride(Size availableSize)
		{
			double all = 0, height = 0;
			foreach (var child in Children)
			{
				child.Measure(new Size(double.PositiveInfinity, availableSize.Height));
				all += child.DesiredSize.Width;
				height = Math.Max(height, child.DesiredSize.Height);
			}
			var room = all <= availableSize.Width ? all : availableSize.Width - MoreWidth;
			double used = 0;
			for (_shown = 0; _shown < Children.Count && used + Children[_shown].DesiredSize.Width <= room + 0.01; _shown++) { used += Children[_shown].DesiredSize.Width; }

			var missing = _shown == 0 ? 0 : Children.Count - _shown;
			if (missing != Missing)
			{
				Missing = missing;
				MissingChanged?.Invoke(this, EventArgs.Empty);
			}
			return new Size(used, height);
		}

		protected override Size ArrangeOverride(Size finalSize)
		{
			double x = 0;
			for (var i = 0; i < Children.Count; i++)
			{
				var width = Children[i].DesiredSize.Width;
				Children[i].Arrange(i < _shown ? new Rect(x, 0, width, finalSize.Height) : new Rect(0, 0, 0, 0));
				x += width;
			}
			return finalSize;
		}
	}
}
