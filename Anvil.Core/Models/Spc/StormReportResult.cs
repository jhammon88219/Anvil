namespace Anvil.Models
{
	/// <summary>
	/// Outcome of fetching + caching a day's SPC storm reports (Tornado / Wind / Hail) for the verification
	/// overlay (see <see cref="Anvil.Services.IStormReportService.EnsureReportsAsync"/>). The per-type counts
	/// drive the card readouts. A valid-but-empty day (SPC published the file with no reports yet) reports
	/// <see cref="Found"/> = true with zero counts and no error.
	/// </summary>
	/// <param name="Found">True if at least one report file was fetched (or a cached file was reused), so the
	/// GeoJSON on disk reflects that convective day - even if the day had zero reports.</param>
	/// <param name="Tornado">Number of tornado reports written.</param>
	/// <param name="Wind">Number of wind reports written.</param>
	/// <param name="Hail">Number of hail reports written.</param>
	/// <param name="Error">A human-readable failure reason, or null on success.</param>
	/// <param name="Reports">Every report written, in file order - the Storm reports LIST. The counts above are
	/// taken from this same list, so the rows and the numbers can't disagree. Empty when not found.</param>
	public sealed record StormReportResult(
		bool Found,
		int Tornado,
		int Wind,
		int Hail,
		string? Error,
		System.Collections.Generic.IReadOnlyList<StormReportItem>? Reports = null)
	{
		/// <summary>A Reports only range drawn before IEM's full remarks came in: finishes true once the file on disk has
		/// them (rewrite the map's dots from it), false if it could not be rewritten. Null when the file is already final.</summary>
		public System.Threading.Tasks.Task<bool>? FullRemarks { get; init; }
	}
}
