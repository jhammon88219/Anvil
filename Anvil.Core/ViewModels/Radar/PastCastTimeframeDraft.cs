using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Anvil.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Anvil.ViewModels
{
	/// <summary>
	/// The PastCast Timeframe WINDOW's working copy (TimeframeDialog, the user's design B, 2026-12-07): a day, a start
	/// time and a length, edited freely and written to <see cref="RadarViewModel"/> only when the window's Load is pressed.
	/// </summary>
	/// <remarks>
	/// WHY A DRAFT. The old pane pickers each saved on their own, and the date picker's year page only moved the page
	/// shown, not the date it would save, so a year could quietly snap back. Here every part is held apart and nothing
	/// reaches the radar until Load.
	/// <para>THE DAY IS KEPT AS ASKED. Month and year are separate choices; the day the user picked is remembered even
	/// when the shown month is too short for it (31 in June shows June 30 and <see cref="DayNote"/> says so; back to
	/// July, it is the 31st again). Changing the month or year never moves the day or the times.</para>
	/// <para>A -1 written to any index (what a ComboBox writes while its list is swapped) is IGNORED, never taken as a
	/// choice. That is the exact way a picker part gets reset behind the user's back.</para>
	/// <para>Plain Core class: no XAML, so the rules above are unit tested (PastCastTimeframeDraftTests).</para>
	/// </remarks>
	public sealed class PastCastTimeframeDraft : ObservableObject
	{
		/// <summary>The start time's step, in minutes (the drag and the Start list both snap to it). Half hours: the
		/// user's call, 2026-12-07 (5-minute steps made a 288-row list for no gain).</summary>
		public const int StepMinutes = 30;

		/// <summary>Minutes in a day: the day strip's whole width.</summary>
		public const int DayMinutes = 24 * 60;

		private static readonly string[] DerivedNames =
		{
			nameof(YearIndex), nameof(MonthIndex), nameof(Date), nameof(DayNote), nameof(Days), nameof(StartIndex),
			nameof(DurationIndex), nameof(Summary), nameof(StripLead), nameof(StripBar), nameof(StripTail), nameof(RunsPastMidnight),
		};

		private readonly DateOnly _min;
		private readonly DateOnly _max;
		private readonly IReadOnlyList<int> _durations;
		private readonly IReadOnlyList<string> _durationLabels;
		private readonly UnitSet _units;
		private int _year;
		private int _month;
		private int _wantedDay;
		private int _startMinutes;
		private int _durationIndex;

		public PastCastTimeframeDraft(DateOnly min, DateOnly max, DateOnly date, int startMinutes, int durationIndex,
			IReadOnlyList<int> durationMinutes, IReadOnlyList<string> durationLabels, UnitSet? units = null)
		{
			_min = min;
			_max = max < min ? min : max;
			_durations = durationMinutes;
			_durationLabels = durationLabels;
			_units = units ?? UnitFormat.Current;
			var d = date < _min ? _min : date > _max ? _max : date;
			_year = d.Year;
			_month = d.Month;
			_wantedDay = d.Day;
			_startMinutes = Math.Clamp(startMinutes, 0, DayMinutes - 1);
			_durationIndex = Math.Clamp(durationIndex, 0, durationMinutes.Count - 1);

			YearOptions = Enumerable.Range(_min.Year, _max.Year - _min.Year + 1)
				.Select(y => y.ToString(CultureInfo.InvariantCulture)).ToList();
			MonthOptions = Enumerable.Range(1, 12).Select(m => CultureInfo.CurrentCulture.DateTimeFormat.GetMonthName(m)).ToList();
			StartOptions = Enumerable.Range(0, DayMinutes / StepMinutes).Select(i => Clock(i * StepMinutes)).ToList();
			HourLabels = Enumerable.Range(0, 6).Select(i => Clock(i * 4 * 60)).ToList();
			EndChoices = _durations.Select(_ => new PastCastTimeframeEndChoice()).ToList();
			RelabelEnds();
		}

		/// <summary>A draft holding what the radar's pickers hold now (the window opens on the current timeframe).</summary>
		public static PastCastTimeframeDraft From(RadarViewModel radar, UnitSet? units = null)
		{
			var min = radar.PastEventMinDate;
			var max = radar.PastEventMaxDate;
			var date = radar.PastEventDate ?? max;
			return new PastCastTimeframeDraft(
				new DateOnly(min.Year, min.Month, min.Day), new DateOnly(max.Year, max.Month, max.Day),
				new DateOnly(date.Year, date.Month, date.Day), (int)radar.PastEventTime.TotalMinutes,
				radar.PastEventDurationIndex, RadarViewModel.PastEventMinutesByIndex, radar.PastEventDurationShortLabels, units);
		}

		// ===== Lists the window binds (fixed for the window's life, so a ComboBox never loses its pick) =====

		/// <summary>Every year from the archive's first to this one.</summary>
		public IReadOnlyList<string> YearOptions { get; }

		/// <summary>January..December, in the user's language.</summary>
		public IReadOnlyList<string> MonthOptions { get; }

		/// <summary>Every start time of the day, one per <see cref="StepMinutes"/>.</summary>
		public IReadOnlyList<PastCastClockTime> StartOptions { get; }

		/// <summary>The day strip's marks: midnight and every 4 hours after it (six, evenly spaced).</summary>
		public IReadOnlyList<PastCastClockTime> HourLabels { get; }

		/// <summary>One End choice per window length. The LIST never changes; each choice's label follows the start time,
		/// so the End box keeps its pick when the start moves.</summary>
		public IReadOnlyList<PastCastTimeframeEndChoice> EndChoices { get; }

		// ===== The day =====

		/// <summary>Index into <see cref="YearOptions"/>. A -1 (or anything out of range) is ignored.</summary>
		public int YearIndex
		{
			get => _year - _min.Year;
			set
			{
				if (value < 0 || value >= YearOptions.Count || value == _year - _min.Year) return;
				_year = _min.Year + value;
				Changed();
			}
		}

		/// <summary>Index into <see cref="MonthOptions"/> (0 = January). A -1 (or anything out of range) is ignored.</summary>
		public int MonthIndex
		{
			get => _month - 1;
			set
			{
				if (value < 0 || value > 11 || value == _month - 1) return;
				_month = value + 1;
				Changed();
			}
		}

		/// <summary>The day Load will use: the wanted day, shortened to the month's length, kept inside the archive.</summary>
		public DateOnly Date
		{
			get
			{
				var day = Math.Min(_wantedDay, DateTime.DaysInMonth(_year, _month));
				var d = new DateOnly(_year, _month, day);
				return d < _min ? _min : d > _max ? _max : d;
			}
		}

		/// <summary>Why <see cref="Date"/> is not quite what was asked for, or empty when it is.</summary>
		public string DayNote
		{
			get
			{
				var monthStart = new DateOnly(_year, _month, 1);
				var monthEnd = new DateOnly(_year, _month, DateTime.DaysInMonth(_year, _month));
				if (monthEnd < _min) return $"The archive starts {UnitFormat.Day(_min.ToDateTime(TimeOnly.MinValue), _units)}, so that day is used.";
				if (monthStart > _max) return "That month hasn't happened yet, so today is used.";
				var dim = DateTime.DaysInMonth(_year, _month);
				if (_wantedDay > dim) return $"{MonthOptions[_month - 1]} has {dim} days, so day {_wantedDay} shows as day {dim}.";
				var asked = new DateOnly(_year, _month, _wantedDay);
				if (asked < _min) return $"The archive starts {UnitFormat.Day(_min.ToDateTime(TimeOnly.MinValue), _units)}, so that day is used.";
				if (asked > _max) return "That day hasn't happened yet, so today is used.";
				return string.Empty;
			}
		}

		/// <summary>The shown month as calendar cells: blank cells first (to the first weekday), then one per day.</summary>
		public IReadOnlyList<PastCastTimeframeDay> Days
		{
			get
			{
				var first = new DateOnly(_year, _month, 1);
				var cells = new List<PastCastTimeframeDay>(42);
				for (var i = 0; i < (int)first.DayOfWeek; i++) cells.Add(PastCastTimeframeDay.Blank);
				var selected = Date;
				var dim = DateTime.DaysInMonth(_year, _month);
				for (var day = 1; day <= dim; day++)
				{
					var d = new DateOnly(_year, _month, day);
					cells.Add(new PastCastTimeframeDay(day, d == selected, d >= _min && d <= _max));
				}
				return cells;
			}
		}

		/// <summary>A day clicked in the calendar (of the shown month).</summary>
		public void PickDay(int day)
		{
			if (day < 1 || day > DateTime.DaysInMonth(_year, _month) || day == _wantedDay) return;
			_wantedDay = day;
			Changed();
		}

		// ===== The times =====

		/// <summary>The start, in minutes after local midnight. Kept exact (a saved event may start off the half-hour grid).</summary>
		public int StartMinutes
		{
			get => _startMinutes;
			set
			{
				var v = Math.Clamp(value, 0, DayMinutes - 1);
				if (v == _startMinutes) return;
				_startMinutes = v;
				RelabelEnds();
				Changed();
			}
		}

		/// <summary>Index into <see cref="StartOptions"/> (the start rounded down to the step). A -1 is ignored.</summary>
		public int StartIndex
		{
			get => _startMinutes / StepMinutes;
			set
			{
				if (value < 0 || value >= StartOptions.Count || value == _startMinutes / StepMinutes) return;
				StartMinutes = value * StepMinutes;
			}
		}

		/// <summary>Index into <see cref="EndChoices"/> = the window length's index. A -1 is ignored.</summary>
		public int DurationIndex
		{
			get => _durationIndex;
			set
			{
				if (value < 0 || value >= _durations.Count || value == _durationIndex) return;
				_durationIndex = value;
				Changed();
			}
		}

		/// <summary>The window's length in minutes.</summary>
		public int DurationMinutes => _durations[_durationIndex];

		/// <summary>The day strip's three parts, in minutes (they become star widths): before the window, the window
		/// (cut at midnight), after it.</summary>
		public int StripLead => _startMinutes;
		public int StripBar => Math.Min(DurationMinutes, DayMinutes - _startMinutes);
		public int StripTail => Math.Max(0, DayMinutes - _startMinutes - DurationMinutes);

		/// <summary>Whether the window carries on into the next day (the strip shows only this day).</summary>
		public bool RunsPastMidnight => _startMinutes + DurationMinutes > DayMinutes;

		/// <summary>A drag or click on the strip: <paramref name="fraction"/> is where the window's START should go, as a
		/// share of the strip's width. Snaps to <see cref="StepMinutes"/> and stays inside the day.</summary>
		public void MoveStartTo(double fraction)
		{
			if (double.IsNaN(fraction)) return;
			var minutes = (int)Math.Round(fraction * DayMinutes / StepMinutes) * StepMinutes;
			StartMinutes = Math.Clamp(minutes, 0, DayMinutes - StepMinutes);
		}

		/// <summary>"Mon May 6, 2024 · 10:30 PM – 12:30 AM next day".</summary>
		public string Summary
		{
			get
			{
				var end = _startMinutes + DurationMinutes;
				return $"{UnitFormat.Day(Date.ToDateTime(TimeOnly.MinValue), _units, weekday: true)} · {ClockText(_startMinutes)} – {ClockText(end % DayMinutes)}"
					+ (end >= DayMinutes ? " next day" : string.Empty);
			}
		}

		// ===== To and from the radar =====

		/// <summary>Whether the radar's pickers already hold exactly this timeframe.</summary>
		public bool Matches(RadarViewModel radar) =>
			radar.PastEventDate is { } d && new DateOnly(d.Year, d.Month, d.Day) == Date
			&& (int)radar.PastEventTime.TotalMinutes == _startMinutes
			&& radar.PastEventDurationIndex == _durationIndex;

		/// <summary>Writes the draft to the radar's pickers (through their own setters, so the dirty flag, saved events and
		/// overlays all follow). Loading is the caller's next step.</summary>
		/// <remarks>The date goes over as LOCAL MIDNIGHT BUILT FROM PARTS, RadarViewModel.LocalMidnight's rule: the date
		/// facade reads the value's own year, month and day, and a DateTime-based constructor can throw.</remarks>
		public void ApplyTo(RadarViewModel radar)
		{
			var d = Date;
			radar.PastEventDate = new DateTimeOffset(d.Year, d.Month, d.Day, 0, 0, 0,
				TimeZoneInfo.Local.GetUtcOffset(new DateTime(d.Year, d.Month, d.Day)));
			radar.PastEventTime = TimeSpan.FromMinutes(_startMinutes);
			radar.PastEventDurationIndex = _durationIndex;
		}

		// ===== Helpers =====

		private void Changed()
		{
			foreach (var name in DerivedNames) OnPropertyChanged(name);
		}

		private void RelabelEnds()
		{
			for (var i = 0; i < EndChoices.Count; i++)
			{
				var end = _startMinutes + _durations[i];
				EndChoices[i].Set(Clock(end % DayMinutes), $"{(end >= DayMinutes ? " next day" : string.Empty)} · {_durationLabels[i]}");
			}
		}

		// A time of day as the user's clock shows it ("10:30 PM" or "22:30"). The window is in LOCAL time whatever the
		// zone setting, so this never adds a "Z".
		private string ClockText(int minutes) => Clock(minutes).ToString();

		// The same, in two parts, so the window can tint AM / PM (empty on a 24-hour clock).
		private PastCastClockTime Clock(int minutes)
		{
			var t = DateTime.Today.AddMinutes(minutes);
			return _units.Is24Hour
				? new PastCastClockTime(t.ToString("HH:mm", CultureInfo.CurrentCulture), string.Empty, false)
				: new PastCastClockTime(t.ToString("h:mm", CultureInfo.CurrentCulture), t.ToString("tt", CultureInfo.CurrentCulture), t.Hour >= 12);
		}
	}

	/// <summary>A time of day in two parts: "10:30" and "PM". The Timeframe window colours AM and PM DIFFERENTLY (the
	/// user's call, 2026-12-07) so the noon and midnight turns stand out; it binds <see cref="AmText"/> and
	/// <see cref="PmText"/> to two differently coloured runs, one of which is always empty. On a 24-hour clock
	/// <see cref="Meridiem"/> is empty and so are both.</summary>
	public sealed record PastCastClockTime(string Time, string Meridiem, bool IsPm)
	{
		/// <summary>" PM" with its space, or empty: what follows <see cref="Time"/> on screen.</summary>
		public string MeridiemText => Meridiem.Length == 0 ? string.Empty : " " + Meridiem;

		/// <summary>" AM" for a morning time, else empty.</summary>
		public string AmText => IsPm ? string.Empty : MeridiemText;

		/// <summary>" PM" for an afternoon or evening time, else empty.</summary>
		public string PmText => IsPm ? MeridiemText : string.Empty;

		public override string ToString() => Time + MeridiemText;
	}

	/// <summary>One End choice in the Timeframe window: its time moves with the start time; the choice itself (a window
	/// length) does not.</summary>
	public sealed class PastCastTimeframeEndChoice : ObservableObject
	{
		private PastCastClockTime _clock = new(string.Empty, string.Empty, false);
		private string _rest = string.Empty;

		/// <summary>The end time.</summary>
		public PastCastClockTime Clock => _clock;

		/// <summary>What follows the end time: " next day · 2h".</summary>
		public string Rest => _rest;

		/// <summary>The whole label, "12:30 AM next day · 2h".</summary>
		public string Label => _clock + _rest;

		internal void Set(PastCastClockTime clock, string rest)
		{
			_clock = clock;
			_rest = rest;
			OnPropertyChanged(nameof(Clock));
			OnPropertyChanged(nameof(Rest));
			OnPropertyChanged(nameof(Label));
		}
	}

	/// <summary>One calendar cell of the Timeframe window: a day of the shown month, or a blank lead cell (Day 0).</summary>
	public sealed record PastCastTimeframeDay(int Day, bool IsSelected, bool IsEnabled)
	{
		public static PastCastTimeframeDay Blank { get; } = new(0, false, false);
		public bool IsBlank => Day == 0;
	}
}
