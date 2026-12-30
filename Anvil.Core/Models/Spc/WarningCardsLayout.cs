using System;
using System.Collections.Generic;
using System.Linq;

namespace Anvil.Models
{
	/// <summary>How NowCast's Warning Cards section shows each warning type.</summary>
	public enum WarningCardsShape
	{
		/// <summary>Not laid out yet.</summary>
		None,

		/// <summary>Its name and count, in one row or two.</summary>
		Counts,

		/// <summary>A line: name, count, arrows, states.</summary>
		Lines,

		/// <summary>A card.</summary>
		Cards,
	}

	/// <summary>Where one warning type goes. Not shown = there was no room for it.</summary>
	/// <param name="IsDivided">A line in a column right of another: a thin line stands left of it.</param>
	public readonly record struct WarningCardSlot(double X, double Y, double Width, double Height, bool IsShown = true, bool IsDivided = false);

	/// <summary>
	/// Places NowCast's warning types for the room there is (canvas row 22, 2026-12-28): the height picks the shape, the width how many go
	/// side by side.
	/// </summary>
	/// <remarks>
	/// Important: ALL AT ONCE = the user's own order, so each keeps its place. NOT ALL AT ONCE = those with a warning in effect go first, so
	/// none is out of sight while an empty one shows. The cards always keep the user's order: they are dragged to it.
	/// Important: ONLY WHOLE ROWS (the user's call, 2026-12-28): lines and cards get as high as it takes for the rows in view to fill the
	/// height, and a scroll settles on a row (<see cref="SettledRow"/>).
	/// </remarks>
	public sealed class WarningCardsLayout
	{
		/// <summary>The room each side of the view, and under it, in a section.</summary>
		public const double SectionSide = 15, SectionFoot = 5;

		/// <summary>The room left and right of the view in a strip.</summary>
		public const double StripLeft = 4, StripRight = 6;

		// Sizes come from the section's share of the window, so one meant to fit exactly can be a hair too small.
		private const double Slack = 1;

		private const double CountHeight = 26, CountRow = 32, CountLeastWidth = 100, CountGap = 6, MoreWidth = 26;
		private const double LineRow = 28, LineLeastWidth = 320, LineGap = 24;
		private const int MostLineColumns = 3;
		private const double CardLeastWidth = 112, CardGap = 8;

		/// <summary>How high it is from two rows of counts on, the lines, and the cards.</summary>
		public const double TwoRowsFrom = 2 * CountRow, LinesFrom = 3 * LineRow;

		/// <inheritdoc cref="TwoRowsFrom"/>
		public static double CardsFrom => CardHeight(3);

		/// <summary>How high it has to be for this many rows of cards, each with one state line.</summary>
		public static double CardsHeight(int rows) => rows * (CardHeight(1) + CardGap) - CardGap;

		/// <summary>A card's band, its count's line, and one of its state lines.</summary>
		public const double CardBand = 30, CardCount = 46, CardLine = 26;

		/// <summary>How high a card is with this many state lines. The rest is its padding (6 over, 10 under) and the rule (1 + 6 + 4).</summary>
		public static double CardHeight(int lines) => CardBand + 6 + CardCount + 11 + lines * CardLine + 10;

		private WarningCardsLayout(WarningCardsShape shape, WarningCardSlot[] slots, double height, double pitch = 0)
		{
			Shape = shape;
			Slots = slots;
			Height = height;
			Pitch = pitch;
		}

		public WarningCardsShape Shape { get; }

		/// <summary>One for each type, in the order they were given.</summary>
		public IReadOnlyList<WarningCardSlot> Slots { get; }

		/// <summary>How high all of it is. More than the room = it scrolls.</summary>
		public double Height { get; }

		/// <summary>From one row's top to the next one's, for a scroll to settle on. 0 = it never scrolls.</summary>
		public double Pitch { get; }

		/// <summary>The types with a warning in effect that there was no room for.</summary>
		public IReadOnlyList<int> Missing { get; private init; } = Array.Empty<int>();

		/// <summary>Where the "+2" that stands for them goes.</summary>
		public WarningCardSlot More { get; private init; }

		/// <summary>The layout for this room.</summary>
		/// <param name="width">What the types have, less the room at the sides.</param>
		/// <param name="height">The same, less the room under them.</param>
		/// <param name="isStrip">The section has no title row (DragDock's strip): one row of counts, whatever the height.</param>
		/// <param name="counts">How many warnings each type has in effect, in the user's order.</param>
		public static WarningCardsLayout For(double width, double height, bool isStrip, IReadOnlyList<int> counts)
		{
			width = Math.Max(0, width);
			height = Math.Max(0, height);
			if (isStrip) { return CountsFor(width, 1, (height - CountHeight) / 2, counts); }
			var room = height + Slack;
			return room >= CardsFrom ? CardsFor(width, height, counts.Count)
				: room >= LinesFrom ? LinesFor(width, height, counts)
				: CountsFor(width, room >= TwoRowsFrom ? 2 : 1, (CountRow - CountHeight) / 2, counts);
		}

		/// <summary>The row a scroll comes to rest on: the next one in the direction it went, so the smallest turn of the wheel moves one.</summary>
		/// <param name="offset">Where the scroll stopped.</param>
		/// <param name="from">The row it was resting on.</param>
		/// <param name="pitch"><see cref="Pitch"/>.</param>
		public static int SettledRow(double offset, int from, double pitch)
		{
			if (pitch <= 0) { return 0; }
			var rows = offset / pitch;
			var near = Slack / pitch;
			return Math.Max(0, (int)(rows > from ? Math.Ceiling(rows - near) : Math.Floor(rows + near)));
		}

		private static WarningCardsLayout CountsFor(double width, int rows, double top, IReadOnlyList<int> counts)
		{
			int Fit(double w) => Math.Clamp((int)Math.Floor((w + CountGap) / (CountLeastWidth + CountGap)), 1, Math.Max(1, counts.Count));
			var fit = Fit(width);
			var all = fit * rows >= counts.Count;
			var order = all ? Enumerable.Range(0, counts.Count).ToArray() : InEffectFirst(counts);
			var isShort = counts.Count(c => c > 0) > fit * rows;

			var slots = new WarningCardSlot[counts.Count];
			var at = 0;
			for (var row = 0; row < rows; row++)
			{
				// The last row makes room for the "+2".
				var rowWidth = isShort && row == rows - 1 ? Math.Max(0, width - MoreWidth - CountGap) : width;
				var across = isShort && row == rows - 1 ? Fit(rowWidth) : fit;
				var each = Math.Max(0, (rowWidth - CountGap * (across - 1)) / across);
				for (var i = 0; i < across && at < order.Length; i++, at++)
				{
					slots[order[at]] = new WarningCardSlot(i * (each + CountGap), top + row * CountRow, each, CountHeight);
				}
			}
			return new WarningCardsLayout(WarningCardsShape.Counts, slots, top + (rows - 1) * CountRow + CountHeight)
			{
				Missing = order.Skip(at).Where(i => counts[i] > 0).ToArray(),
				More = isShort ? new WarningCardSlot(Math.Max(0, width - MoreWidth), top + (rows - 1) * CountRow, MoreWidth, CountHeight) : default,
			};
		}

		private static WarningCardsLayout LinesFor(double width, double height, IReadOnlyList<int> counts)
		{
			var columns = Math.Clamp((int)Math.Floor((width + LineGap) / (LineLeastWidth + LineGap)), 1, MostLineColumns);
			var rows = RowsOf(counts.Count, columns);
			var inView = Math.Clamp((int)Math.Floor((height + Slack) / LineRow), 1, Math.Max(1, rows));
			var all = inView == rows;
			var pitch = all ? LineRow : height / inView;
			var order = all ? Enumerable.Range(0, counts.Count).ToArray() : InEffectFirst(counts);
			var each = Math.Max(0, (width - LineGap * (columns - 1)) / columns);

			var slots = new WarningCardSlot[counts.Count];
			for (var i = 0; i < order.Length; i++)
			{
				// All in view, they read down. Scrolling, across: those in effect are the top rows.
				var (column, row) = all ? (i / rows, i % rows) : (i % columns, i / columns);
				slots[order[i]] = new WarningCardSlot(column * (each + LineGap), row * pitch, each, pitch, IsDivided: column > 0);
			}
			return new WarningCardsLayout(WarningCardsShape.Lines, slots, rows * pitch, pitch);
		}

		private static WarningCardsLayout CardsFor(double width, double height, int count)
		{
			var columns = Math.Clamp((int)Math.Floor((width + CardGap) / (CardLeastWidth + CardGap)), 1, Math.Max(1, count));
			var rows = RowsOf(count, columns);
			// A row more as soon as each card in view still has a state line.
			var inView = Math.Clamp((int)Math.Floor((height + CardGap + Slack) / (CardHeight(1) + CardGap)), 1, Math.Max(1, rows));
			var pitch = (height + CardGap) / inView;
			var each = Math.Max(0, (width - CardGap * (columns - 1)) / columns);
			var slots = Enumerable.Range(0, count)
				.Select(i => new WarningCardSlot(i % columns * (each + CardGap), i / columns * pitch, each, pitch - CardGap))
				.ToArray();
			return new WarningCardsLayout(WarningCardsShape.Cards, slots, Math.Max(0, rows * pitch - CardGap), pitch);
		}

		private static int RowsOf(int count, int columns) => (count + columns - 1) / columns;

		private static int[] InEffectFirst(IReadOnlyList<int> counts) =>
			Enumerable.Range(0, counts.Count).OrderBy(i => counts[i] > 0 ? 0 : 1).ToArray(); // OrderBy keeps the user's order within each
	}
}
