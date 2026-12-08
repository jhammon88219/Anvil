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
	/// <summary>What the Timeframe window's Load did: nothing, a radar timeframe for the caller to load, or a Reports only range.</summary>
	public enum PastCastTimeframeLoad { None, Radar, ReportsOnly }

	/// <summary>The PastCast Timeframe window (see the XAML header): edits a <see cref="PastCastTimeframeDraft"/> and, on
	/// Load, writes it to the radar's pickers. The load itself is the caller's next step, so this window closes first and
	/// the loading screen has the map to itself.</summary>
	public sealed partial class PastCastTimeframeDialog : ContentDialog
	{
		// The time labels' width: the XAML's PastCastTimeframeDialogChipWidth (kept equal by hand).
		private const double ChipWidth = 96;

		// The track's border: the chip row is that much wider than the parts canvas on each side.
		private const double TrackBorder = 1;

		private enum DragPart { None, Window, Start, End }

		private DragPart _drag;

		// Where in the window the pointer grabbed it, in minutes from the window's start (so a drag doesn't jump).
		private double _grab;

		public PastCastTimeframeDialog(PastCastTimeframeDraft draft)
		{
			Draft = draft; // before InitializeComponent, or x:Bind silently breaks
			InitializeComponent();
			// Note: handledEventsToo, so a press the parts' content marks handled still reaches the track. The parts are
			// ContentControls, not Buttons: a Button captures the pointer on press and the track's capture then fails.
			PastCastTimeframeDialogStripTrack.AddHandler(PointerPressedEvent, new PointerEventHandler(OnStripPointerPressed), true);
			// The draft lives exactly as long as this window, so the subscription needs no removal.
			Draft.PropertyChanged += OnDraftChanged;
			Draft.DayClicked += LogDayClick;
		}

		// Logged (2026-12-08): each calendar click and the range it left, so a range that looks wrong can be traced.
		private void LogDayClick(DateOnly day) =>
			Serilog.Log.Information("Timeframe calendar: clicked day {Day} of {Month}/{Year}; reports only {ReportsOnly}, range {First} to {Last}; {Hint}",
				day.Day, day.Month, day.Year, Draft.IsReportsOnly, Draft.RangeFirst, Draft.RangeLast, Draft.RangeHint);

		public PastCastTimeframeDraft Draft { get; }

		/// <summary>Su Mo Tu ... in the user's language, for the calendar's head.</summary>
		public IReadOnlyList<string> Weekdays { get; } = CultureInfo.CurrentCulture.DateTimeFormat.ShortestDayNames;

		/// <summary>Opens the window on what PastCast holds now (a Reports only range, or the radar's timeframe).
		/// <paramref name="showReportsOnly"/> presets the Show switch (the pane's mode chip opens it on the other mode).
		/// <para><see cref="PastCastTimeframeLoad.Radar"/>: Load was pressed on a radar timeframe that needs loading; it was
		/// written to the radar's pickers and the caller runs the load. <see cref="PastCastTimeframeLoad.ReportsOnly"/>: a
		/// Reports only range was loaded here (no radar involved). <see cref="PastCastTimeframeLoad.None"/>: Cancel, or Load
		/// on exactly what is already on the map (an archive day never changes, so there is nothing to fetch).</para></summary>
		/// <param name="radarWindow">"Load radar here" on a storm report's card: open on this radar window instead (Show on
		/// Radar + reports, the window's local day and start).</param>
		public static async Task<PastCastTimeframeLoad> ShowAsync(UIElement anchor, MapViewModel map, bool? showReportsOnly = null,
			(DateTimeOffset StartUtc, int DurationIndex)? radarWindow = null)
		{
			var radar = map.Radar;
			var draft = PastCastTimeframeDraft.From(radar);
			// A held range (alone, or kept under radar) is preset so the switch to Reports only shows it.
			if (map.PastCast.RangeFirstDay is { } first && map.PastCast.RangeLastDay is { } last)
			{
				var (day, start, length) = (draft.Date, draft.StartMinutes, draft.DurationIndex);
				draft.PresetRange(first, last);
				// Radar loaded over the range: the window still opens on the radar's own day.
				if (!map.PastCast.IsReportsOnly) draft.PresetRadarWindow(day, start, length);
				else draft.PresetShow(true);
			}
			if (showReportsOnly is { } preset) draft.PresetShow(preset);
			if (radarWindow is { } window)
			{
				var local = window.StartUtc.ToLocalTime();
				draft.PresetRadarWindow(new DateOnly(local.Year, local.Month, local.Day), local.Hour * 60 + local.Minute, window.DurationIndex);
			}

			var dialog = new PastCastTimeframeDialog(draft) { XamlRoot = anchor.XamlRoot };
			if (await dialog.ShowAsync() != ContentDialogResult.Primary) return PastCastTimeframeLoad.None;

			if (draft.IsReportsOnly)
			{
				if (map.PastCast.FirstDay == draft.RangeFirst && map.PastCast.LastDay == draft.RangeLast) return PastCastTimeframeLoad.None;
				map.LoadReportsOnly(draft.RangeFirst, draft.RangeLast);
				return PastCastTimeframeLoad.ReportsOnly;
			}

			var alreadyOnMap = draft.Matches(radar) && radar.HasLoadedReplayWindow
				&& !radar.IsReplaySelectionDirty && !radar.HasReplayError;
			if (alreadyOnMap) return PastCastTimeframeLoad.None;
			draft.ApplyTo(radar);
			return PastCastTimeframeLoad.Radar;
		}

		// ===== x:Bind functions =====

		public Visibility ShownWhen(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

		public Visibility HasText(string? text) => string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;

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
		// handle goes, so this is code. The length rides centred above the window. The time labels point outward (start to the left of its handle, end to the right) and
		// are pushed back inside at the strip's ends.

		private void OnDraftChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(PastCastTimeframeDraft.StartFraction) or nameof(PastCastTimeframeDraft.EndFraction)
				or nameof(PastCastTimeframeDraft.IsRadar)) PlaceStrip();
		}

		private void OnStripTrackSizeChanged(object sender, SizeChangedEventArgs e) => PlaceStrip();

		// The length label is centred on its own width, which changes with its text ("2 h" to "1 h 30 min").
		private void OnStripLengthLabelSizeChanged(object sender, SizeChangedEventArgs e) => PlaceStrip();

		private void PlaceStrip()
		{
			var w = PastCastTimeframeDialogStripParts.ActualWidth;
			if (w <= 0) return;
			var x0 = w * Draft.StartFraction;
			var x1 = w * Draft.EndFraction;

			Canvas.SetLeft(PastCastTimeframeDialogStripWindow, x0);
			PastCastTimeframeDialogStripWindow.Width = Math.Max(1, x1 - x0);
			PastCastTimeframeDialogStripHatch.Width = Math.Max(0, x1 - w * Draft.LongFraction);
			Canvas.SetLeft(PastCastTimeframeDialogStripStartHandle, x0 - PastCastTimeframeDialogStripStartHandle.Width / 2);
			Canvas.SetLeft(PastCastTimeframeDialogStripEndHandle, x1 - PastCastTimeframeDialogStripEndHandle.Width / 2);

			// The chip row spans the track's OUTER width: shift by its border.
			var row = w + 2 * TrackBorder;
			var c0 = x0 + TrackBorder;
			var c1 = x1 + TrackBorder;
			var startLeft = Math.Clamp(c0 - ChipWidth, 0, Math.Max(0, row - 2 * ChipWidth));
			var endLeft = Math.Clamp(c1, startLeft + ChipWidth, Math.Max(startLeft + ChipWidth, row - ChipWidth));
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
			_drag = PartUnder(e.OriginalSource as DependencyObject);
			switch (_drag)
			{
				case DragPart.Window:
					_grab = at - Draft.StartMinutes;
					break;
				case DragPart.None:
					_drag = DragPart.Window;
					_grab = Draft.DurationMinutes / 2.0;
					Draft.MoveWindowTo(at - _grab);
					break;
			}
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
			var at = MinutesAt(e);
			switch (_drag)
			{
				case DragPart.Window: Draft.MoveWindowTo(at - _grab); break;
				case DragPart.Start: Draft.DragStartTo(at); break;
				case DragPart.End: Draft.DragEndTo(at); break;
			}
			e.Handled = true;
		}

		private void OnStripPointerReleased(object sender, PointerRoutedEventArgs e)
		{
			_drag = DragPart.None;
			PastCastTimeframeDialogStripTrack.ReleasePointerCapture(e.Pointer);
		}

		private void OnStripPointerCaptureLost(object sender, PointerRoutedEventArgs e) => _drag = DragPart.None;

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
