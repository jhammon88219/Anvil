using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Anvil.Layout
{
	/// <summary>
	/// Shows ONE of its children: the first that fits the width whole, else the last. For the same words said longer and shorter, longest
	/// first, so a line is not cut off while a shorter way to say it fits. A collapsed child is left out. Layout only.
	/// </summary>
	public sealed partial class FirstFitPanel : Panel
	{
		// Far enough left to be out of any window: a child that is not shown keeps its size, so it can be measured again.
		private const double Away = -100000;

		private readonly List<double> _widths = new();

		protected override Size MeasureOverride(Size availableSize)
		{
			_widths.Clear();
			foreach (var child in Children)
			{
				child.Measure(new Size(double.PositiveInfinity, availableSize.Height));
				_widths.Add(child.Visibility == Visibility.Visible ? child.DesiredSize.Width : double.PositiveInfinity);
			}
			if (Children.Count == 0) { return new Size(0, 0); }
			var shown = Children[IndexFor(availableSize.Width)];
			shown.Measure(availableSize); // trims itself when even the last does not fit
			return shown.DesiredSize;
		}

		protected override Size ArrangeOverride(Size finalSize)
		{
			var at = IndexFor(finalSize.Width);
			for (var i = 0; i < Children.Count; i++)
			{
				var child = Children[i];
				child.Arrange(i == at
					? new Rect(0, 0, finalSize.Width, finalSize.Height)
					: new Rect(Away, 0, child.DesiredSize.Width, child.DesiredSize.Height));
			}
			return finalSize;
		}

		// Half a pixel of room, as a width can come back rounded.
		private int IndexFor(double width)
		{
			for (var i = 0; i < _widths.Count; i++)
			{
				if (_widths[i] <= width + 0.5) { return i; }
			}
			return Math.Max(0, _widths.Count - 1);
		}
	}
}
