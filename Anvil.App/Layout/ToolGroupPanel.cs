using System;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Anvil.Layout
{
	/// <summary>
	/// One group of tools in a <see cref="ToolGroupsPanel"/>: side by side, each as wide as it is (<see cref="Columns"/> 0), or in this many
	/// columns of the same width, so the tools of one group line up with those of the next.
	/// </summary>
	public sealed partial class ToolGroupPanel : Panel
	{
		/// <summary>0 = on one line, each tool its own width.</summary>
		public int Columns
		{
			get => (int)GetValue(ColumnsProperty);
			set => SetValue(ColumnsProperty, value);
		}

		public static readonly DependencyProperty ColumnsProperty = Laying(nameof(Columns), typeof(int), 0);

		/// <summary>The room between two tools on the line, or between two rows. The columns themselves have none between them.</summary>
		public double Spacing
		{
			get => (double)GetValue(SpacingProperty);
			set => SetValue(SpacingProperty, value);
		}

		public static readonly DependencyProperty SpacingProperty = Laying(nameof(Spacing), typeof(double), 4d);

		private static DependencyProperty Laying(string name, Type type, object value) =>
			DependencyProperty.Register(name, type, typeof(ToolGroupPanel), new PropertyMetadata(value, (d, _) => ((ToolGroupPanel)d).InvalidateMeasure()));

		protected override Size MeasureOverride(Size availableSize)
		{
			if (Children.Count == 0) return default;
			var width = Columns > 0 ? availableSize.Width / Columns : double.PositiveInfinity;
			foreach (var child in Children) child.Measure(new Size(width, double.PositiveInfinity));
			if (Columns == 0)
			{
				return new Size(Children.Sum(c => c.DesiredSize.Width) + (Children.Count - 1) * Spacing, Children.Max(c => c.DesiredSize.Height));
			}
			var rows = Rows();
			return new Size(Columns * Children.Max(c => c.DesiredSize.Width), rows.Sum(RowHeight) + (rows.Length - 1) * Spacing);
		}

		protected override Size ArrangeOverride(Size finalSize)
		{
			double x = 0, y = 0;
			if (Columns == 0)
			{
				foreach (var child in Children)
				{
					child.Arrange(new Rect(x, 0, child.DesiredSize.Width, finalSize.Height));
					x += child.DesiredSize.Width + Spacing;
				}
				return finalSize;
			}
			foreach (var row in Rows())
			{
				var height = RowHeight(row);
				for (int i = 0; i < row.Length; i++) row[i].Arrange(new Rect(i * finalSize.Width / Columns, y, finalSize.Width / Columns, height));
				y += height + Spacing;
			}
			return finalSize;
		}

		private UIElement[][] Rows() => Children.Chunk(Columns).ToArray();

		private static double RowHeight(UIElement[] row) => row.Max(c => c.DesiredSize.Height);
	}
}
