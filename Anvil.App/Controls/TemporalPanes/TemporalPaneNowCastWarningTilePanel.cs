using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.System;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>
	/// Lays out the NowCast warning tiles (declared as its children in TemporalPaneNowCastWarningCards.xaml) and owns dragging
	/// one to a new place. Makes no elements. A Panel because the rules below are computed geometry no stock panel has.
	/// </summary>
	/// <remarks>
	/// Important: THE RULES (the user's design, 2026-12-11, mock-up canvas "NowCast warning band: more rows", round 3):
	/// - COLUMNS: as many as fit at <see cref="TileMinWidth"/> each with <see cref="Spacing"/> between, so a wider pane
	///   gives every row one more tile and the tiles flow up from the rows below, in their order.
	/// - FIXED HEIGHTS: a row is always one of <see cref="TemporalPaneNowCastWarningTile.HeightFor"/>'s whole-line steps,
	///   whatever is in effect: the min (band and count), then one, two, three whole state lines (the max).
	/// - <see cref="OpenHeight"/> (the drag of the handle under the cards) fills the rows ONE AT A TIME, top first (2026-12-14, the user's call):
	///   a row steps from the min through every whole-line step to the max before the next row shows, and that row then
	///   opens at the min (once the handle has gone half its room) and steps up the same way. All rows at the max is the
	///   section's max height (<see cref="MostHeight"/>). Every step is taken when the handle is halfway to it. Dragging
	///   smaller runs the same steps backwards: the last row shrinks to the min and goes before the row above it shrinks.
	/// - <see cref="SnappedHeight"/> is what that came to: the handle sits under it, so a drag starts from there.
	///
	/// Important: THE CARD DRAG (the layer list's way, DragMoveLayerExpanderHost): a tile's grip reports press / move /
	/// release here. NOTHING MOVES IN THE VISUAL TREE DURING A DRAG: removing an element cancels its pointer capture, and a
	/// layout pass mid-drag can flip the cursor to the arrow (docs/bugs.md U15). So the dragged tile and the tiles it
	/// passes only TRANSLATE (a tall tile passing into a short row is CLIPPED to it, also render-only); the real
	/// Children.Move happens once, on release, then <see cref="Reordered"/>. Only the places showing are drop places.
	/// Escape or a lost capture puts everything back.
	/// </remarks>
	public sealed partial class TemporalPaneNowCastWarningTilePanel : Panel
	{
		public const double TileMinWidth = 112;
		public const double Spacing = 8;
		private const double DragSlop = 4;
		private static readonly TimeSpan SlideTime = TimeSpan.FromMilliseconds(140);

		private int _columns = 1;
		private double[] _rowHeights = Array.Empty<double>(); // the rows showing, top first
		private Rect[] _slots = Array.Empty<Rect>();

		public TemporalPaneNowCastWarningTilePanel()
		{
			_escapeHandler = OnEscape;
		}

		/// <summary>The height the handle asks for (px). Up to the max = the top row alone at that (snapped) height.</summary>
		public double OpenHeight
		{
			get => (double)GetValue(OpenHeightProperty);
			set => SetValue(OpenHeightProperty, value);
		}
		public static readonly DependencyProperty OpenHeightProperty =
			DependencyProperty.Register(nameof(OpenHeight), typeof(double), typeof(TemporalPaneNowCastWarningTilePanel),
				new PropertyMetadata(0.0, (d, _) => ((TemporalPaneNowCastWarningTilePanel)d).InvalidateMeasure()));

		/// <summary>A card was dragged to a new place. Read the new <see cref="Order"/>.</summary>
		public event EventHandler? Reordered;

		/// <summary>The top row's height: a card's max.</summary>
		public static double FullRowHeight => TemporalPaneNowCastWarningTile.HeightFor(TemporalPaneNowCastWarningTile.MaxLines);

		/// <summary>A row's least height: a card's band and count.</summary>
		public static double MinRowHeight => TemporalPaneNowCastWarningTile.HeightFor(0);

		// Both are worked out from a width and not read off the last layout, so they are right while the panel is hidden too
		// (the cards shut, before it was ever laid out).

		/// <summary>Every row at the max: the most the cards can open to at a width.</summary>
		public double MostHeight(double width) => RowCountFor(ColumnsFor(width)) * (FullRowHeight + Spacing) - Spacing;

		/// <summary>What <see cref="OpenHeight"/> snaps to at a width: the height the cards take.</summary>
		public double SnappedHeight(double width) => Total(RowsFor(OpenHeight, ColumnsFor(width)));

		/// <summary>The cards' names (x:Name), first first: the saved order.</summary>
		public IReadOnlyList<string> Order => Children.OfType<FrameworkElement>().Select(x => x.Name).ToList();

		/// <summary>Puts the cards in a saved order. Unknown names are skipped; cards the list doesn't name keep their
		/// declared order after the named ones.</summary>
		public void ApplyOrder(IReadOnlyList<string> names)
		{
			var place = 0;
			foreach (var name in names)
			{
				for (var i = place; i < Children.Count; i++)
				{
					if ((Children[i] as FrameworkElement)?.Name != name) { continue; }
					if (i != place) { Children.Move((uint)i, (uint)place); }
					place++;
					break;
				}
			}
		}

		protected override Size MeasureOverride(Size availableSize)
		{
			var n = Children.Count;
			if (n == 0) { return new Size(0, 0); }
			var width = double.IsInfinity(availableSize.Width) ? n * (TileMinWidth + Spacing) - Spacing : availableSize.Width;
			_columns = ColumnsFor(width);
			var columnWidth = Math.Max(0, (width - Spacing * (_columns - 1)) / _columns);
			_rowHeights = RowsFor(OpenHeight, _columns);

			for (var i = 0; i < n; i++)
			{
				var row = i / _columns;
				var h = row < _rowHeights.Length ? _rowHeights[row] : 0;
				Children[i].Measure(new Size(h > 0 ? columnWidth : 0, h));
			}
			return new Size(width, Total(_rowHeights));
		}

		private int ColumnsFor(double width) =>
			Math.Clamp((int)Math.Floor((width + Spacing) / (TileMinWidth + Spacing)), 1, Math.Max(1, Children.Count));

		private int RowCountFor(int columns) => (Children.Count + columns - 1) / columns;

		// One row at a time, each filled min to max before the next opens. The top row always shows; a further row opens (at
		// the min) once the handle has gone half of the min row's room past the row above at its max.
		private double[] RowsFor(double openHeight, int columns)
		{
			var full = FullRowHeight;
			var rows = new List<double> { Snap(openHeight) };
			var room = openHeight - full;
			while (rows[^1] >= full && rows.Count < RowCountFor(columns) && room >= (MinRowHeight + Spacing) / 2)
			{
				rows.Add(Snap(room - Spacing));
				room -= full + Spacing;
			}
			return rows.ToArray();
		}

		private static double Total(double[] rows) => rows.Sum() + (rows.Length - 1) * Spacing;

		// The tallest whole-line step that the height has passed the halfway mark to.
		private static double Snap(double height)
		{
			var step = MinRowHeight;
			for (var lines = 1; lines <= TemporalPaneNowCastWarningTile.MaxLines; lines++)
			{
				var next = TemporalPaneNowCastWarningTile.HeightFor(lines);
				if (height >= (step + next) / 2) { step = next; }
			}
			return step;
		}

		protected override Size ArrangeOverride(Size finalSize)
		{
			var n = Children.Count;
			if (n == 0) { return finalSize; }
			var columnWidth = Math.Max(0, (finalSize.Width - Spacing * (_columns - 1)) / _columns);
			var rowTops = new double[_rowHeights.Length];
			for (var r = 1; r < rowTops.Length; r++) { rowTops[r] = rowTops[r - 1] + _rowHeights[r - 1] + Spacing; }
			_slots = new Rect[n];
			for (var i = 0; i < n; i++)
			{
				var row = i / _columns;
				var column = i % _columns;
				_slots[i] = row >= _rowHeights.Length
					? new Rect(0, 0, 0, 0) // a hidden row: no size, no hit-testing
					: new Rect(column * (columnWidth + Spacing), rowTops[row], columnWidth, _rowHeights[row]);
				Children[i].Arrange(_slots[i]);
			}
			return finalSize;
		}

		// -- THE CARD DRAG --

		private TemporalPaneNowCastWarningTile? _dragged;
		private int _from;
		private int _to;
		private bool _lifted;
		private Point _pressPoint;
		private UIElement? _escapeRoot;
		private readonly KeyEventHandler _escapeHandler; // one instance, so RemoveHandler finds what AddHandler added

		private int ShownSlots => _slots.Count(r => r.Height > 0);

		internal void CardPressed(TemporalPaneNowCastWarningTile tile, UIElement grip, PointerRoutedEventArgs e)
		{
			if (_dragged is not null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) { return; }
			var from = Children.IndexOf(tile);
			if (from < 0 || from >= _slots.Length || !grip.CapturePointer(e.Pointer)) { return; }
			_dragged = tile;
			_from = _to = from;
			_lifted = false;
			_pressPoint = e.GetCurrentPoint(this).Position;
			e.Handled = true;
		}

		internal void CardMoved(TemporalPaneNowCastWarningTile tile, PointerRoutedEventArgs e)
		{
			if (!ReferenceEquals(tile, _dragged)) { return; }
			var p = e.GetCurrentPoint(this).Position;
			var dx = p.X - _pressPoint.X;
			var dy = p.Y - _pressPoint.Y;
			if (!_lifted)
			{
				if (Math.Abs(dx) < DragSlop && Math.Abs(dy) < DragSlop) { return; }
				Lift();
			}
			tile.Translation = new Vector3((float)dx, (float)dy, 0);

			// The drop place = the showing slot whose centre is nearest the pointer.
			var best = _to;
			var bestDistance = double.MaxValue;
			for (var i = 0; i < ShownSlots; i++)
			{
				var r = _slots[i];
				var cx = r.X + r.Width / 2 - p.X;
				var cy = r.Y + r.Height / 2 - p.Y;
				var distance = cx * cx + cy * cy;
				if (distance < bestDistance) { bestDistance = distance; best = i; }
			}
			if (best != _to)
			{
				_to = best;
				ShowShifts();
			}
			e.Handled = true;
		}

		internal void CardReleased(TemporalPaneNowCastWarningTile tile, UIElement grip, PointerRoutedEventArgs e)
		{
			if (!ReferenceEquals(tile, _dragged)) { return; }
			EndDrag(commit: _lifted && _to != _from);
			grip.ReleasePointerCapture(e.Pointer);
			e.Handled = true;
		}

		// Capture taken away mid-drag (Alt+Tab, a lost pointer): everything goes back.
		internal void CardCaptureLost(TemporalPaneNowCastWarningTile tile)
		{
			if (ReferenceEquals(tile, _dragged)) { EndDrag(commit: false); }
		}

		private void Lift()
		{
			_lifted = true;
			_dragged!.SetLifted(true);
			Canvas.SetZIndex(_dragged, 1);
			foreach (var child in Children)
			{
				child.TranslationTransition = ReferenceEquals(child, _dragged) ? null : new Vector3Transition { Duration = SlideTime };
			}
			_escapeRoot = XamlRoot?.Content;
			_escapeRoot?.AddHandler(KeyDownEvent, _escapeHandler, true);
		}

		private void OnEscape(object sender, KeyRoutedEventArgs e)
		{
			if (e.Key != VirtualKey.Escape || _dragged is null) { return; }
			EndDrag(commit: false);
			e.Handled = true;
		}

		// Every card between the two places slides one place toward the gap the dragged card left.
		private void ShowShifts()
		{
			for (var i = 0; i < Children.Count && i < _slots.Length; i++)
			{
				var child = Children[i];
				if (ReferenceEquals(child, _dragged)) { continue; }
				var to = i;
				if (_from < _to && i > _from && i <= _to) { to = i - 1; }
				else if (_to < _from && i >= _to && i < _from) { to = i + 1; }
				var here = _slots[i];
				var there = _slots[to];
				child.Translation = new Vector3((float)(there.X - here.X), (float)(there.Y - here.Y), 0);
				child.Clip = there.Height < here.Height
					? new RectangleGeometry { Rect = new Rect(0, 0, here.Width, there.Height) }
					: null;
			}
		}

		// Every way a drag ends comes through here; the state is cleared FIRST, so a capture-lost raised by what follows
		// (the Children.Move, the capture release) finds no drag.
		private void EndDrag(bool commit)
		{
			var tile = _dragged;
			if (tile is null) { return; }
			_dragged = null;
			var from = _from;
			var to = _to;
			var lifted = _lifted;
			_lifted = false;
			_escapeRoot?.RemoveHandler(KeyDownEvent, _escapeHandler);
			_escapeRoot = null;
			foreach (var child in Children)
			{
				child.TranslationTransition = null;
				child.Translation = Vector3.Zero;
				child.Clip = null;
			}
			Canvas.SetZIndex(tile, 0);
			if (lifted) { tile.SetLifted(false); }
			if (!commit) { return; }
			Children.Move((uint)from, (uint)to);
			Reordered?.Invoke(this, EventArgs.Empty);
		}
	}
}
