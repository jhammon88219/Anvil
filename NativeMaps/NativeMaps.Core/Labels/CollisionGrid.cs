using System;
using System.Collections.Generic;

namespace NativeMaps.Core.Labels
{
	/// <summary>A screen rectangle in pixels.</summary>
	public readonly record struct ScreenBox(double Left, double Top, double Right, double Bottom)
	{
		public bool Overlaps(ScreenBox other) => Left < other.Right && other.Left < Right && Top < other.Bottom && other.Top < Bottom;
	}

	/// <summary>
	/// Remembers the screen boxes already taken by labels and answers "is this box free?" quickly. The view is cut into
	/// square cells; each box is listed in the cells it touches, so a check only compares against nearby boxes instead of
	/// every label placed so far.
	/// </summary>
	public sealed class CollisionGrid
	{
		private const double CellSize = 64;

		private List<ScreenBox>?[] _cells = [];
		private int _columns;
		private int _rows;

		public int Count { get; private set; }

		/// <summary>Empties the grid and sizes it for a view of <paramref name="width"/> x <paramref name="height"/> pixels.</summary>
		public void Reset(double width, double height)
		{
			_columns = Math.Max(1, (int)Math.Ceiling(width / CellSize));
			_rows = Math.Max(1, (int)Math.Ceiling(height / CellSize));
			if (_cells.Length < _columns * _rows)
				_cells = new List<ScreenBox>?[_columns * _rows];
			foreach (var cell in _cells)
				cell?.Clear();
			Count = 0;
		}

		/// <summary>
		/// Takes all the boxes (one label's letters, say) if none of them overlaps a taken box, or none of them. Boxes in
		/// the group may overlap each other.
		/// </summary>
		public bool TryInsertAll(IReadOnlyList<ScreenBox> boxes)
		{
			foreach (var box in boxes)
			{
				if (IsTaken(box))
					return false;
			}
			foreach (var box in boxes)
				Insert(box);
			Count++;
			return true;
		}

		/// <summary>Takes the box if no taken box overlaps it; returns whether it was taken. Parts outside the view are ignored.</summary>
		public bool TryInsert(ScreenBox box)
		{
			if (IsTaken(box))
				return false;
			Insert(box);
			Count++;
			return true;
		}

		private bool IsTaken(ScreenBox box)
		{
			var (minColumn, minRow, maxColumn, maxRow) = CellRange(box);
			for (var row = minRow; row <= maxRow; row++)
			{
				for (var column = minColumn; column <= maxColumn; column++)
				{
					var cell = _cells[row * _columns + column];
					if (cell == null)
						continue;
					foreach (var taken in cell)
					{
						if (taken.Overlaps(box))
							return true;
					}
				}
			}
			return false;
		}

		private void Insert(ScreenBox box)
		{
			var (minColumn, minRow, maxColumn, maxRow) = CellRange(box);
			for (var row = minRow; row <= maxRow; row++)
			{
				for (var column = minColumn; column <= maxColumn; column++)
					(_cells[row * _columns + column] ??= new List<ScreenBox>()).Add(box);
			}
		}

		private (int MinColumn, int MinRow, int MaxColumn, int MaxRow) CellRange(ScreenBox box) =>
			(Math.Clamp((int)Math.Floor(box.Left / CellSize), 0, _columns - 1),
			 Math.Clamp((int)Math.Floor(box.Top / CellSize), 0, _rows - 1),
			 Math.Clamp((int)Math.Floor(box.Right / CellSize), 0, _columns - 1),
			 Math.Clamp((int)Math.Floor(box.Bottom / CellSize), 0, _rows - 1));
	}
}
