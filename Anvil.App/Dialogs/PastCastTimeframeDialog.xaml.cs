using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Anvil.Controls.Primitives;
using Anvil.ViewModels;

namespace Anvil.Dialogs
{
	/// <summary>The PastCast Timeframe window (see the XAML header): edits a <see cref="PastCastTimeframeDraft"/> and, on
	/// Load, writes it to the radar's pickers. The load itself is the caller's next step, so this window closes first and
	/// the loading screen has the map to itself.</summary>
	public sealed partial class PastCastTimeframeDialog : ContentDialog
	{
		// Where in the window bar the pointer grabbed it, as a share of the strip's width (so a drag doesn't jump).
		private double _grab;
		private bool _dragging;

		public PastCastTimeframeDialog(PastCastTimeframeDraft draft)
		{
			Draft = draft; // before InitializeComponent, or x:Bind silently breaks
			InitializeComponent();
		}

		public PastCastTimeframeDraft Draft { get; }

		/// <summary>Su Mo Tu ... in the user's language, for the calendar's head.</summary>
		public IReadOnlyList<string> Weekdays { get; } = CultureInfo.CurrentCulture.DateTimeFormat.ShortestDayNames;

		/// <summary>Opens the window on the radar's current timeframe. True when Load was pressed AND the timeframe needs
		/// loading (it was written to the radar's pickers); the caller then runs the load. False for Cancel, or for Load
		/// on the very timeframe that is already fully on the map (an archive day never changes, so there is nothing
		/// to fetch).</summary>
		public static async Task<bool> ShowAsync(UIElement anchor, RadarViewModel radar)
		{
			var draft = PastCastTimeframeDraft.From(radar);
			var dialog = new PastCastTimeframeDialog(draft) { XamlRoot = anchor.XamlRoot };
			if (await dialog.ShowAsync() != ContentDialogResult.Primary) return false;
			var alreadyOnMap = draft.Matches(radar) && radar.HasLoadedReplayWindow
				&& !radar.IsReplaySelectionDirty && !radar.HasReplayError;
			if (alreadyOnMap) return false;
			draft.ApplyTo(radar);
			return true;
		}

		// ===== x:Bind functions =====

		// The shown month's days as calendar cells (the cell looks are the three templates in the XAML).
		public List<CalendarCell> DayCells(IReadOnlyList<PastCastTimeframeDay> days) =>
			days.Select(d => d.IsBlank
				? CalendarCell.Inert(string.Empty)
				: new CalendarCell(d.Day.ToString(CultureInfo.CurrentCulture), d.IsSelected, d.IsEnabled, () => Draft.PickDay(d.Day)))
			.ToList();

		// The strip's three parts are star columns sized in minutes.
		public GridLength Star(int minutes) => new(Math.Max(0, minutes), GridUnitType.Star);

		// The bar's label ("2 h"). The index is the binding's trigger; the minutes come from the draft.
		public string LengthText(int durationIndex)
		{
			var m = Draft.DurationMinutes;
			return m < 60 ? $"{m} min" : $"{m / 60} h";
		}

		public Visibility ShownWhen(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

		public Visibility HasText(string? text) => string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;

		// ===== The strip: behaviour only (its look is the XAML) =====
		// A press on the window bar grabs it where it was pressed; a press anywhere else centres the window there. Either
		// way the pointer is captured, so the drag keeps going outside the strip.

		private void OnStripPointerPressed(object sender, PointerRoutedEventArgs e)
		{
			if (sender is not FrameworkElement strip || strip.ActualWidth <= 0) return;
			var at = e.GetCurrentPoint(strip).Position.X / strip.ActualWidth;
			var start = (double)Draft.StartMinutes / PastCastTimeframeDraft.DayMinutes;
			var bar = (double)Draft.StripBar / PastCastTimeframeDraft.DayMinutes;
			_grab = at >= start && at <= start + bar ? at - start : bar / 2;
			_dragging = strip.CapturePointer(e.Pointer);
			Draft.MoveStartTo(at - _grab);
			e.Handled = true;
		}

		private void OnStripPointerMoved(object sender, PointerRoutedEventArgs e)
		{
			if (!_dragging || sender is not FrameworkElement strip || strip.ActualWidth <= 0) return;
			Draft.MoveStartTo(e.GetCurrentPoint(strip).Position.X / strip.ActualWidth - _grab);
			e.Handled = true;
		}

		private void OnStripPointerReleased(object sender, PointerRoutedEventArgs e)
		{
			_dragging = false;
			(sender as UIElement)?.ReleasePointerCapture(e.Pointer);
		}

		private void OnStripPointerCaptureLost(object sender, PointerRoutedEventArgs e) => _dragging = false;
	}
}
