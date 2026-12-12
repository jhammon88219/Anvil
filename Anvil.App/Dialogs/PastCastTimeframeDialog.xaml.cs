using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Anvil.ViewModels;

namespace Anvil.Dialogs
{
	/// <summary>The PastCast Timeframe window (see the XAML header): edits a <see cref="PastCastTimeframeDraft"/> and, on
	/// Load, writes it to the radar's pickers. The load itself is the caller's next step, so this window closes first and
	/// the loading screen has the map to itself.</summary>
	public sealed partial class PastCastTimeframeDialog : ContentDialog
	{
		// The time labels' width, read from the XAML's PastCastTimeframeDialogChipWidth so the two can't differ.
		private readonly double _chipWidth;

		// The track's border: the chip row is that much wider than the parts canvas on each side.
		private const double TrackBorder = 1;

		private enum DragPart { None, Window, Start, End }

		private DragPart _drag;

		// Where in the window the pointer grabbed it, in minutes from the window's start (so a drag doesn't jump).
		private double _grab;

		// Where the window is DRAWN, in minutes along the strip. While a part is dragged these follow the pointer (the
		// draft's free positions); otherwise they glide to the draft's own (snapped) start and end over SettleTime.
		private double _drawStart, _drawEnd;
		private double _settleFromStart, _settleFromEnd;
		private readonly System.Diagnostics.Stopwatch _settleClock = new();
		private bool _settling;
		private static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(140);

		// Whether the pointer is over each handle (for the lift).
		private bool _overStart, _overEnd;

		public PastCastTimeframeDialog(PastCastTimeframeDraft draft)
		{
			Draft = draft; // before InitializeComponent, or x:Bind silently breaks
			InitializeComponent();
			_chipWidth = (double)Resources["PastCastTimeframeDialogChipWidth"];
			// Note: handledEventsToo, so a press the parts' content marks handled still reaches the track. The parts are
			// ContentControls, not Buttons: a Button captures the pointer on press and the track's capture then fails.
			PastCastTimeframeDialogStripTrack.AddHandler(PointerPressedEvent, new PointerEventHandler(OnStripPointerPressed), true);
			// The draft lives exactly as long as this window, so the subscription needs no removal.
			Draft.PropertyChanged += OnDraftChanged;
			_drawStart = Draft.StartMinutes;
			_drawEnd = Draft.StartMinutes + Draft.DurationMinutes;
			// A glide still running when the window closes stops with it.
			Closed += (_, _) => StopSettling();
		}

		public PastCastTimeframeDraft Draft { get; }

		/// <summary>Su Mo Tu ... in the user's language, for the calendar's head.</summary>
		public IReadOnlyList<string> Weekdays { get; } = CultureInfo.CurrentCulture.DateTimeFormat.ShortestDayNames;

		/// <summary>Opens the window on what PastCast holds now and, on Load, loads into the map
		/// (<see cref="PastCastTimeframeDraft.ForMap"/> and <see cref="PastCastTimeframeDraft.LoadInto"/> hold the rules).
		/// Cancel gives <see cref="PastCastTimeframeLoad.None"/>.</summary>
		public static async Task<PastCastTimeframeLoad> ShowAsync(UIElement anchor, MapViewModel map, bool? showReportsOnly = null,
			(DateTimeOffset StartUtc, int DurationIndex)? radarWindow = null)
		{
			var draft = PastCastTimeframeDraft.ForMap(map, showReportsOnly, radarWindow);
			var dialog = new PastCastTimeframeDialog(draft) { XamlRoot = anchor.XamlRoot };
			if (await dialog.ShowAsync() != ContentDialogResult.Primary) return PastCastTimeframeLoad.None;
			return draft.LoadInto(map);
		}

		// ===== x:Bind functions =====

		public Visibility ShownWhen(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

		// The two Show modes' parts are hidden by OPACITY, not collapsed, so both keep their space and switching modes
		// never resizes the window (the user's ask, 2026-12-11). The hidden mode's parts also drop out of hit testing
		// and the Tab order (bound in the XAML).
		public double ShownOpacity(bool on) => on ? 1 : 0;

		public Visibility HasText(string? text) => string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;

		// ===== The Show doors: behaviour only =====
		// Two RadioButtons in one group (the window's "or" bar). Each one's tick follows the draft (one-way bind); a click
		// that checks one hands the choice to the draft, which flips the other.
		private void OnShowRadarChecked(object sender, RoutedEventArgs e) => Draft.ShowIndex = 0;
		private void OnShowReportsOnlyChecked(object sender, RoutedEventArgs e) => Draft.ShowIndex = 1;

		// ===== The calendar: behaviour only =====

		// PointerExited bubbles: leaving one day arrives here too, with the pointer still over the grid. Clear only when
		// the pointer is outside the grid's own bounds.
		private void OnDaysPointerExited(object sender, PointerRoutedEventArgs e)
		{
			var days = PastCastTimeframeDialogDays;
			var at = e.GetCurrentPoint(days).Position;
			if (at.X >= 0 && at.Y >= 0 && at.X < days.ActualWidth && at.Y < days.ActualHeight) return;
			Draft.ClearPoint();
		}

		// A day lost focus (it bubbles up here). Tabbing to the next day keeps the point; only focus leaving the calendar
		// clears it. By LostFocus the new element already has focus, so walk up from it.
		private void OnDaysLostFocus(object sender, RoutedEventArgs e)
		{
			for (var node = FocusManager.GetFocusedElement(XamlRoot) as DependencyObject; node is not null; node = VisualTreeHelper.GetParent(node))
				if (node == PastCastTimeframeDialogDays) return;
			Draft.ClearPoint();
		}

		// ===== The strip's moving parts: PLACED here (computed geometry), declared in the XAML =====
		// Note: positions come from the draft's shares of the strip times the strip's width; nothing else can say where a
		// handle goes, so this is code. The length rides centred above the window. The time labels point outward (start
		// to the left of its handle, end to the right) and are pushed back inside at the strip's ends.

		// While a part is dragged the pointer moves already set where it is drawn; any other change (a picker, an arrow key,
		// the end of a drag) glides there.
		private void OnDraftChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(PastCastTimeframeDraft.StartFraction) or nameof(PastCastTimeframeDraft.EndFraction))
			{
				if (_drag == DragPart.None) SettleToDraft();
				else PlaceStrip();
			}
		}

		private void OnStripTrackSizeChanged(object sender, SizeChangedEventArgs e) => PlaceStrip();

		// The length label is centred on its own width, which changes with its text ("2 h" to "1 h 30 min").
		private void OnStripLengthLabelSizeChanged(object sender, SizeChangedEventArgs e) => PlaceStrip();

		// ===== The glide: from where the window is drawn to the draft's start and end, easing out =====
		// Note: per-frame placement, because the window's WIDTH changes too and its parts are placed by PlaceStrip; a
		// storyboard can't animate Canvas positions computed from the strip's width.

		private void SettleToDraft()
		{
			_settleFromStart = _drawStart;
			_settleFromEnd = _drawEnd;
			_settleClock.Restart();
			if (!_settling) { _settling = true; CompositionTarget.Rendering += OnSettleFrame; }
		}

		private void OnSettleFrame(object? sender, object e)
		{
			var t = Math.Min(1, _settleClock.Elapsed / SettleTime);
			var ease = 1 - Math.Pow(1 - t, 3);
			double toStart = Draft.StartMinutes, toEnd = Draft.StartMinutes + Draft.DurationMinutes;
			_drawStart = _settleFromStart + (toStart - _settleFromStart) * ease;
			_drawEnd = _settleFromEnd + (toEnd - _settleFromEnd) * ease;
			PlaceStrip();
			if (t >= 1) StopSettling();
		}

		private void StopSettling()
		{
			if (!_settling) return;
			_settling = false;
			CompositionTarget.Rendering -= OnSettleFrame;
		}

		private void PlaceStrip()
		{
			var w = PastCastTimeframeDialogStripParts.ActualWidth;
			if (w <= 0) return;
			var perMinute = w / PastCastTimeframeDraft.SpanMinutes;
			var x0 = _drawStart * perMinute;
			var x1 = _drawEnd * perMinute;
			var xLong = (_drawStart + Math.Min(_drawEnd - _drawStart, PastCastTimeframeDraft.LongMinutes)) * perMinute;

			Canvas.SetLeft(PastCastTimeframeDialogStripWindow, x0);
			PastCastTimeframeDialogStripWindow.Width = Math.Max(1, x1 - x0);
			PastCastTimeframeDialogStripHatch.Width = Math.Max(0, x1 - xLong);
			Canvas.SetLeft(PastCastTimeframeDialogStripStartHandle, x0 - PastCastTimeframeDialogStripStartHandle.Width / 2);
			Canvas.SetLeft(PastCastTimeframeDialogStripEndHandle, x1 - PastCastTimeframeDialogStripEndHandle.Width / 2);

			// The chip row spans the track's OUTER width: shift by its border.
			var row = w + 2 * TrackBorder;
			var c0 = x0 + TrackBorder;
			var c1 = x1 + TrackBorder;
			var startLeft = Math.Clamp(c0 - _chipWidth, 0, Math.Max(0, row - 2 * _chipWidth));
			var endLeft = Math.Clamp(c1, startLeft + _chipWidth, Math.Max(startLeft + _chipWidth, row - _chipWidth));
			Canvas.SetLeft(PastCastTimeframeDialogStripStartChip, startLeft);
			Canvas.SetLeft(PastCastTimeframeDialogStripEndChip, endLeft);
			Canvas.SetLeft(PastCastTimeframeDialogStripStartDrop, c0);
			Canvas.SetLeft(PastCastTimeframeDialogStripEndDrop, c1);

			// The length: its bracket spans the window from handle to handle; its label sits centred on the bracket,
			// pushed back inside at the row's ends.
			Canvas.SetLeft(PastCastTimeframeDialogStripLengthBracket, c0);
			PastCastTimeframeDialogStripLengthBracket.Width = Math.Max(1, c1 - c0);
			var label = PastCastTimeframeDialogStripLengthLabel.ActualWidth;
			Canvas.SetLeft(PastCastTimeframeDialogStripLengthLabel, Math.Clamp((c0 + c1 - label) / 2, 0, Math.Max(0, row - label)));
		}

		// ===== The strip: behaviour only (its look is the XAML) =====
		// A press on the window's middle grabs it where it was pressed; on a handle, that end; anywhere else on the track,
		// the window centres there. The pointer is captured by the track, so the drag keeps going outside it.

		private double MinutesAt(PointerRoutedEventArgs e)
		{
			var w = PastCastTimeframeDialogStripParts.ActualWidth;
			return w <= 0 ? double.NaN : e.GetCurrentPoint(PastCastTimeframeDialogStripParts).Position.X / w * PastCastTimeframeDraft.SpanMinutes;
		}

		private void OnStripPointerPressed(object sender, PointerRoutedEventArgs e)
		{
			var at = MinutesAt(e);
			if (double.IsNaN(at)) return;
			StopSettling();
			_drag = PartUnder(e.OriginalSource as DependencyObject);
			switch (_drag)
			{
				case DragPart.Window:
					_grab = at - _drawStart;
					break;
				case DragPart.None:
					_drag = DragPart.Window;
					_grab = Draft.DurationMinutes / 2.0;
					DragTo(at);
					break;
			}
			UpdateLift();
			// The pressed part takes focus, so the arrow keys carry on from it (a ContentControl doesn't focus on a click).
			var part = _drag switch
			{
				DragPart.Start => PastCastTimeframeDialogStripStartHandle,
				DragPart.End => PastCastTimeframeDialogStripEndHandle,
				_ => PastCastTimeframeDialogStripWindow,
			};
			part.Focus(FocusState.Pointer);
			if (!PastCastTimeframeDialogStripTrack.CapturePointer(e.Pointer)) _drag = DragPart.None;
			e.Handled = true;
		}

		private void OnStripPointerMoved(object sender, PointerRoutedEventArgs e)
		{
			if (_drag == DragPart.None) return;
			DragTo(MinutesAt(e));
			e.Handled = true;
		}

		// The dragged part is DRAWN at the pointer (the draft's free position, inside the same limits) and the draft takes
		// the snapped value, so the times and the length still read in half-hour steps.
		private void DragTo(double at)
		{
			if (double.IsNaN(at)) return;
			switch (_drag)
			{
				case DragPart.Window:
					_drawStart = Draft.FreeWindowStart(at - _grab);
					_drawEnd = _drawStart + Draft.DurationMinutes;
					Draft.MoveWindowTo(at - _grab);
					break;
				case DragPart.Start:
					_drawStart = Draft.FreeStart(at);
					Draft.DragStartTo(at);
					_drawEnd = Draft.StartMinutes + Draft.DurationMinutes;
					break;
				case DragPart.End:
					_drawEnd = Draft.FreeEnd(at);
					Draft.DragEndTo(at);
					_drawStart = Draft.StartMinutes;
					break;
			}
			PlaceStrip();
		}

		private void OnStripPointerReleased(object sender, PointerRoutedEventArgs e)
		{
			PastCastTimeframeDialogStripTrack.ReleasePointerCapture(e.Pointer);
			EndDrag(e);
		}

		private void OnStripPointerCaptureLost(object sender, PointerRoutedEventArgs e) => EndDrag(e);

		// The drag is over: the window glides onto its snapped place, and each handle's lift follows the pointer again
		// (while the track held the pointer the handles heard no enter or leave).
		private void EndDrag(PointerRoutedEventArgs e)
		{
			if (_drag == DragPart.None) return;
			_drag = DragPart.None;
			_overStart = IsOver(PastCastTimeframeDialogStripStartHandle, e);
			_overEnd = IsOver(PastCastTimeframeDialogStripEndHandle, e);
			UpdateLift();
			SettleToDraft();
		}

		// ===== The handles' lift: behaviour only (its look is the handle style's LiftStates) =====
		// Note: a ContentControl has no pointer-over state of its own, so the enter and leave are heard here. A handle
		// stays lifted while it is dragged.

		private void OnStripHandlePointerEntered(object sender, PointerRoutedEventArgs e) => SetOver(sender, true);

		private void OnStripHandlePointerExited(object sender, PointerRoutedEventArgs e) => SetOver(sender, false);

		private void SetOver(object handle, bool over)
		{
			if (handle == PastCastTimeframeDialogStripStartHandle) _overStart = over;
			else _overEnd = over;
			UpdateLift();
		}

		private void UpdateLift()
		{
			VisualStateManager.GoToState(PastCastTimeframeDialogStripStartHandle, _overStart || _drag == DragPart.Start ? "Lifted" : "Resting", true);
			VisualStateManager.GoToState(PastCastTimeframeDialogStripEndHandle, _overEnd || _drag == DragPart.End ? "Lifted" : "Resting", true);
		}

		private static bool IsOver(FrameworkElement element, PointerRoutedEventArgs e)
		{
			var at = e.GetCurrentPoint(element).Position;
			return at.X >= 0 && at.Y >= 0 && at.X < element.ActualWidth && at.Y < element.ActualHeight;
		}

		// Which grab part the press landed on (walking up from what was hit to the track).
		private DragPart PartUnder(DependencyObject? hit)
		{
			for (var node = hit; node is not null && node != PastCastTimeframeDialogStripTrack; node = VisualTreeHelper.GetParent(node))
			{
				if (node == PastCastTimeframeDialogStripStartHandle) return DragPart.Start;
				if (node == PastCastTimeframeDialogStripEndHandle) return DragPart.End;
				if (node == PastCastTimeframeDialogStripWindow) return DragPart.Window;
			}
			return DragPart.None;
		}

		// Arrow keys on a focused part: one half-hour step. PreviewKeyDown, so the dialog's focus navigation doesn't take
		// the arrows first.
		private static int Steps(KeyRoutedEventArgs e) =>
			e.Key == VirtualKey.Left ? -1 : e.Key == VirtualKey.Right ? 1 : 0;

		private void OnStripWindowKeyDown(object sender, KeyRoutedEventArgs e)
		{
			if (Steps(e) is var s && s != 0) { Draft.NudgeWindow(s); e.Handled = true; }
		}

		private void OnStripStartKeyDown(object sender, KeyRoutedEventArgs e)
		{
			if (Steps(e) is var s && s != 0) { Draft.NudgeStart(s); e.Handled = true; }
		}

		private void OnStripEndKeyDown(object sender, KeyRoutedEventArgs e)
		{
			if (Steps(e) is var s && s != 0) { Draft.NudgeEnd(s); e.Handled = true; }
		}
	}
}
