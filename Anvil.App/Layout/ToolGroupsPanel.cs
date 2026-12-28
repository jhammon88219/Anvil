using System;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Anvil.Models;
using Windows.Foundation;

namespace Anvil.Layout
{
	/// <summary>
	/// Lays out groups of tools with a mark between them: over as many lines as the width asks for, a group never broken, and a mark only
	/// between two groups on the same line. Or one under the other (<see cref="IsUpright"/>), with a mark between every two.
	/// </summary>
	/// <remarks>
	/// Important: the children take turns: a group, a mark, a group, a mark, a group. The rules for the lines are ToolGroupLines (Core).
	/// </remarks>
	public sealed partial class ToolGroupsPanel : Panel
	{
		// Where a mark that has no place on a line goes. Hiding it by Visibility here would ask for another layout from inside this one.
		private const double OutOfSight = -10000;

		/// <summary>One group under the other, for a panel only as wide as a tool.</summary>
		public bool IsUpright
		{
			get => (bool)GetValue(IsUprightProperty);
			set => SetValue(IsUprightProperty, value);
		}

		public static readonly DependencyProperty IsUprightProperty = Laying(nameof(IsUpright), typeof(bool), false);

		/// <summary>The room between two groups, the mark in the middle of it.</summary>
		public double Gap
		{
			get => (double)GetValue(GapProperty);
			set => SetValue(GapProperty, value);
		}

		public static readonly DependencyProperty GapProperty = Laying(nameof(Gap), typeof(double), 34d);

		/// <summary>How small that may get to keep every group on one line.</summary>
		public double LeastGap
		{
			get => (double)GetValue(LeastGapProperty);
			set => SetValue(LeastGapProperty, value);
		}

		public static readonly DependencyProperty LeastGapProperty = Laying(nameof(LeastGap), typeof(double), 18d);

		/// <summary>The room between two lines.</summary>
		public double LineSpacing
		{
			get => (double)GetValue(LineSpacingProperty);
			set => SetValue(LineSpacingProperty, value);
		}

		public static readonly DependencyProperty LineSpacingProperty = Laying(nameof(LineSpacing), typeof(double), 4d);

		private static DependencyProperty Laying(string name, Type type, object value) =>
			DependencyProperty.Register(name, type, typeof(ToolGroupsPanel), new PropertyMetadata(value, (d, _) => ((ToolGroupsPanel)d).InvalidateMeasure()));

		private UIElement[] Groups => Children.Where((_, i) => i % 2 == 0).ToArray();

		protected override Size MeasureOverride(Size availableSize)
		{
			foreach (var child in Children) child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
			return Place(availableSize.Width, arrange: false);
		}

		protected override Size ArrangeOverride(Size finalSize)
		{
			Place(finalSize.Width, arrange: true);
			return finalSize;
		}

		// ONE pass for both, so a group can never be measured on one line and placed on another. Returns the size it all takes.
		private Size Place(double room, bool arrange)
		{
			var groups = Groups;
			if (groups.Length == 0) return default;
			double width = 0, y = 0;

			if (IsUpright)
			{
				width = groups.Max(g => g.DesiredSize.Width);
				var center = (double.IsInfinity(room) ? width : room) / 2;
				for (int i = 0; i < groups.Length; i++)
				{
					if (arrange) PutAt(groups[i], center, y + groups[i].DesiredSize.Height / 2);
					y += groups[i].DesiredSize.Height;
					if (i == groups.Length - 1) break;
					if (arrange) PutAt(MarkAfter(i), center, y + Gap / 2);
					y += Gap;
				}
				return new Size(width, y);
			}

			var lines = ToolGroupLines.Of(groups.Select(g => g.DesiredSize.Width).ToArray(), room, Gap, LeastGap);
			foreach (var line in lines)
			{
				var height = groups.Skip(line.First).Take(line.Count).Max(g => g.DesiredSize.Height);
				double x = 0;
				for (int i = line.First; i < line.First + line.Count; i++)
				{
					var size = groups[i].DesiredSize;
					if (arrange) PutAt(groups[i], x + size.Width / 2, y + height / 2);
					x += size.Width;
					bool isLast = i == line.First + line.Count - 1;
					if (arrange && i < groups.Length - 1) PutAt(MarkAfter(i), isLast ? OutOfSight : x + line.Gap / 2, y + height / 2);
					if (!isLast) x += line.Gap;
				}
				width = Math.Max(width, x);
				y += height + LineSpacing;
			}
			return new Size(width, y - LineSpacing);
		}

		private UIElement MarkAfter(int group) => Children[2 * group + 1];

		private static void PutAt(UIElement element, double middleX, double middleY)
		{
			var size = element.DesiredSize;
			element.Arrange(new Rect(middleX - size.Width / 2, middleY - size.Height / 2, size.Width, size.Height));
		}
	}
}
