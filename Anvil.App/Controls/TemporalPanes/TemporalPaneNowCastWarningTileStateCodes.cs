using System;
using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>
	/// A warning line's states and the "+2" right after them. Its two children are declared in TemporalPaneNowCastWarningTile.xaml: the list,
	/// then the text, whose words this writes. A Panel because the text's place and words come from how many states the list had room for.
	/// </summary>
	public sealed partial class TemporalPaneNowCastWarningTileStateCodes : Panel
	{
		private TemporalPaneNowCastWarningTileStateCodesPanel? _panel;
		private bool _isMeasuring;

		protected override Size MeasureOverride(Size availableSize)
		{
			if (Children is not [ItemsControl list, TextBlock more]) { return new Size(0, 0); }
			_isMeasuring = true;
			list.Measure(availableSize);
			Follow(list.ItemsPanelRoot as TemporalPaneNowCastWarningTileStateCodesPanel);
			more.Text = _panel is { Missing: > 0 } p ? "+" + p.Missing.ToString(CultureInfo.CurrentCulture) : "";
			more.Measure(new Size(double.PositiveInfinity, availableSize.Height));
			_isMeasuring = false;
			return new Size(Math.Min(availableSize.Width, list.DesiredSize.Width + more.DesiredSize.Width), Math.Max(list.DesiredSize.Height, more.DesiredSize.Height));
		}

		protected override Size ArrangeOverride(Size finalSize)
		{
			if (Children is not [ItemsControl list, TextBlock more]) { return finalSize; }
			list.Arrange(new Rect(0, 0, list.DesiredSize.Width, finalSize.Height));
			more.Arrange(new Rect(list.DesiredSize.Width + 4, (finalSize.Height - more.DesiredSize.Height) / 2, more.DesiredSize.Width, more.DesiredSize.Height));
			return finalSize;
		}

		private void Follow(TemporalPaneNowCastWarningTileStateCodesPanel? panel)
		{
			if (ReferenceEquals(panel, _panel)) { return; }
			if (_panel is not null) { _panel.MissingChanged -= OnMissingChanged; }
			_panel = panel;
			if (_panel is not null) { _panel.MissingChanged += OnMissingChanged; }
		}

		// New states with the same width in view ask for no layout here, but "+2" can now be "+3". Queued: this comes in the list's own measure.
		private void OnMissingChanged(object? sender, EventArgs e)
		{
			if (!_isMeasuring) { DispatcherQueue.TryEnqueue(InvalidateMeasure); }
		}
	}
}
