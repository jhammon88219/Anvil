using System;
using System.ComponentModel;
using System.Globalization;
using Anvil.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Anvil.ViewModels
{
	/// <summary>
	/// What PastCast has LOADED, for the overlays that can cover more than a radar window: either the radar's loaded
	/// window, or a Reports only range of whole days (the user's design, 2026-12-07: "Reports only, and radar on demand").
	/// </summary>
	/// <remarks>
	/// WHY IT EXISTS. Every PastCast overlay used to read the radar's loaded window straight off
	/// <see cref="RadarViewModel"/>. Reports only has no radar window at all, and the radar engine is fenced, so the
	/// range lives HERE and the radar never knows about it.
	/// <para>THE RADAR WINS. While the radar has a loaded window, <see cref="StartUtc"/> and <see cref="EndUtc"/> are
	/// that window, whatever this holds. They are worked out on every read (never cached), so an overlay reacting to
	/// the radar's own HasLoadedReplayWindow change reads the right window whichever listener runs first.</para>
	/// <para>A RANGE IS WHOLE CONVECTIVE DAYS. SPC files its reports by convective day (12Z to 12Z), so a range of
	/// May 3 to May 9 runs from 12Z May 3 to 12Z May 10, and every overlay covers the same span the reports do.</para>
	/// <para>The overlays that follow it: storm reports, warnings, mesoscale discussions, damage surveys, tropical.
	/// Storm cells (one radar site) and the SPC outlook (one day) keep reading the radar, so they stay empty in
	/// Reports only; the pane greys their rows (<see cref="IsReportsOnly"/>).</para>
	/// </remarks>
	public sealed class PastCastSpan : ObservableObject
	{
		/// <summary>The longest Reports only range, in days (the user's call, 2026-12-07).</summary>
		public const int MaxDays = 7;

		private readonly RadarViewModel _radar;
		private DateOnly? _first;
		private DateOnly? _last;

		public PastCastSpan(RadarViewModel radar)
		{
			_radar = radar;
			// The radar is an app singleton; this lives as long as it does, so the subscription needs no removal.
			_radar.PropertyChanged += OnRadarChanged;
		}

		/// <summary>Raised when the Reports only range comes, changes or goes. The radar's own loads raise the radar's
		/// HasLoadedReplayWindow, which the overlays already watch.</summary>
		public event EventHandler? WindowChanged;

		/// <summary>Whether PastCast is showing a Reports only range (and no radar window).</summary>
		public bool IsReportsOnly => HasRange && !_radar.HasLoadedReplayWindow;

		/// <summary>Whether a Reports only range is held: alone, or KEPT under a radar window that "Load radar here" (a
		/// storm report's card) loaded over it. Storm reports keep showing the whole range either way.</summary>
		public bool HasRange => _first is not null && _radar.IsPastEventMode;

		/// <summary>The held range's first day (with or without radar), or null.</summary>
		public DateOnly? RangeFirstDay => HasRange ? _first : null;

		/// <summary>The held range's last day (with or without radar), or null.</summary>
		public DateOnly? RangeLastDay => HasRange ? _last : null;

		/// <summary>Whether radar is loaded over a kept range (the header's subline names the range).</summary>
		public bool IsRangeUnderRadar => HasRange && _radar.HasLoadedReplayWindow;

		/// <summary>"Reports May 3 - 9" while radar is loaded over a kept range, else empty (the header's subline).</summary>
		public string KeptRangeText => IsRangeUnderRadar && _first is { } f && _last is { } l ? $"Reports {Range(f, l)}" : string.Empty;

		/// <summary>The range's first day, or null.</summary>
		public DateOnly? FirstDay => IsReportsOnly ? _first : null;

		/// <summary>The range's last day, or null.</summary>
		public DateOnly? LastDay => IsReportsOnly ? _last : null;

		/// <summary>The start of what is loaded: the radar's window, or 12Z on the range's first day. Null when nothing is.</summary>
		public DateTimeOffset? StartUtc =>
			!_radar.IsPastEventMode ? null
			: _radar.HasLoadedReplayWindow ? _radar.LoadedReplayStartUtc
			: _first is { } f ? ConvectiveStart(f)
			: null;

		/// <summary>The end of what is loaded: the radar's window, or 12Z the day after the range's last day.</summary>
		public DateTimeOffset? EndUtc =>
			!_radar.IsPastEventMode ? null
			: _radar.HasLoadedReplayWindow ? _radar.LoadedReplayEndUtc
			: _last is { } l ? ConvectiveStart(l.AddDays(1))
			: null;

		/// <summary>Whether anything is loaded for the overlays to show.</summary>
		public bool HasWindow => StartUtc is not null && EndUtc is not null;

		/// <summary>The header readout in Reports only: "May 3 - 9", "May 30 - Jun 2", or one day "May 3".</summary>
		public string RangeText => FirstDay is { } f && LastDay is { } l ? Range(f, l) : string.Empty;

		/// <summary>The header subline in Reports only: "Fri May 3 to Thu May 9, 2024".</summary>
		public string RangeLongText => FirstDay is { } f && LastDay is { } l
			? f == l
				? f.ToString("dddd MMM d, yyyy", CultureInfo.CurrentCulture)
				: $"{f.ToString("ddd MMM d", CultureInfo.CurrentCulture)} to {l.ToString("ddd MMM d, yyyy", CultureInfo.CurrentCulture)}"
			: string.Empty;

		/// <summary>The range as a title, dates as in Settings (Units): "May 27 to 31, 2013", "May 30 to Jun 2, 2013", or one day.</summary>
		public string RangeTitle
		{
			get
			{
				if (FirstDay is not { } f || LastDay is not { } l) return string.Empty;
				var last = UnitFormat.Day(l.ToDateTime(default));
				if (f == l) return last;
				var isWritten = UnitFormat.Current.Date == UnitChoices.Date.Default;
				return isWritten && f.Year == l.Year && f.Month == l.Month
					? $"{UnitFormat.Day(f.ToDateTime(default), year: false)} to {l.Day}, {l.Year}"
					: $"{UnitFormat.Day(f.ToDateTime(default), year: f.Year != l.Year)} to {last}";
			}
		}

		// ===== The greyed rows in Reports only (the user's call, 2026-12-07: "Greyed out, with a hint") =====
		// Empty = a normal row. The pane's DragMoveLayerExpander.Hint greys a row while its text is non-empty.

		/// <summary>The Radar row's hint in Reports only.</summary>
		public string RadarHint => IsReportsOnly ? "Radar needs a timeframe of 12 hours or less. Open a report and choose Load radar here." : string.Empty;

		/// <summary>The Storm cells row's hint in Reports only.</summary>
		public string StormCellsHint => IsReportsOnly ? "Storm cells come from one radar site. Load radar to see them." : string.Empty;

		/// <summary>The SPC outlook row's hint in Reports only.</summary>
		public string OutlookHint => IsReportsOnly ? "An outlook covers one day. Choose Radar + reports in Timeframe to see it." : string.Empty;

		/// <summary>The header's mode chip: "Reports only" or "Radar + reports".</summary>
		public string ModeText => IsReportsOnly ? "Reports only" : "Radar + reports";

		/// <summary>Load a Reports only range: the radar's window (if any) must already be cleared. The range is put in
		/// order and cut to <see cref="MaxDays"/> from its first day.</summary>
		public void LoadReportsOnly(DateOnly first, DateOnly last)
		{
			if (last < first) (first, last) = (last, first);
			if (last.DayNumber - first.DayNumber >= MaxDays) last = first.AddDays(MaxDays - 1);
			if (_first == first && _last == last) return;
			_first = first;
			_last = last;
			Raise();
		}

		/// <summary>Forget the Reports only range (Clear, or leaving PastCast).</summary>
		public void Clear()
		{
			_keepNext = false;
			_keptWindow = null;
			if (_first is null) return;
			_first = null;
			_last = null;
			Raise();
		}

		// ===== Keeping the range under a radar load ("Load radar here", the user's call, 2026-12-07) =====
		// A radar load normally REPLACES the range. A load started from a report's card keeps it: the flag is set just
		// before that load, and the window it lands on is remembered. Later loads of that same window (another site
		// clicked on the map) keep it too; a load of any other window (Change timeframe, a saved event) drops it.

		private bool _keepNext;
		private (DateTimeOffset? Start, DateTimeOffset? End)? _keptWindow;

		/// <summary>The next radar load keeps the range (call just before "Load radar here" starts its load).</summary>
		public void KeepRangeThroughNextRadarLoad()
		{
			if (_first is not null) _keepNext = true;
		}

		/// <summary>The load <see cref="KeepRangeThroughNextRadarLoad"/> was for did not happen (cancelled or failed).</summary>
		public void CancelKeepRange() => _keepNext = false;

		/// <summary>The SPC convective day (12Z to 12Z) a range day names starts at 12Z on that date.</summary>
		public static DateTimeOffset ConvectiveStart(DateOnly day) =>
			new(day.ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero);

		// "May 3 - 9" in one month, "May 30 - Jun 2" across two, "May 3" for one day.
		internal static string Range(DateOnly first, DateOnly last)
		{
			var culture = CultureInfo.CurrentCulture;
			if (first == last) return first.ToString("MMM d", culture);
			return first.Month == last.Month && first.Year == last.Year
				? $"{first.ToString("MMM d", culture)} – {last.Day}"
				: $"{first.ToString("MMM d", culture)} – {last.ToString("MMM d", culture)}";
		}

		// A radar load replaces the range (the radar wins) unless it is one the range is kept through; leaving PastCast
		// forgets it. A kept range's radar going away (a failed reload) brings Reports only back.
		private void OnRadarChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (_first is null) return;
			if (e.PropertyName is nameof(RadarViewModel.IsPastEventMode) && !_radar.IsPastEventMode)
			{
				Clear();
				return;
			}
			if (e.PropertyName is not nameof(RadarViewModel.HasLoadedReplayWindow)) return;
			if (!_radar.HasLoadedReplayWindow)
			{
				// The site switch inside a kept load clears the old window first; only a settled change is shown.
				if (!_keepNext && _keptWindow is not null) Raise();
				return;
			}
			var window = (_radar.LoadedReplayStartUtc, _radar.LoadedReplayEndUtc);
			if (_keepNext)
			{
				_keepNext = false;
				_keptWindow = window;
				Raise();
			}
			else if (_keptWindow == window)
			{
				Raise();
			}
			else
			{
				Clear();
			}
		}

		private void Raise()
		{
			OnPropertyChanged(nameof(IsReportsOnly));
			OnPropertyChanged(nameof(HasRange));
			OnPropertyChanged(nameof(RangeFirstDay));
			OnPropertyChanged(nameof(RangeLastDay));
			OnPropertyChanged(nameof(IsRangeUnderRadar));
			OnPropertyChanged(nameof(KeptRangeText));
			OnPropertyChanged(nameof(FirstDay));
			OnPropertyChanged(nameof(LastDay));
			OnPropertyChanged(nameof(StartUtc));
			OnPropertyChanged(nameof(EndUtc));
			OnPropertyChanged(nameof(HasWindow));
			OnPropertyChanged(nameof(RangeText));
			OnPropertyChanged(nameof(RangeLongText));
			OnPropertyChanged(nameof(RadarHint));
			OnPropertyChanged(nameof(StormCellsHint));
			OnPropertyChanged(nameof(OutlookHint));
			OnPropertyChanged(nameof(ModeText));
			WindowChanged?.Invoke(this, EventArgs.Empty);
		}
	}
}
