using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>
	/// A warning tile's STATE LINES (the ItemsPanel of TemporalPaneNowCastWarningTile's list): a top-down stack, every line
	/// <see cref="TemporalPaneNowCastWarningTile.LineHeight"/> tall, that shows only the lines that fit WHOLE in the height
	/// it is given. The rest are left out (no size, no hit-testing), so a short row never shows a line cut in half (the
	/// user's call, 2026-12-11). Layout only: a Panel because "whole children only" is something no stock panel does.
	/// </summary>
	public sealed partial class TemporalPaneNowCastWarningTileStateLinesPanel : Panel
	{
		private int _shown;

		protected override Size MeasureOverride(Size availableSize)
		{
			var line = TemporalPaneNowCastWarningTile.LineHeight;
			var fit = double.IsInfinity(availableSize.Height) ? Children.Count : (int)Math.Floor((availableSize.Height + 1) / line) /* a card can be a hair low: its row is a share */;
			_shown = Math.Clamp(fit, 0, Children.Count);
			for (var i = 0; i < Children.Count; i++)
			{
				Children[i].Measure(new Size(availableSize.Width, i < _shown ? line : 0));
			}
			var width = double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width;
			return new Size(width, _shown * line);
		}

		protected override Size ArrangeOverride(Size finalSize)
		{
			var line = TemporalPaneNowCastWarningTile.LineHeight;
			for (var i = 0; i < Children.Count; i++)
			{
				Children[i].Arrange(i < _shown ? new Rect(0, i * line, finalSize.Width, line) : new Rect(0, 0, 0, 0));
			}
			return finalSize;
		}
	}
}
