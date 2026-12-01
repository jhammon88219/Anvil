using System;

namespace NativeMaps.Core.Cameras
{
	/// <summary>
	/// How a map view is split into panes: a grid of equal panes, all showing the same place at the same zoom (one camera),
	/// with a gap of <see cref="Gutter"/> pixels between them. For side-by-side views of one place, such as two products of
	/// the same data, where a pan or zoom in any pane moves them all.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Panes are numbered across each row, rows from the top, so a 2 x 2 grid reads 0 1 / 2 3. With
	/// <see cref="BottomRowFirst"/> the rows are counted from the bottom instead (2 3 / 0 1), which keeps pane 0 at the
	/// bottom left. Pane 0 is the primary pane: the one a view's overlay sits in.
	/// </para>
	/// <para>
	/// The panes share the space left over by the gutters equally, the way a grid of star-sized columns and rows with fixed
	/// gutter columns between them does, so XAML laid over the panes can line up with them exactly.
	/// </para>
	/// </remarks>
	/// <param name="Columns">Panes across (at least 1).</param>
	/// <param name="Rows">Panes down (at least 1).</param>
	/// <param name="Gutter">The gap between neighbouring panes, in device-independent pixels.</param>
	/// <param name="BottomRowFirst">Number the rows from the bottom up, so pane 0 is at the bottom left.</param>
	public sealed record MapPanes(int Columns, int Rows, double Gutter = 0, bool BottomRowFirst = false)
	{
		/// <summary>One pane filling the view (the default).</summary>
		public static MapPanes Single { get; } = new(1, 1);

		/// <summary>How many panes there are.</summary>
		public int Count => SafeColumns * SafeRows;

		private int SafeColumns => Math.Max(1, Columns);

		private int SafeRows => Math.Max(1, Rows);

		private double SafeGutter => Math.Max(0, Gutter);

		/// <summary>The size every pane has in a view of <paramref name="width"/> by <paramref name="height"/>.</summary>
		public (double Width, double Height) PaneSize(double width, double height) =>
			(Math.Max(0, (width - SafeGutter * (SafeColumns - 1)) / SafeColumns),
			 Math.Max(0, (height - SafeGutter * (SafeRows - 1)) / SafeRows));

		/// <summary>
		/// Where pane <paramref name="pane"/> is in a view of <paramref name="width"/> by <paramref name="height"/>: its
		/// left and top edges and its size. A pane number out of range gives pane 0.
		/// </summary>
		public PaneBounds Bounds(int pane, double width, double height)
		{
			if (pane < 0 || pane >= Count)
				pane = 0;
			var (paneWidth, paneHeight) = PaneSize(width, height);
			var column = pane % SafeColumns;
			var row = pane / SafeColumns;
			if (BottomRowFirst)
				row = SafeRows - 1 - row;
			return new PaneBounds(column * (paneWidth + SafeGutter), row * (paneHeight + SafeGutter), paneWidth, paneHeight);
		}

		/// <summary>
		/// The pane a point of the view is in. A point in a gutter, or outside the view, counts for the nearest pane.
		/// </summary>
		public int PaneAt(double x, double y, double width, double height)
		{
			var (paneWidth, paneHeight) = PaneSize(width, height);
			var column = Nearest(x, paneWidth, SafeColumns);
			var row = Nearest(y, paneHeight, SafeRows);
			if (BottomRowFirst)
				row = SafeRows - 1 - row;
			return row * SafeColumns + column;
		}

		// Which cell along one axis a coordinate falls in, a gutter counting half to each side.
		private int Nearest(double at, double cell, int cells)
		{
			if (cells == 1 || cell <= 0)
				return 0;
			var index = (int)Math.Floor((at + SafeGutter / 2) / (cell + SafeGutter));
			return Math.Clamp(index, 0, cells - 1);
		}
	}

	/// <summary>A pane's place in its view, in device-independent pixels from the view's top-left corner.</summary>
	public readonly record struct PaneBounds(double X, double Y, double Width, double Height)
	{
		/// <summary>Whether a point of the view is inside this pane (edges included).</summary>
		public bool Contains(double x, double y) => x >= X && y >= Y && x <= X + Width && y <= Y + Height;
	}
}
