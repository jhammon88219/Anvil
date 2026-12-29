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
using Anvil.Models;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>
	/// Lays out the NowCast warning tiles (declared as its children in TemporalPaneNowCastWarningCards.xaml) and owns dragging
	/// one to a new place. Makes no elements. A Panel because the places are computed geometry no stock panel has.
	/// </summary>
	/// <remarks>
	/// THE PLACES are Core's <see cref="WarningCardsLayout"/>; the section works it out for its size and hands it over (<see cref="Show"/>).
	///
	/// Important: THE CARD DRAG (the layer list's way, DragMoveLayerExpanderHost): a tile's grip reports press / move /
	/// release here. NOTHING MOVES IN THE VISUAL TREE DURING A DRAG: removing an element cancels its pointer capture, and a
	/// layout pass mid-drag can flip the cursor to the arrow (docs/bugs.md U15). So the dragged tile and the tiles it
	/// passes only TRANSLATE; the real Children.Move happens once, on release, then <see cref="Reordered"/>.
	/// Escape or a lost capture puts everything back.
	/// </remarks>
	public sealed partial class TemporalPaneNowCastWarningTilePanel : Panel
	{
		private const double DragSlop = 4;
		private static readonly TimeSpan SlideTime = TimeSpan.FromMilliseconds(140);

		private WarningCardsLayout? _layout;
		private Rect[] _slots = Array.Empty<Rect>();

		public TemporalPaneNowCastWarningTilePanel()
		{
			_escapeHandler = OnEscape;
		}

		/// <summary>A card was dragged to a new place. Read the new <see cref="Order"/>.</summary>
		public event EventHandler? Reordered;

		/// <summary>Lays the tiles out this way. One with the same places as now changes nothing, so a poll asks for no layout.</summary>
		internal void Show(WarningCardsLayout layout)
		{
			// Always: the tiles can be in another order than last time, in the same places.
			for (var i = 0; i < Children.Count && i < layout.Slots.Count; i++)
			{
				if (Children[i] is not TemporalPaneNowCastWarningTile tile) { continue; }
				tile.Shape = layout.Shape;
				tile.IsOnScreen = layout.Slots[i].IsShown;
				tile.IsDivided = layout.Slots[i].IsDivided;
			}
			if (_layout is { } now && now.Shape == layout.Shape && now.Height == layout.Height && now.Slots.SequenceEqual(layout.Slots)) { return; }
			_layout = layout;
			InvalidateMeasure();
			InvalidateArrange();
		}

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
			for (var i = 0; i < Children.Count; i++) { var r = SlotOf(i); Children[i].Measure(new Size(r.Width, r.Height)); }
			var width = double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width;
			return new Size(width, _layout?.Height ?? 0);
		}

		protected override Size ArrangeOverride(Size finalSize)
		{
			_slots = Enumerable.Range(0, Children.Count).Select(SlotOf).ToArray();
			for (var i = 0; i < _slots.Length; i++) { Children[i].Arrange(_slots[i]); }
			return finalSize;
		}

		private Rect SlotOf(int i) =>
			_layout is { } layout && i < layout.Slots.Count && layout.Slots[i] is { IsShown: true } s ? new Rect(s.X, s.Y, s.Width, s.Height) : new Rect(0, 0, 0, 0);

		// -- THE CARD DRAG --

		private TemporalPaneNowCastWarningTile? _dragged;
		private int _from;
		private int _to;
		private bool _lifted;
		private Point _pressPoint;
		private UIElement? _escapeRoot;
		private readonly KeyEventHandler _escapeHandler; // one instance, so RemoveHandler finds what AddHandler added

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

			// The drop place = the slot whose centre is nearest the pointer.
			var best = _to;
			var bestDistance = double.MaxValue;
			for (var i = 0; i < _slots.Length; i++)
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
			}
			Canvas.SetZIndex(tile, 0);
			if (lifted) { tile.SetLifted(false); }
			if (!commit) { return; }
			Children.Move((uint)from, (uint)to);
			Reordered?.Invoke(this, EventArgs.Empty);
		}
	}
}
