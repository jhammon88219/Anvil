using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Anvil.Layout
{
	/// <summary>
	/// Children in <see cref="Columns"/> equal columns, left to right and then down, each row as high as its tallest. A child that is
	/// collapsed takes no place, which is how it differs from <see cref="UniformCellsPanel"/>. Layout only.
	/// </summary>
	public sealed partial class ColumnsPanel : Panel
	{
		/// <summary>Children side by side.</summary>
		public int Columns
		{
			get => (int)GetValue(ColumnsProperty);
			set => SetValue(ColumnsProperty, value);
		}

		public static readonly DependencyProperty ColumnsProperty = Register(nameof(Columns), typeof(int), 1);

		/// <summary>The room between columns.</summary>
		public double ColumnSpacing
		{
			get => (double)GetValue(ColumnSpacingProperty);
			set => SetValue(ColumnSpacingProperty, value);
		}

		public static readonly DependencyProperty ColumnSpacingProperty = Register(nameof(ColumnSpacing), typeof(double), 0d);

		/// <summary>The room between rows.</summary>
		public double RowSpacing
		{
			get => (double)GetValue(RowSpacingProperty);
			set => SetValue(RowSpacingProperty, value);
		}

		public static readonly DependencyProperty RowSpacingProperty = Register(nameof(RowSpacing), typeof(double), 0d);

		private static DependencyProperty Register(string name, Type type, object value) =>
			DependencyProperty.Register(name, type, typeof(ColumnsPanel), new PropertyMetadata(value, (d, _) => ((ColumnsPanel)d).InvalidateMeasure()));

		private int Across => Math.Max(1, Columns);

		private double CellWidth(double width) => Math.Max(0, (width - ColumnSpacing * (Across - 1)) / Across);

		private IEnumerable<UIElement[]> Rows() => Children.Where(c => c.Visibility == Visibility.Visible).Chunk(Across);

		protected override Size MeasureOverride(Size availableSize)
		{
			var cell = double.IsInfinity(availableSize.Width) ? double.PositiveInfinity : CellWidth(availableSize.Width);
			// Every child, or one that is collapsed would not be measured again when it comes back.
			foreach (var child in Children) { child.Measure(new Size(cell, double.PositiveInfinity)); }
			var heights = Rows().Select(row => row.Max(c => c.DesiredSize.Height)).ToList();
			var widest = Children.Select(c => c.DesiredSize.Width).DefaultIfEmpty(0).Max();
			return new Size(
				double.IsInfinity(availableSize.Width) ? widest * Across + ColumnSpacing * (Across - 1) : availableSize.Width,
				heights.Sum() + RowSpacing * Math.Max(0, heights.Count - 1));
		}

		protected override Size ArrangeOverride(Size finalSize)
		{
			var width = CellWidth(finalSize.Width);
			double y = 0;
			foreach (var row in Rows())
			{
				var height = row.Max(c => c.DesiredSize.Height);
				for (var i = 0; i < row.Length; i++) { row[i].Arrange(new Rect(i * (width + ColumnSpacing), y, width, height)); }
				y += height + RowSpacing;
			}
			return finalSize;
		}
	}
}
