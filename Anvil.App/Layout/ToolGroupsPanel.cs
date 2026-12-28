using System;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Anvil.Models;
using Windows.Foundation;

namespace Anvil.Layout
{
	/// <summary>
	/// Lays out groups of tools with a mark between them: over the lines the room asks for, a group never broken, and a mark only between
	/// two groups on the same line. Or one under the other (<see cref="IsUpright"/>), with a mark between every two.
	/// </summary>
	/// <remarks>
	/// Important: the children take turns: a group, a mark, a group, a mark, a group. The rules for the lines are ToolGroupLines (Core).
	/// </remarks>
	public sealed partial class ToolGroupsPanel : Panel
	{
		// Where a mark that has no place on a line goes. Hiding it by Visibility here would ask for another layout from inside this one.
		private const double OutOfSight = -10000;

		/// <summary>One group under the other.</summary>
		public bool IsUpright
		{
			get => (bool)GetValue(IsUprightProperty);
			set => SetValue(IsUprightProperty, value);
		}

		public static readonly DependencyProperty IsUprightProperty = Laying(nameof(IsUpright), typeof(bool), false);

		/// <summary>Upright only: the groups fill the width there is, up to this. 0 = they are as wide as the widest of them.</summary>
		public double FillsTo
		{
			get => (double)GetValue(FillsToProperty);
			set => SetValue(FillsToProperty, value);
		}

		public static readonly DependencyProperty FillsToProperty = Laying(nameof(FillsTo), typeof(double), 0d);

		/// <summary>How many lines there should be. The width can ask for more.</summary>
		public int Lines
		{
			get => (int)GetValue(LinesProperty);
			set => SetValue(LinesProperty, value);
		}

		public static readonly DependencyProperty LinesProperty = Laying(nameof(Lines), typeof(int), 1);

		/// <summary>The room between two groups, the mark in the middle of it.</summary>
		public double Gap
		{
			get => (double)GetValue(GapProperty);
			set => SetValue(GapProperty, value);
		}

		public static readonly DependencyProperty GapProperty = Laying(nameof(Gap), typeof(double), 21d);

		/// <summary>How small that may get on a line before the groups take one more.</summary>
		public double LeastGap
		{
			get => (double)GetValue(LeastGapProperty);
			set => SetValue(LeastGapProperty, value);
		}

		public static readonly DependencyProperty LeastGapProperty = Laying(nameof(LeastGap), typeof(double), 13d);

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

		private bool Fills => IsUpright && FillsTo > 0;

		protected override Size MeasureOverride(Size availableSize)
		{
			var width = Fills ? Math.Min(availableSize.Width, FillsTo) : double.PositiveInfinity;
			foreach (var child in Children) child.Measure(new Size(width, double.PositiveInfinity));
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
			return IsUpright ? PlaceUpright(groups, room, arrange) : PlaceOnLines(groups, room, arrange);
		}

		private Size PlaceUpright(UIElement[] groups, double room, bool arrange)
		{
			var width = Fills ? Math.Min(room, FillsTo) : groups.Max(g => g.DesiredSize.Width);
			double y = 0;
			for (int i = 0; i < groups.Length; i++)
			{
				var height = groups[i].DesiredSize.Height;
				if (arrange) groups[i].Arrange(new Rect(0, y, width, height));
				y += height;
				if (i == groups.Length - 1) break;
				var mark = MarkAfter(i);
				var thick = mark.DesiredSize.Height;
				if (arrange) mark.Arrange(new Rect(0, y + (Gap - thick) / 2, width, thick));
				y += Gap;
			}
			return new Size(width, y);
		}

		private Size PlaceOnLines(UIElement[] groups, double room, bool arrange)
		{
			double width = 0, y = 0;
			foreach (var line in ToolGroupLines.Of(groups.Select(g => g.DesiredSize.Width).ToArray(), room, Gap, LeastGap, Lines))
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
