using System.Linq;

namespace Anvil.Models
{
	/// <summary>What PastCast's Casting section has to say.</summary>
	public enum PastCastCastingFace
	{
		Nothing,

		/// <summary>A saved event.</summary>
		Event,

		/// <summary>Your own timeframe.</summary>
		Own,

		/// <summary>A range of days with no radar.</summary>
		Reports,

		/// <summary>The last load failed.</summary>
		Failed,
	}

	/// <summary>What PastCast holds, as text: what <see cref="PastCastCastingWords"/> is made from.</summary>
	/// <param name="EventName">The saved event's name, or empty for your own timeframe.</param>
	/// <param name="Day">The day it starts: "May 31, 2013".</param>
	/// <param name="Times">"5:30 to 7:30 PM".</param>
	/// <param name="Length">"2 hours".</param>
	/// <param name="Days">A Reports only range: "May 27 to 31, 2013".</param>
	/// <param name="Count">The loop's frames ("27"), or empty.</param>
	/// <param name="Caption">What the count is of ("frames loaded"), or a state of its own ("Loading...", "Select a site").</param>
	public sealed record PastCastCastingFacts(bool HasWindow = false, bool IsReportsOnly = false, string Error = "", string EventName = "",
		string Day = "", string Times = "", string Length = "", string Days = "", string Count = "", string Caption = "", string Site = "");

	/// <summary>The words of PastCast's Casting section in its low forms (TemporalPanePastCastCastingLine), longer and shorter.</summary>
	public sealed record PastCastCastingWords
	{
		public PastCastCastingFace Face { get; private init; }

		/// <summary>What is casting: the event, your timeframe's day, the range of days, or what went wrong.</summary>
		public string Title { get; private init; } = string.Empty;

		/// <summary><see cref="Title"/> where there is room for nothing else.</summary>
		public string ShortTitle { get; private init; } = string.Empty;

		/// <summary>The one fact beside the title.</summary>
		public string Detail { get; private init; } = string.Empty;

		/// <summary>Every fact but the loop's own, for one long line.</summary>
		public string AllDetail { get; private init; } = string.Empty;

		/// <summary>The second line, up to the site: what <see cref="Detail"/> has not said.</summary>
		public string Second { get; private init; } = string.Empty;

		/// <summary><see cref="Second"/> where it does not fit.</summary>
		public string ShortSecond { get; private init; } = string.Empty;

		/// <summary>The loop's frames, or empty.</summary>
		public string Count { get; private init; } = string.Empty;

		/// <summary>What comes after <see cref="Count"/>, up to the site.</summary>
		public string Caption { get; private init; } = string.Empty;

		public string Site { get; private init; } = string.Empty;

		/// <summary>Everything, for the tooltip: a low form cuts some of it.</summary>
		public string Tip { get; private init; } = string.Empty;

		public static PastCastCastingWords For(PastCastCastingFacts f)
		{
			if (f.Error.Length > 0)
			{
				const string retry = "Change the timeframe, or Load again to retry";
				return new()
				{
					Face = PastCastCastingFace.Failed,
					Title = f.Error,
					ShortTitle = ShortError(f.Error),
					AllDetail = retry,
					Second = retry,
					ShortSecond = "Load again to retry",
					Tip = $"{f.Error}\n{retry}",
				};
			}
			if (f.HasWindow)
			{
				var isEvent = f.EventName.Length > 0;
				var title = isEvent ? f.EventName : f.Day;
				var all = isEvent ? Join(f.Day, f.Times, f.Length) : Join(f.Times, f.Length);
				var frames = f.Count.Length > 0 ? $"{f.Count} {f.Caption.Split(' ')[0].TrimEnd(',')}" : f.Caption;
				return new()
				{
					Face = isEvent ? PastCastCastingFace.Event : PastCastCastingFace.Own,
					Title = title,
					ShortTitle = title,
					Detail = isEvent ? f.Day : f.Times,
					AllDetail = all,
					Second = UpToSite(Join(isEvent ? f.Times : f.Length, frames), f.Site),
					ShortSecond = UpToSite(frames, f.Site),
					Count = f.Count,
					Caption = UpToSite((f.Count.Length > 0 ? " " : "") + f.Caption, f.Site),
					Site = f.Site,
					Tip = $"{title}\n{all}\n{Join($"{f.Count} {f.Caption}".Trim(), f.Site)}".TrimEnd(),
				};
			}
			if (f.IsReportsOnly)
			{
				return new()
				{
					Face = PastCastCastingFace.Reports,
					Title = f.Days,
					ShortTitle = f.Days,
					Detail = "Reports only",
					AllDetail = "Reports only · no radar loaded",
					Second = "No radar loaded",
					ShortSecond = "No radar loaded",
					Tip = $"{f.Days}\nReports only · no radar loaded",
				};
			}
			return new()
			{
				Title = "Nothing yet. Choose what to replay:",
				ShortTitle = "Nothing yet",
				Tip = "Nothing yet. Choose what to replay",
			};
		}

		// "No KTLX data for timeframe" keeps its first half; anything else is too long to cut.
		private static string ShortError(string error)
		{
			const string tail = " for timeframe";
			return error.EndsWith(tail) ? error[..^tail.Length] : "Load failed";
		}

		private static string UpToSite(string text, string site) => text.Length > 0 && site.Length > 0 ? text + " · " : text;

		private static string Join(params string[] parts) => string.Join(" · ", parts.Where(p => p.Length > 0));
	}
}
