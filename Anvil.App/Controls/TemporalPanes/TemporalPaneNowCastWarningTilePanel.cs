using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>
	/// Lays out the NowCast warning tiles (declared as its children in TemporalPaneNowCastContent.xaml). Layout only: it
	/// makes no elements. A Panel because the rules below are computed geometry no stock panel has.
	/// </summary>
	/// <remarks>
	/// Important: THE RULES (the user's design, 2026-12-11, mock-up canvas "NowCast warning band: more rows"):
	/// - COLUMNS: as many as fit at <see cref="TileMinWidth"/> each with <see cref="Spacing"/> between, so a wider pane
	///   gives every row one more tile and the tiles flow up from the rows below, in their declared order.
	/// - THE TOP ROW is always shown at <see cref="FullRowHeight"/>: the natural height of the tallest of the FIRST THREE
	///   tiles (Tornado, Severe, Flash Flood), the height the band had before the extra tiles came.
	/// - THE OTHER ROWS share what <see cref="OpenHeight"/> (the grip's drag) leaves under the top row, each between HALF
	///   of FullRowHeight and all of it. Less than half of that half each = they are not shown at all. So the section's
	///   max height is every row at FullRowHeight (<see cref="MaxOpenHeight"/>).
	/// - A row shorter than its tiles' natural height clips them (state lines first, from the bottom).
	/// </remarks>
	public sealed partial class TemporalPaneNowCastWarningTilePanel : Panel
	{
		public const double TileMinWidth = 112;
		public const double Spacing = 8;

		private int _columns = 1;
		private double _extraRowHeight; // 0 = only the top row is shown

		/// <summary>The height the grip asks for (px). Anything at or under <see cref="FullRowHeight"/> = the top row only.</summary>
		public double OpenHeight
		{
			get => (double)GetValue(OpenHeightProperty);
			set => SetValue(OpenHeightProperty, value);
		}
		public static readonly DependencyProperty OpenHeightProperty =
			DependencyProperty.Register(nameof(OpenHeight), typeof(double), typeof(TemporalPaneNowCastWarningTilePanel),
				new PropertyMetadata(0.0, (d, _) => ((TemporalPaneNowCastWarningTilePanel)d).InvalidateMeasure()));

		/// <summary>The top row's height, from the last layout.</summary>
		public double FullRowHeight { get; private set; }

		/// <summary>Every row at <see cref="FullRowHeight"/>: the most the grip can open the section to.</summary>
		public double MaxOpenHeight { get; private set; }

		/// <summary>Whether there are rows under the top one at this width (none = the grip only collapses).</summary>
		public bool HasMoreRows => Rows > 1;

		private int Rows => Children.Count == 0 ? 0 : (Children.Count + _columns - 1) / _columns;

		protected override Size MeasureOverride(Size availableSize)
		{
			var n = Children.Count;
			if (n == 0) { return new Size(0, 0); }
			var width = double.IsInfinity(availableSize.Width) ? n * (TileMinWidth + Spacing) - Spacing : availableSize.Width;
			_columns = Math.Clamp((int)Math.Floor((width + Spacing) / (TileMinWidth + Spacing)), 1, n);
			var columnWidth = Math.Max(0, (width - Spacing * (_columns - 1)) / _columns);

			// Natural heights first: the top row's height is the tallest of the first three.
			var full = 0.0;
			for (var i = 0; i < n; i++)
			{
				Children[i].Measure(new Size(columnWidth, double.PositiveInfinity));
				if (i < 3) { full = Math.Max(full, Children[i].DesiredSize.Height); }
			}
			FullRowHeight = full;
			var rows = Rows;
			MaxOpenHeight = rows * full + (rows - 1) * Spacing;

			_extraRowHeight = 0;
			if (rows > 1)
			{
				var min = full / 2;
				var perRow = (OpenHeight - full) / (rows - 1) - Spacing;
				if (perRow >= min / 2) { _extraRowHeight = Math.Clamp(perRow, min, full); }
			}

			// Measured again at the slot each tile gets, so a short row clips rather than overflows.
			for (var i = 0; i < n; i++)
			{
				Children[i].Measure(new Size(columnWidth, i < _columns ? full : _extraRowHeight));
			}
			var height = full + (_extraRowHeight > 0 ? (rows - 1) * (_extraRowHeight + Spacing) : 0);
			return new Size(width, height);
		}

		protected override Size ArrangeOverride(Size finalSize)
		{
			var n = Children.Count;
			if (n == 0) { return finalSize; }
			var columnWidth = Math.Max(0, (finalSize.Width - Spacing * (_columns - 1)) / _columns);
			for (var i = 0; i < n; i++)
			{
				var row = i / _columns;
				var column = i % _columns;
				if (row > 0 && _extraRowHeight <= 0)
				{
					Children[i].Arrange(new Rect(0, 0, 0, 0)); // a hidden row: no size, no hit-testing
					continue;
				}
				var y = row == 0 ? 0 : FullRowHeight + Spacing + (row - 1) * (_extraRowHeight + Spacing);
				var h = row == 0 ? FullRowHeight : _extraRowHeight;
				Children[i].Arrange(new Rect(column * (columnWidth + Spacing), y, columnWidth, h));
			}
			return finalSize;
		}
	}
}
