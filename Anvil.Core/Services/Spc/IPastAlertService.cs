using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Anvil.Models;

namespace Anvil.Services
{
	/// <summary>
	/// The NWS warnings and SPC watches that were in effect during a PastCast window, from IEM's VTEC
	/// archive, written as two page files whose features carry their own time span (<c>t0</c>/<c>t1</c>,
	/// Unix ms) so the map can show exactly what was in effect at the displayed radar frame. The host maps
	/// <see cref="CacheDirectory"/> to the <c>pastalerts</c> virtual host.
	/// </summary>
	public interface IPastAlertService
	{
		string CacheDirectory { get; }

		/// <summary>Everything in effect at any moment of [start, end]. Never throws for a feed failure -
		/// that is <see cref="PastAlertFetch.Error"/>.</summary>
		Task<PastAlertFetch> FetchAsync(DateTimeOffset startUtc, DateTimeOffset endUtc, CancellationToken cancellationToken = default);

		/// <summary>Every Tornado / Severe thunderstorm / Flash flood WARNING in effect at any moment of [start, end] - the
		/// NowCast Warnings section's DAY list (its ended rows; CAP supplies the in-effect ones). One entry per event
		/// (<see cref="WarningTarget.Key"/>), Sent = first issued, Ends = the event's end. Null = the feed failed (never throws
		/// for that). Not cached: it is re-asked every few minutes and the day grows.</summary>
		Task<IReadOnlyList<WarningTarget>?> FetchWarningDayAsync(DateTimeOffset startUtc, DateTimeOffset endUtc, CancellationToken cancellationToken = default);

		/// <summary>The whole NWS bulletin with this IEM product id (a warning polygon's <c>product_id</c>), as it was sent. Kept on
		/// disk, so a second ask answers at once. Null = the archive has none, or it did not answer (never throws for that).</summary>
		Task<string?> FetchBulletinAsync(string productId, CancellationToken cancellationToken = default);

		/// <summary>SPC's text and probabilities for a tornado or severe thunderstorm watch, NowCast's as well as PastCast's. Kept on
		/// disk like the bulletins. Null = it could not be fetched (never throws for that); a watch the archive has no text for
		/// answers with empty ones.</summary>
		/// <param name="year">The year its number belongs to; null = the watch that was in effect just before <paramref name="until"/>.</param>
		Task<WatchText?> FetchWatchTextAsync(int number, int? year, DateTimeOffset until, CancellationToken cancellationToken = default);
	}

	/// <summary>The window's warning versions and watch counties (for the counts), and the two page files.</summary>
	public sealed record PastAlertFetch(bool Found,
		IReadOnlyList<PastAlert> Warnings, IReadOnlyList<PastAlert> Watches,
		string WarningsUrl, string WatchesUrl, string? Error = null)
	{
		public static PastAlertFetch Failed(string error) =>
			new(false, Array.Empty<PastAlert>(), Array.Empty<PastAlert>(), string.Empty, string.Empty, error);
	}
}
