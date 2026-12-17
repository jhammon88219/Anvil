using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Anvil.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Anvil.Services
{
	/// <summary>
	/// NATIVE-MAP (bolt-on): what the map PAGE has been told about its markers, kept in C# so the native map can draw the
	/// same radar-site keys, location reticle and search pin (Anvil.App Map/MapMarkers.cs).
	/// </summary>
	/// <remarks>
	/// <para>
	/// <see cref="MapService"/> updates it in the same calls that send the page its marker commands (showRadarSites,
	/// setSelectedRadarSite, the network toggles, focus, favorites, era, status, the user location and the search pin), so
	/// the native keys get exactly the page's inputs, whoever sent them. That includes the radar engine, which marks the
	/// loaded site and stays untouched (it is sealed).
	/// </para>
	/// <para>
	/// Which keys show is radar-sites.js's VISIBILITY RULES, ported in <see cref="IsShown"/>: a key shows only when every
	/// rule passes, and the LOADED site skips the declutter rules (isolation, favorites, focus). Not ported: the cursor
	/// reveal (SITE-REVEAL, experimental: the native map shows every key it would otherwise hide) and the collision
	/// fan-out of the opt-in TDWR / research keys (they draw where they are).
	/// </para>
	/// <para>
	/// Calls can arrive from any thread; set <see cref="Post"/> to run the changes on the UI thread, since the keys are
	/// bound to XAML.
	/// </para>
	/// </remarks>
	public sealed class MapMarkersMirror : ObservableObject
	{
		private readonly Dictionary<string, RadarSiteKey> _byId = new(StringComparer.OrdinalIgnoreCase);
		private bool _nexrad = true, _tdwr, _research, _focus;
		private string? _selected;
		private HashSet<string>? _favorites;
		private HashSet<string> _outOfEra = new(StringComparer.OrdinalIgnoreCase);
		private HashSet<string>? _covered;
		private HashSet<string> _offline = new(StringComparer.OrdinalIgnoreCase);
		private HashSet<string> _delayed = new(StringComparer.OrdinalIgnoreCase);
		private HashSet<string>? _unknown;
		private bool _replayDay;
		private IReadOnlyDictionary<string, SiteReturns>? _returns;
		private MapMarkerPoint? _userLocation;
		private MapMarkerPoint? _place;

		/// <summary>Runs a change on the UI thread; null runs it at once (tests).</summary>
		public Action<Action>? Post { get; set; }

		/// <summary>Every radar site's key, in the page's order. Replaced whole when the site list is sent.</summary>
		public IReadOnlyList<RadarSiteKey> Keys { get; private set; } = Array.Empty<RadarSiteKey>();

		/// <summary>The user-location reticle, or null when it is off the map.</summary>
		public MapMarkerPoint? UserLocation
		{
			get => _userLocation;
			private set { if (SetProperty(ref _userLocation, value)) OnPropertyChanged(nameof(HasUserLocation)); }
		}

		/// <summary>Whether the reticle shows. Bind visibility to THIS, never to a function of <see cref="UserLocation"/>:
		/// x:Bind's generated code skips a function binding when its reference argument becomes null, so the marker would
		/// never be told to hide.</summary>
		public bool HasUserLocation => _userLocation is not null;

		/// <summary>The search pin, or null when there is none.</summary>
		public MapMarkerPoint? Place
		{
			get => _place;
			private set { if (SetProperty(ref _place, value)) OnPropertyChanged(nameof(HasPlace)); }
		}

		/// <summary>Whether the search pin shows. Bound for the same reason as <see cref="HasUserLocation"/>.</summary>
		public bool HasPlace => _place is not null;

		// -- What MapService tells it (the page's commands, same arguments) --

		public void ShowSites(string sitesJson) => Run(() =>
		{
			var keys = new List<RadarSiteKey>();
			_byId.Clear();
			using (var document = JsonDocument.Parse(sitesJson))
			{
				foreach (var s in document.RootElement.EnumerateArray())
				{
					var id = s.TryGetProperty("id", out var i) ? i.GetString() ?? "" : "";
					if (id.Length == 0 || _byId.ContainsKey(id)) continue;
					var network = s.TryGetProperty("tdwr", out var t) && t.ValueKind == JsonValueKind.True ? RadarSiteClass.Tdwr
						: s.TryGetProperty("research", out var r) && r.ValueKind == JsonValueKind.True ? RadarSiteClass.Research
						: RadarSiteClass.Operational;
					var key = new RadarSiteKey(id, s.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "",
						s.GetProperty("lng").GetDouble(), s.GetProperty("lat").GetDouble(), network);
					_byId[id] = key;
					keys.Add(key);
				}
			}
			Keys = keys;
			OnPropertyChanged(nameof(Keys));
			ApplyStatus();
			ApplyRules();
			ApplyReturns();
		});

		public void SetSelected(string? id) => Run(() => { _selected = string.IsNullOrEmpty(id) ? null : id; ApplyRules(); });

		public void SetNexradVisible(bool on) => Run(() => { _nexrad = on; ApplyRules(); });

		public void SetTdwrVisible(bool on) => Run(() => { _tdwr = on; ApplyRules(); });

		public void SetResearchVisible(bool on) => Run(() => { _research = on; ApplyRules(); });

		public void SetFocus(bool on) => Run(() => { _focus = on; ApplyRules(); });

		public void SetFavoritesOnly(bool on, string idsJson) => Run(() =>
		{
			_favorites = on ? new HashSet<string>(ReadIds(idsJson), StringComparer.OrdinalIgnoreCase) : null;
			ApplyRules();
		});

		public void SetOutOfEra(string idsJson) => Run(() =>
		{
			_outOfEra = new HashSet<string>(ReadIds(idsJson), StringComparer.OrdinalIgnoreCase);
			ApplyRules();
		});

		/// <summary>The page's setRadarSitesStatus: { offline: [ids], delayed: [ids], unknown: [ids], replayDay }.
		/// Unreadable = all unknown.</summary>
		public void SetStatus(string statusJson) => Run(() =>
		{
			try
			{
				using var document = JsonDocument.Parse(statusJson);
				var root = document.RootElement;
				_offline = new HashSet<string>(root.TryGetProperty("offline", out var off) ? Ids(off) : [], StringComparer.OrdinalIgnoreCase);
				_delayed = new HashSet<string>(root.TryGetProperty("delayed", out var del) ? Ids(del) : [], StringComparer.OrdinalIgnoreCase);
				_unknown = new HashSet<string>(root.TryGetProperty("unknown", out var unk) ? Ids(unk) : [], StringComparer.OrdinalIgnoreCase);
				_replayDay = root.TryGetProperty("replayDay", out var day) && day.ValueKind == JsonValueKind.True;
			}
			catch (JsonException)
			{
				_offline = new(StringComparer.OrdinalIgnoreCase);
				_delayed = new(StringComparer.OrdinalIgnoreCase);
				_unknown = null;
				_replayDay = false;
			}
			ApplyStatus();
		});

		/// <summary>One site's live result as its check lands ("online" / "delayed" / "offline" / "unknown").</summary>
		public void SetOneStatus(string id, string state) => Run(() =>
		{
			_unknown ??= new HashSet<string>(_byId.Keys, StringComparer.OrdinalIgnoreCase);
			if (state == "unknown") _unknown.Add(id); else _unknown.Remove(id);
			if (state == "offline") _offline.Add(id); else _offline.Remove(id);
			if (state == "delayed") _delayed.Add(id); else _delayed.Remove(id);
			_replayDay = false;
			if (_byId.TryGetValue(id, out var key)) key.SetStatus(StatusOf(id), _replayDay);
		});

		/// <summary>What each site is seeing, or null for no marks at all. Only NEXRAD radars tell rain from birds, so the
		/// other networks are never marked; a NEXRAD site missing from the list has no data.</summary>
		public void SetReturns(IReadOnlyDictionary<string, SiteReturns>? returns) => Run(() =>
		{
			_returns = returns;
			ApplyReturns();
		});

		public void ShowUserLocation(double longitude, double latitude, string label) =>
			Run(() => UserLocation = new MapMarkerPoint(longitude, latitude, label));

		public void ClearUserLocation() => Run(() => UserLocation = null);

		public void ShowPlace(double longitude, double latitude, string label) =>
			Run(() => Place = new MapMarkerPoint(longitude, latitude, label));

		public void ClearPlace() => Run(() => Place = null);

		/// <summary>
		/// The state-isolation coverage gate, worked out by the native map (the page works it out itself): the ids of the
		/// sites whose range reaches the isolated region, or null when nothing is isolated.
		/// </summary>
		public void SetCoverage(IEnumerable<string>? coveredIds) => Run(() =>
		{
			_covered = coveredIds is null ? null : new HashSet<string>(coveredIds, StringComparer.OrdinalIgnoreCase);
			ApplyRules();
		});

		// -- The rules --

		/// <summary>
		/// radar-sites.js's VISIBILITY RULES for one key. What exists (network toggle, era) binds every key; the declutter
		/// rules (isolation coverage, favorites only, focus) never hide the LOADED site.
		/// </summary>
		public static bool IsShown(string id, RadarSiteClass network, MarkerRules rules)
		{
			var networkOn = network switch
			{
				RadarSiteClass.Research => rules.Research,
				RadarSiteClass.Tdwr => rules.Tdwr,
				_ => rules.Nexrad,
			};
			if (!networkOn || rules.OutOfEra.Contains(id)) return false;
			if (string.Equals(id, rules.Selected, StringComparison.OrdinalIgnoreCase)) return true;
			if (rules.Covered is { } covered && !covered.Contains(id)) return false;
			if (rules.Favorites is { } favorites && !favorites.Contains(id)) return false;
			return !rules.Focus || rules.Selected is null;
		}

		/// <summary>The inputs of <see cref="IsShown"/>.</summary>
		public sealed record MarkerRules(bool Nexrad, bool Tdwr, bool Research, ISet<string> OutOfEra, ISet<string>? Covered,
			ISet<string>? Favorites, bool Focus, string? Selected);

		/// <summary>
		/// Distance in metres from a point to the region's rings: 0 inside any ring, else the shortest distance to an edge,
		/// on a local flat plane round the point (geo.js coverageDistanceMeters). Rings are [lon, lat] pairs.
		/// </summary>
		public static double CoverageDistanceMeters(double longitude, double latitude, IEnumerable<double[][]> rings)
		{
			const double metersPerDegree = 111_320;
			var perLat = metersPerDegree;
			var perLon = metersPerDegree * Math.Cos(latitude * Math.PI / 180);
			double X(double[] v) => (v[0] - longitude) * perLon;
			double Y(double[] v) => (v[1] - latitude) * perLat;
			var ringList = rings as IList<double[][]> ?? rings.ToList();

			foreach (var ring in ringList)
			{
				var odd = false;
				for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
				{
					double yi = Y(ring[i]), yj = Y(ring[j]);
					if ((yi > 0) != (yj > 0) && 0 < (X(ring[j]) - X(ring[i])) * (0 - yi) / (yj - yi) + X(ring[i]))
						odd = !odd;
				}
				if (odd) return 0;
			}

			var best = double.PositiveInfinity;
			foreach (var ring in ringList)
			{
				for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
				{
					double ax = X(ring[j]), ay = Y(ring[j]);
					double dx = X(ring[i]) - ax, dy = Y(ring[i]) - ay;
					var length = dx * dx + dy * dy;
					var t = length > 0 ? Math.Clamp((-ax * dx - ay * dy) / length, 0, 1) : 0;
					double cx = ax + t * dx, cy = ay + t * dy;
					best = Math.Min(best, Math.Sqrt(cx * cx + cy * cy));
				}
			}
			return best;
		}

		/// <summary>A WSR-88D's usable range for the isolation gate (map.js STATE_ISO_COVERAGE_KM).</summary>
		public const double CoverageMeters = 230_000;

		private void ApplyRules()
		{
			var rules = new MarkerRules(_nexrad, _tdwr, _research, _outOfEra, _covered, _favorites, _focus, _selected);
			foreach (var key in Keys)
			{
				key.IsShown = IsShown(key.Id, key.Network, rules);
				key.IsSelected = string.Equals(key.Id, _selected, StringComparison.OrdinalIgnoreCase);
			}
		}

		private void ApplyStatus()
		{
			foreach (var key in Keys)
				key.SetStatus(StatusOf(key.Id), _replayDay);
		}

		private void ApplyReturns()
		{
			foreach (var key in Keys)
			{
				key.Returns = _returns is null || !key.IsNexrad ? null
					: _returns.TryGetValue(key.Id, out var returns) ? returns
					: new SiteReturns(SiteReturnsKind.NoData);
			}
		}

		private SiteAvailability StatusOf(string id) =>
			_unknown is null || _unknown.Contains(id) ? SiteAvailability.Unknown
			: _offline.Contains(id) ? SiteAvailability.Offline
			: _delayed.Contains(id) ? SiteAvailability.Delayed
			: SiteAvailability.Online;

		private void Run(Action change)
		{
			if (Post is { } post) post(change);
			else change();
		}

		private static IEnumerable<string> ReadIds(string json)
		{
			try
			{
				using var document = JsonDocument.Parse(string.IsNullOrEmpty(json) ? "[]" : json);
				return Ids(document.RootElement).ToList();
			}
			catch (JsonException)
			{
				return [];
			}
		}

		private static IEnumerable<string> Ids(JsonElement array) =>
			array.ValueKind == JsonValueKind.Array
				? array.EnumerateArray().Select(e => e.GetString()).Where(s => !string.IsNullOrEmpty(s)).Select(s => s!).ToList()
				: [];
	}

	/// <summary>A single marker the page shows: where, and its tooltip or name.</summary>
	public sealed record MapMarkerPoint(double Longitude, double Latitude, string Label)
	{
		public bool HasLabel => Label.Length > 0;
	}

	/// <summary>
	/// NATIVE-MAP (bolt-on): one radar site's key on the native map. Its INK is its status (radar-site-keys.css): the
	/// network's colour online, red offline, grey not checked yet; the face and edge are chrome (Map/MapOverlays/MapOverlaySiteKeys.cs draws them).
	/// </summary>
	public sealed class RadarSiteKey : ObservableObject
	{
		private bool _isShown, _isSelected;
		private SiteReturns? _returns;
		private SiteAvailability _status = SiteAvailability.Unknown;
		private bool _replayDay;

		public RadarSiteKey(string id, string name, double longitude, double latitude, RadarSiteClass network)
		{
			Id = id;
			Name = name;
			Longitude = longitude;
			Latitude = latitude;
			Network = network;
		}

		public string Id { get; }
		public string Name { get; }
		public double Longitude { get; }
		public double Latitude { get; }
		public RadarSiteClass Network { get; }

		/// <summary>Which network the key is on, shown by its dot's shape: a circle (NEXRAD), a diamond (TDWR) or a square (research).</summary>
		public bool IsNexrad => Network == RadarSiteClass.Operational;
		public bool IsTdwr => Network == RadarSiteClass.Tdwr;
		public bool IsResearch => Network == RadarSiteClass.Research;

		public bool IsShown { get => _isShown; internal set => SetProperty(ref _isShown, value); }

		public bool IsSelected { get => _isSelected; internal set => SetProperty(ref _isSelected, value); }

		/// <summary>What the site is seeing; null when its key is not marked (marks off, or not a NEXRAD site).</summary>
		public SiteReturns? Returns
		{
			get => _returns;
			internal set { if (SetProperty(ref _returns, value)) RaiseMarks(); }
		}

		/// <summary>The returns as drawn: an offline site wears no mark, since it is seeing nothing.</summary>
		public SiteReturns? Mark => IsOffline ? null : _returns;

		// The badge's icon, one flag each for the loading ring's XAML.
		public bool HasBadge => IsRainMarked || IsSnowMarked || IsHailMarked || IsBiologicalMarked;
		public bool IsRainMarked => Mark?.Kind == SiteReturnsKind.Rain;
		public bool IsSnowMarked => Mark?.Kind == SiteReturnsKind.Snow;
		public bool IsHailMarked => Mark?.Kind == SiteReturnsKind.Hail;
		public bool IsBiologicalMarked => Mark?.Kind == SiteReturnsKind.Biological;

		private void RaiseMarks()
		{
			OnPropertyChanged(nameof(Mark));
			OnPropertyChanged(nameof(HasBadge));
			OnPropertyChanged(nameof(IsRainMarked));
			OnPropertyChanged(nameof(IsSnowMarked));
			OnPropertyChanged(nameof(IsHailMarked));
			OnPropertyChanged(nameof(IsBiologicalMarked));
		}

		public SiteAvailability Status => _status;

		/// <summary>An offline key's body does nothing (its menu chevron still works).</summary>
		public bool IsOffline => _status == SiteAvailability.Offline;

		public bool CanLoad => !IsOffline;

		/// <summary>The status ink of the dot and the name ("#RRGGBB"). DATA, never themed.</summary>
		public string Ink => InkOf(_status, Network);

		/// <summary>The chevron's ink, which differs from <see cref="Ink"/> offline (near-white) and unchecked (light grey).</summary>
		public string ChevronInk => ChevronInkOf(_status, Network);

		/// <summary>The status ink of a key of this network in this state (the native map draws one layer per ink).</summary>
		public static string InkOf(SiteAvailability status, RadarSiteClass network) => status switch
		{
			SiteAvailability.Offline => "#F07070",
			// Delayed: orange (the user's choice, 2026-12-14; no NWS standard), every network alike - lateness matters more
			// than which network it is. The key's lighter sibling of the dots' #F0883E.
			SiteAvailability.Delayed => "#F2A05C",
			SiteAvailability.Unknown => "#7A7F86",
			_ => network switch
			{
				RadarSiteClass.Tdwr => "#7AABFA",
				RadarSiteClass.Research => "#A893F5",
				_ => "#6FDB7F",
			},
		};

		/// <summary>The chevron ink of a key of this network in this state.</summary>
		public static string ChevronInkOf(SiteAvailability status, RadarSiteClass network) => status switch
		{
			SiteAvailability.Offline => "#F2F2F2",
			SiteAvailability.Unknown => "#B0B6BE",
			_ => InkOf(status, network),
		};

		/// <summary>The edge: the key's own ink while selected, else empty (the chrome edge).</summary>
		public string SelectedEdge => _isSelected ? Ink : "";

		/// <summary>The tooltip: the site's name and what its status means (radar-sites.js applySiteStatus).</summary>
		public string Tooltip => Name + _status switch
		{
			SiteAvailability.Unknown => _replayDay ? " · not checked for this timeframe" : " · checking availability",
			SiteAvailability.Offline => _replayDay ? " · no data for this timeframe" : " · offline (no recent data)",
			SiteAvailability.Delayed => " · delayed (data arriving late)",
			_ => "",
		};

		internal void SetStatus(SiteAvailability status, bool replayDay)
		{
			if (_status == status && _replayDay == replayDay) return;
			_status = status;
			_replayDay = replayDay;
			OnPropertyChanged(nameof(Status));
			OnPropertyChanged(nameof(IsOffline));
			OnPropertyChanged(nameof(CanLoad));
			OnPropertyChanged(nameof(Ink));
			OnPropertyChanged(nameof(ChevronInk));
			OnPropertyChanged(nameof(SelectedEdge));
			OnPropertyChanged(nameof(Tooltip));
			RaiseMarks();
		}

		protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
		{
			base.OnPropertyChanged(e);
			if (e.PropertyName == nameof(IsSelected)) base.OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(SelectedEdge)));
		}
	}
}
