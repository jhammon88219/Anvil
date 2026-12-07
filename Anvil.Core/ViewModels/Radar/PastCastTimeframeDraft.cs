using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Anvil.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Anvil.ViewModels
{
	/// <summary>
	/// The PastCast Timeframe WINDOW's working copy (TimeframeDialog, the user's design B, 2026-12-07; strip and pickers
	/// in sync, canvas "Strip + pickers in sync", same day): a day, a start time and a length, edited freely and written to
	/// <see cref="RadarViewModel"/> only when the window's Load is pressed.
	/// </summary>
	/// <remarks>
	/// WHY A DRAFT. The old pane pickers each saved on their own, and the date picker's year page only moved the page
	/// shown, not the date it would save, so a year could quietly snap back. Here every part is held apart and nothing
	/// reaches the radar until Load.
	/// <para>THE DAY IS KEPT AS ASKED. Month and year are separate choices; the day the user picked is remembered even
	/// when the shown month is too short for it (31 in June shows June 30 and <see cref="DayNote"/> says so; back to
	/// July, it is the 31st again). Changing the month or year never moves the day or the times.</para>
	/// <para>THE STRIP AND THE PICKERS ARE ONE VALUE. The strip spans the picked day plus the next morning
	/// (<see cref="SpanMinutes"/>, 36 h), so a window past midnight shows whole. Its middle moves the window
	/// (<see cref="MoveWindowTo"/>), its two handles move one end each (<see cref="DragStartTo"/>,
	/// <see cref="DragEndTo"/>); the Start and End pickers write the same start and length, so each follows the other.
	/// Moving the START from its picker keeps the LENGTH; dragging the start HANDLE keeps the END.</para>
	/// <para>A -1 written to any index (what a ComboBox writes while its list is swapped) is IGNORED, never taken as a
	/// choice. That is the exact way a picker part gets reset behind the user's back.</para>
	/// <para>Plain Core class: no XAML, so the rules above are unit tested (PastCastTimeframeDraftTests).</para>
	/// </remarks>
	public sealed class PastCastTimeframeDraft : ObservableObject
	{
		/// <summary>The time step, in minutes: starts, ends and lengths all snap to it (the user's call, 2026-12-07).</summary>
		public const int StepMinutes = 30;

		/// <summary>Minutes in a day.</summary>
		public const int DayMinutes = 24 * 60;

		/// <summary>The strip's whole width: the picked day and the next day up to noon.</summary>
		public const int SpanMinutes = 36 * 60;

		/// <summary>Past this length the window warns that the loop takes longer to load (the user's call, 2026-12-07).</summary>
		public const int LongMinutes = 3 * 60;

		// STAND-IN NUMBERS (the user's call, 2026-12-07: "untrue or approximate is fine, we test later"). Frames per hour
		// is a typical storm-mode volume rate; the seconds per frame are guesses until real loads are measured
		// (LoopLoadLog already records them in Debug).
		internal const double FramesPerHour = 12;
		internal const double DownloadSecondsPerFrame = 1.4;
		internal const double BuildSecondsPerFrame = 0.8;

		private static readonly string[] DerivedNames =
		{
			nameof(YearIndex), nameof(MonthIndex), nameof(Date), nameof(DayNote), nameof(Days), nameof(StartIndex),
			nameof(DurationIndex), nameof(DurationMinutes), nameof(StartMinutes), nameof(StartFraction), nameof(EndFraction),
			nameof(LongFraction), nameof(IsLong), nameof(StartClock), nameof(EndClock), nameof(NextDayText),
			nameof(SummaryDay), nameof(LengthText), nameof(FramesText), nameof(LongNote), nameof(LoadEstimateText),
			nameof(LoadSplitText), nameof(StripMarks), nameof(StripDay), nameof(StripNextDay), nameof(Summary),
			nameof(IsReportsOnly), nameof(IsRadar), nameof(ShowIndex), nameof(RangeFirst), nameof(RangeLast), nameof(RangeDays),
			nameof(RangeText), nameof(RangeHint),
		};

		// ===== Reports only (the user's design, 2026-12-07): a range of up to seven whole days, no radar =====

		private bool _isReportsOnly;
		private DateOnly _rangeFirst;
		private DateOnly _rangeLast;

		// After a first click the next click on a later day (within the limit) ends the range; any other click starts anew.
		private bool _awaitingEnd;

		/// <summary>The Show switch: false = Radar + reports (the strip), true = Reports only (a range of days).</summary>
		public bool IsReportsOnly
		{
			get => _isReportsOnly;
			set
			{
				if (value == _isReportsOnly) return;
				_isReportsOnly = value;
				if (value && !_rangeSet)
				{
					// The first switch to Reports only starts the range on the picked day.
					_rangeFirst = Date;
					_rangeLast = Date;
					_rangeSet = true;
				}
				// The next click always STARTS a range (the picked day shows as a one-day range until then).
				_awaitingEnd = false;
				Changed();
			}
		}

		private bool _rangeSet;

		/// <summary>The Show switch as an index for a two-choice control (0 = Radar + reports, 1 = Reports only). A -1 is ignored.</summary>
		public int ShowIndex
		{
			get => _isReportsOnly ? 1 : 0;
			set { if (value is 0 or 1) IsReportsOnly = value == 1; }
		}

		/// <summary>Radar + reports: the strip and the times show.</summary>
		public bool IsRadar => !_isReportsOnly;

		/// <summary>The range's first day (Reports only).</summary>
		public DateOnly RangeFirst => _rangeSet ? _rangeFirst : Date;

		/// <summary>The range's last day (Reports only).</summary>
		public DateOnly RangeLast => _rangeSet ? _rangeLast : Date;

		/// <summary>How many days the range covers, 1 to <see cref="PastCastSpan.MaxDays"/>.</summary>
		public int RangeDays => RangeLast.DayNumber - RangeFirst.DayNumber + 1;

		/// <summary>"May 3 – 9 · 7 days".</summary>
		public string RangeText => $"{PastCastSpan.Range(RangeFirst, RangeLast)} · {RangeDays} {(RangeDays == 1 ? "day" : "days")}";

		/// <summary>What the next calendar click does.</summary>
		public string RangeHint => _awaitingEnd
			? $"Now click the last day, up to {PastCastSpan.MaxDays} days in all. Or Load this one day."
			: "Click the first day of a range.";

		/// <summary>Opens the window with the Show switch already on <paramref name="reportsOnly"/> (the pane's mode chip).</summary>
		public void PresetShow(bool reportsOnly) => IsReportsOnly = reportsOnly;

		/// <summary>Opens a Reports only range on these days (the range already loaded, so the window shows it).</summary>
		public void PresetRange(DateOnly first, DateOnly last)
		{
			if (last < first) (first, last) = (last, first);
			first = first < _min ? _min : first > _max ? _max : first;
			last = last < first ? first : last > _max ? _max : last;
			if (last.DayNumber - first.DayNumber >= PastCastSpan.MaxDays) last = first.AddDays(PastCastSpan.MaxDays - 1);
			_rangeFirst = first;
			_rangeLast = last;
			_rangeSet = true;
			_year = first.Year;
			_month = first.Month;
			_wantedDay = first.Day;
			_awaitingEnd = false;
			Changed();
		}

		/// <summary>Opens on a radar window ("Load radar here" on a storm report's card): Show on Radar + reports, this
		/// local day, start and length. The range, if one was preset, is kept for the switch.</summary>
		public void PresetRadarWindow(DateOnly day, int startMinutes, int durationIndex)
		{
			day = day < _min ? _min : day > _max ? _max : day;
			_year = day.Year;
			_month = day.Month;
			_wantedDay = day.Day;
			_startMinutes = Math.Clamp(startMinutes, 0, DayMinutes - 1);
			if (durationIndex >= 0 && durationIndex < _durations.Count) _durationIndex = durationIndex;
			_isReportsOnly = false;
			_awaitingEnd = false;
			RelabelEnds();
			Changed();
		}

		private readonly DateOnly _min;
		private readonly DateOnly _max;
		private readonly IReadOnlyList<int> _durations;
		private readonly IReadOnlyList<string> _durationLabels;
		private readonly UnitSet _units;
		private readonly int _frameCap;
		private int _year;
		private int _month;
		private int _wantedDay;
		private int _startMinutes;
		private int _durationIndex;

		public PastCastTimeframeDraft(DateOnly min, DateOnly max, DateOnly date, int startMinutes, int durationIndex,
			IReadOnlyList<int> durationMinutes, IReadOnlyList<string> durationLabels, UnitSet? units = null, int frameCap = int.MaxValue)
		{
			_min = min;
			_max = max < min ? min : max;
			_durations = durationMinutes;
			_durationLabels = durationLabels;
			_units = units ?? UnitFormat.Current;
			_frameCap = Math.Max(1, frameCap);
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
				radar.PastEventDurationIndex, RadarViewModel.PastEventMinutesByIndex, radar.PastEventDurationShortLabels, units,
				radar.PastEventFrameCap());
		}

		// ===== Lists the window binds (fixed for the window's life, so a ComboBox never loses its pick) =====

		/// <summary>Every year from the archive's first to this one.</summary>
		public IReadOnlyList<string> YearOptions { get; }

		/// <summary>January..December, in the user's language.</summary>
		public IReadOnlyList<string> MonthOptions { get; }

		/// <summary>Every start time of the day, one per <see cref="StepMinutes"/>.</summary>
		public IReadOnlyList<PastCastClockTime> StartOptions { get; }

		/// <summary>One End choice per window length. The LIST never changes; each choice's label follows the start time,
		/// so the End box keeps its pick when the start moves.</summary>
		public IReadOnlyList<PastCastTimeframeEndChoice> EndChoices { get; }

		/// <summary>The strip's hour marks: every 3 hours across <see cref="SpanMinutes"/> (twelve, evenly spaced).</summary>
		public IReadOnlyList<PastCastStripMark> StripMarks
		{
			get
			{
				var marks = new List<PastCastStripMark>(SpanMinutes / 180);
				for (var m = 0; m < SpanMinutes; m += 180) marks.Add(new PastCastStripMark(Clock(m)));
				return marks;
			}
		}

		/// <summary>The day row under the hour axis: the picked day ("Mon May 6") at the strip's start, and the next day
		/// ("Tue May 7") at its midnight. Their own row since 2026-12-07 (the user's call), off the hour labels.</summary>
		public string StripDay => Date.ToString("ddd MMM d", CultureInfo.CurrentCulture);

		public string StripNextDay => Date.AddDays(1).ToString("ddd MMM d", CultureInfo.CurrentCulture);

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
					// Reports only marks every day of the range.
					var on = _isReportsOnly ? d >= RangeFirst && d <= RangeLast : d == selected;
					cells.Add(new PastCastTimeframeDay(day, on, d >= _min && d <= _max));
				}
				return cells;
			}
		}

		/// <summary>A day clicked in the calendar (of the shown month).</summary>
		public void PickDay(int day)
		{
			if (day < 1 || day > DateTime.DaysInMonth(_year, _month)) return;
			if (_isReportsOnly) { PickRangeDay(new DateOnly(_year, _month, day)); return; }
			if (day == _wantedDay) return;
			_wantedDay = day;
			Changed();
		}

		// Reports only: the first click starts a range, a second on a later day inside the limit ends it. A day outside
		// the archive is ignored. The range's first day is also the day Radar + reports would use.
		private void PickRangeDay(DateOnly d)
		{
			if (d < _min || d > _max) return;
			if (_awaitingEnd && d > _rangeFirst && d.DayNumber - _rangeFirst.DayNumber < PastCastSpan.MaxDays)
			{
				_rangeLast = d;
				_awaitingEnd = false;
			}
			else
			{
				_rangeFirst = d;
				_rangeLast = d;
				_wantedDay = d.Day;
				_awaitingEnd = true;
			}
			_rangeSet = true;
			Changed();
		}

		// ===== The times =====

		/// <summary>The start, in minutes after local midnight. Kept exact (a saved event may start off the half-hour grid).
		/// Setting it keeps the LENGTH (the Start picker's rule).</summary>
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

		/// <summary>Whether the window carries on into the next day.</summary>
		public bool RunsPastMidnight => _startMinutes + DurationMinutes > DayMinutes;

		// ===== The strip (shares of SpanMinutes; the window places its parts from these) =====

		/// <summary>The window's start, as a share of the strip.</summary>
		public double StartFraction => (double)_startMinutes / SpanMinutes;

		/// <summary>The window's end, as a share of the strip.</summary>
		public double EndFraction => (double)(_startMinutes + DurationMinutes) / SpanMinutes;

		/// <summary>Where the window passes <see cref="LongMinutes"/>, as a share of the strip (the window's end when it
		/// is shorter). The part after it is hatched.</summary>
		public double LongFraction => (double)(_startMinutes + Math.Min(DurationMinutes, LongMinutes)) / SpanMinutes;

		/// <summary>A drag of the window's middle: its START goes to <paramref name="minutes"/> along the strip. The
		/// length is kept; the start snaps to the step and stays inside the picked day.</summary>
		public void MoveWindowTo(double minutes)
		{
			if (double.IsNaN(minutes)) return;
			StartMinutes = Math.Clamp(Snap(minutes), 0, DayMinutes - StepMinutes);
		}

		/// <summary>A drag of the START handle to <paramref name="minutes"/> along the strip. The END stays put, so the
		/// length changes (30 min to the longest length).</summary>
		public void DragStartTo(double minutes)
		{
			if (double.IsNaN(minutes)) return;
			var end = _startMinutes + DurationMinutes;
			var hi = Math.Min(DayMinutes - StepMinutes, end - MinLength);
			var lo = Math.Min(hi, Math.Max(0, end - MaxLength)); // an off-grid start late in the day can cross the two
			var start = Math.Clamp(Snap(minutes), lo, hi);
			SetWindow(start, end - start);
		}

		/// <summary>A drag of the END handle to <paramref name="minutes"/> along the strip. The start stays put.</summary>
		public void DragEndTo(double minutes)
		{
			if (double.IsNaN(minutes)) return;
			SetWindow(_startMinutes, Snap(minutes - _startMinutes));
		}

		/// <summary>An arrow key on the window's middle: one step later (+1) or earlier (-1).</summary>
		public void NudgeWindow(int steps) => MoveWindowTo(_startMinutes + steps * StepMinutes);

		/// <summary>An arrow key on the start handle.</summary>
		public void NudgeStart(int steps) => DragStartTo(_startMinutes + steps * StepMinutes);

		/// <summary>An arrow key on the end handle.</summary>
		public void NudgeEnd(int steps) => DragEndTo(_startMinutes + DurationMinutes + steps * StepMinutes);

		// ===== The readouts =====

		/// <summary>The start time, in two parts for the AM / PM colours.</summary>
		public PastCastClockTime StartClock => Clock(_startMinutes);

		/// <summary>The end time, in two parts.</summary>
		public PastCastClockTime EndClock => Clock((_startMinutes + DurationMinutes) % DayMinutes);

		/// <summary>" (next day)" when the window ends after midnight, else empty.</summary>
		public string NextDayText => RunsPastMidnight || _startMinutes + DurationMinutes == DayMinutes ? " (next day)" : string.Empty;

		/// <summary>"Mon May 6, 2024".</summary>
		public string SummaryDay => UnitFormat.Day(Date.ToDateTime(TimeOnly.MinValue), _units, weekday: true);

		/// <summary>"2 h", "1 h 30 min", "30 min".</summary>
		public string LengthText => Length(DurationMinutes);

		/// <summary>How many frames the loop will likely hold: a stand-in rate, capped by the Radar memory budget (a
		/// longer window is thinned to the cap).</summary>
		public int FrameEstimate => Math.Min(_frameCap, Math.Max(1, (int)Math.Round(DurationMinutes / 60.0 * FramesPerHour)));

		/// <summary>"2 h · about 24 frames".</summary>
		public string FramesText => $"{LengthText} · about {FrameEstimate} frames";

		/// <summary>Whether the window is past <see cref="LongMinutes"/> (the note shows).</summary>
		public bool IsLong => DurationMinutes > LongMinutes;

		/// <summary>The long-window note.</summary>
		public string LongNote => $"Loops longer than 3 hours take longer to load. This one has about {FrameEstimate} frames to fetch and build.";

		/// <summary>"About 1 min": a stand-in estimate from the frame count (see the constants).</summary>
		public string LoadEstimateText => "About " + Roughly(FrameEstimate * (DownloadSecondsPerFrame + BuildSecondsPerFrame));

		/// <summary>"Download 30 s · Build 20 s".</summary>
		public string LoadSplitText =>
			$"Download {Roughly(FrameEstimate * DownloadSecondsPerFrame)} · Build {Roughly(FrameEstimate * BuildSecondsPerFrame)}";

		/// <summary>"Mon May 6, 2024 · 10:30 PM to 12:30 AM (next day)": the plain-text readout.</summary>
		public string Summary => _isReportsOnly
			? $"{RangeText} · reports only"
			: $"{SummaryDay} · {StartClock} to {EndClock}{NextDayText}";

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

		private int MinLength => _durations[0];
		private int MaxLength => _durations[^1];

		private static int Snap(double minutes) => (int)Math.Round(minutes / StepMinutes) * StepMinutes;

		// Start and length together, as one change. The length becomes the nearest offered one, inside the offered range.
		private void SetWindow(int start, int length)
		{
			var index = NearestLength(Math.Clamp(length, MinLength, MaxLength));
			if (start == _startMinutes && index == _durationIndex) return;
			_durationIndex = index;
			if (start != _startMinutes) { _startMinutes = start; RelabelEnds(); }
			Changed();
		}

		private int NearestLength(int minutes)
		{
			var best = 0;
			for (var i = 1; i < _durations.Count; i++)
			{
				if (Math.Abs(_durations[i] - minutes) < Math.Abs(_durations[best] - minutes)) best = i;
			}
			return best;
		}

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

		// "2 h", "1 h 30 min", "30 min".
		private static string Length(int minutes) =>
			minutes < 60 ? $"{minutes} min" : minutes % 60 == 0 ? $"{minutes / 60} h" : $"{minutes / 60} h {minutes % 60} min";

		// A rough duration: "20 s", "1 min 30 s", "6 min". Never claims better than ten seconds.
		private static string Roughly(double seconds)
		{
			if (seconds < 60) return $"{Math.Max(10, (int)Math.Round(seconds / 10) * 10)} s";
			if (seconds < 120)
			{
				var rest = (int)Math.Round((seconds - 60) / 10) * 10;
				return rest == 0 ? "1 min" : rest == 60 ? "2 min" : $"1 min {rest} s";
			}
			return $"{(int)Math.Round(seconds / 60)} min";
		}

		// A time of day as the user's clock shows it ("10:30 PM" or "22:30"), in two parts so the window can tint AM / PM
		// (empty on a 24-hour clock). The window is in LOCAL time whatever the zone setting, so this never adds a "Z".
		private PastCastClockTime Clock(int minutes)
		{
			var t = DateTime.Today.AddMinutes(minutes % DayMinutes);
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

	/// <summary>One hour mark under the Timeframe window's strip: "Mon " (only at a midnight, else empty) and the time.</summary>
	public sealed record PastCastStripMark(PastCastClockTime Clock);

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
