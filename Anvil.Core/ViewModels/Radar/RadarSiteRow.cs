using Anvil.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Anvil.ViewModels
{
	/// <summary>
	/// A presentation row for one radar site, shared by the Radar Atlas, the tools tier's site picker and the dev site
	/// sweep. Wraps an immutable <see cref="RadarSite"/> with the observable state those lists need, so they
	/// render the same states as the on-map site keys.
	/// </summary>
	/// <remarks>
	/// Important: TWO DIFFERENT QUESTIONS, kept in two different words: <see cref="ClassLabel"/> is the NETWORK
	/// (NEXRAD / TDWR / Research) and never changes; <see cref="StatusLabel"/> is whether data is flowing. The
	/// network used to read "Operational", which looked like a status sitting beside a red Offline dot.
	/// Important: <see cref="Availability"/> has ONE writer - RadarViewModel's SITE AVAILABILITY block, through
	/// <see cref="SetAvailability"/> - which pushes the same state to the map markers in the same breath.
	/// </remarks>
	public sealed class RadarSiteRow : ObservableObject
	{
		public RadarSiteRow(RadarSite site) => Site = site;

		public RadarSite Site { get; }
		public string Id => Site.Id;
		public string Name => Site.Name;

		/// <summary>USPS state / territory code, or null for a site the generator couldn't place.</summary>
		public string? State => Site.State;

		/// <summary>The site's geography bucket for the Atlas's region filter; null without a state.</summary>
		public RadarSiteRegion? Region => RadarSiteRegions.For(Site.State);

		/// <summary>The row's second line - "Norman, OK", or just the name when there's no state. The
		/// state is the cheapest way to make a 200-row list findable: "Melbourne" only helps if you already
		/// knew it was in Florida.</summary>
		public string NameAndState => string.IsNullOrEmpty(Site.State) ? Name : $"{Name} · {Site.State}";

		/// <summary>The site's NETWORK (NEXRAD / Research / TDWR) - not its status; see the remarks.</summary>
		public string ClassLabel => Site.Class switch
		{
			RadarSiteClass.Research => "Research",
			RadarSiteClass.Tdwr => "TDWR",
			_ => "NEXRAD",
		};

		/// <summary>Antenna coordinates for the Atlas detail, e.g. "35.333, -97.278".</summary>
		public string Coords => UnitFormat.LatLon(Site.Latitude, Site.Longitude); // Settings -> Units -> Coordinates

		private SiteAvailability _availability;
		private bool _isReplayDay;

		/// <summary>Unknown until checked, then Online / Delayed / Offline (RadarSiteStatus holds the rules).</summary>
		public SiteAvailability Availability => _availability;

		/// <summary>True only when KNOWN to be down. Unknown is not offline, so "Online only" keeps unchecked
		/// sites rather than hiding the whole network before the first pass.</summary>
		public bool IsOffline => _availability == SiteAvailability.Offline;

		/// <summary>True while <see cref="Availability"/> describes the loaded PastCast TIMEFRAME (the site had scans in
		/// that window - known only for sites you've loaded there) rather than the live feed - the two must never share
		/// a label. (The name predates 2026-10-04, when it meant the whole replay DAY.)</summary>
		public bool IsReplayDay => _isReplayDay;

		public string StatusLabel => _availability switch
		{
			SiteAvailability.Unknown => _isReplayDay ? "Not checked" : "Checking…", // PastCast runs no pass: nothing is "checking"
			SiteAvailability.Online => _isReplayDay ? "Data for this timeframe" : "Online",
			SiteAvailability.Delayed => "Delayed", // live mode only
			_ => _isReplayDay ? "No data for this timeframe" : "Offline",
		};

		/// <summary>The one write path - see the remarks for who may call it.</summary>
		internal void SetAvailability(SiteAvailability availability, bool isReplayDay)
		{
			if (_availability == availability && _isReplayDay == isReplayDay)
			{
				return;
			}
			_availability = availability;
			_isReplayDay = isReplayDay;
			OnPropertyChanged(nameof(Availability));
			OnPropertyChanged(nameof(IsOffline));
			OnPropertyChanged(nameof(IsReplayDay));
			OnPropertyChanged(nameof(StatusLabel));
		}

		private bool _isFavorite;

		/// <summary>Starred by the user. Written ONLY by <see cref="RadarSiteFavoritesViewModel"/>, which also
		/// persists it.</summary>
		public bool IsFavorite
		{
			get => _isFavorite;
			set => SetProperty(ref _isFavorite, value);
		}

		private bool _isHome;

		/// <summary>The user's home site (at most one row). Written ONLY by <see cref="RadarSiteFavoritesViewModel"/>.</summary>
		public bool IsHome
		{
			get => _isHome;
			set => SetProperty(ref _isHome, value);
		}
	}
}
