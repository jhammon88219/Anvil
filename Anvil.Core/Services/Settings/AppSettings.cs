using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Anvil.Services
{
	/// <summary>
	/// Every user-configurable, persisted app setting, as ONE observable POCO. This is the entire surface
	/// you extend to add a setting: declare a typed property with its default inline (via
	/// <c>SetProperty</c>) and <see cref="SettingsService"/> serializes + loads it automatically - auto-save
	/// is wired to <see cref="ObservableObject.PropertyChanged"/>, so there are no keys, no per-setting
	/// plumbing, and no explicit save calls. Keep every value JSON-serializable (primitives, strings, enums,
	/// simple records/collections).
	/// </summary>
	public sealed class AppSettings : ObservableObject
	{
		private string _mapDataFolder = "";
		/// <summary>
		/// User-chosen folder holding the offline basemap PMTiles file. Empty = use the runtime-resolved
		/// default; read the EFFECTIVE folder off <see cref="ISettingsService.MapDataFolder"/> (which applies
		/// that fallback), and write here to change it.
		/// </summary>
		public string MapDataFolder
		{
			get => _mapDataFolder;
			set => SetProperty(ref _mapDataFolder, value);
		}

		/// <summary>
		/// The online basemap source offered when <see cref="UseOnlineTiles"/> is on, and the default the
		/// Map Controls window prefills. Protomaps' hosted API serves the SAME schema the bundled file does,
		/// so the app's styles render identically against it - but it needs an API key appended (free for
		/// non-commercial use, soft cap 1M tile requests/month). A self-hosted PMTiles archive
		/// (<c>pmtiles://https://...</c>) or any other Protomaps-schema TileJSON / <c>{z}/{x}/{y}</c> template
		/// works here too; the page tells the three forms apart (map.js <c>tileSourceFor</c>).
		/// </summary>
		public const string DefaultOnlineTilesUrl = "https://api.protomaps.com/tiles/v4.json?key=";

		private bool _useOnlineTiles;
		/// <summary>
		/// Stream the basemap's vector tiles from <see cref="OnlineTilesUrl"/> instead of the bundled
		/// offline PMTiles file. Default OFF - offline is the point of the app, and this only changes where
		/// the tiles come from, never how they are styled.
		/// </summary>
		public bool UseOnlineTiles
		{
			get => _useOnlineTiles;
			set => SetProperty(ref _useOnlineTiles, value);
		}

		private string _onlineTilesUrl = DefaultOnlineTilesUrl;
		/// <summary>
		/// Where online tiles come from. Kept as ONE free-form string (key included) rather than a vendor
		/// enum plus a key field, so pointing Anvil at a self-hosted bucket later is a settings change
		/// rather than a code change.
		/// </summary>
		public string OnlineTilesUrl
		{
			get => _onlineTilesUrl;
			set => SetProperty(ref _onlineTilesUrl, value);
		}

		private string _basemapFilePath = "";
		/// <summary>
		/// The offline map Anvil draws, as a full path - set by map setup (a finished download, Use, an existing file).
		/// Empty = the older rule: <c>usa_full.pmtiles</c> in <see cref="MapDataFolder"/> (or the Desktop guess). Read the
		/// EFFECTIVE file off <see cref="ISettingsService.MapDataFolder"/> + <see cref="ISettingsService.MapDataFileName"/>.
		/// Drawn at once - MainWindow re-points the map when it changes.
		/// </summary>
		public string BasemapFilePath
		{
			get => _basemapFilePath;
			set => SetProperty(ref _basemapFilePath, value);
		}

		private string _basemapSaveFolder = "";
		/// <summary>Where map setup saves downloads (its Browse...). Empty = <c>%USERPROFILE%\Anvil Maps</c>.</summary>
		public string BasemapSaveFolder
		{
			get => _basemapSaveFolder;
			set => SetProperty(ref _basemapSaveFolder, value);
		}

		private List<string> _basemapAddedFiles = new();
		/// <summary>Map files added from elsewhere (Settings -> Basemap -> Add a map file..., the setup window's existing file):
		/// listed under Your map files where they sit - never copied.</summary>
		public List<string> BasemapAddedFiles
		{
			get => _basemapAddedFiles;
			set => SetProperty(ref _basemapAddedFiles, value);
		}

		private List<string> _basemapPendingDeletes = new();
		/// <summary>Map files the user deleted while Windows still held them open (the map was drawing one): removed at the
		/// next launch, before anything opens them (App.OnLaunched).</summary>
		public List<string> BasemapPendingDeletes
		{
			get => _basemapPendingDeletes;
			set => SetProperty(ref _basemapPendingDeletes, value);
		}

		private bool _devPretendNoMap;
		/// <summary>
		/// DEV-ONLY (Settings -> Dev -> Map setup window): the next launch behaves like a new user's - map setup shows even
		/// though a map exists. Cleared when map setup hands over to Anvil.
		/// </summary>
		public bool DevPretendNoMap
		{
			get => _devPretendNoMap;
			set => SetProperty(ref _devPretendNoMap, value);
		}

		private bool _showBasemapSetupAtLaunch = true;
		/// <summary>
		/// Show the map setup window before Anvil opens while Anvil has no usable map (no offline file found, no keyed
		/// online source). Default on; the window's "Stop showing this at launch" box turns it off, Settings -> Basemap
		/// -> At launch turns it back on.
		/// </summary>
		public bool ShowBasemapSetupAtLaunch
		{
			get => _showBasemapSetupAtLaunch;
			set => SetProperty(ref _showBasemapSetupAtLaunch, value);
		}

		// The three SITE-MARKER toggles on the tools tier (MapControlsStrip), one per network. MAP MARKERS ONLY -
		// the Atlas and the site picker list every network whatever these say.
		private bool _showNexradSites = true;
		/// <summary>Show the operational WSR-88D (NEXRAD) site markers. Default on.</summary>
		public bool ShowNexradSites
		{
			get => _showNexradSites;
			set => SetProperty(ref _showNexradSites, value);
		}

		private bool _showTdwrs;
		/// <summary>Show the FAA Terminal Doppler Weather Radar (<c>T***</c>) markers. Opt-in, default off.</summary>
		public bool ShowTdwrs
		{
			get => _showTdwrs;
			set => SetProperty(ref _showTdwrs, value);
		}

		private bool _showResearchRadars;
		/// <summary>Show the research/test radar markers (e.g. the ROC test bed KCRI). Opt-in, default off.</summary>
		public bool ShowResearchRadars
		{
			get => _showResearchRadars;
			set => SetProperty(ref _showResearchRadars, value);
		}

		private string _basemapStyleId = "";
		/// <summary>
		/// Settings -> Appearance -> Basemap: the bundled style drawn under everything when it is NOT the theme's own.
		/// "" (default) = follow the theme. Picking a theme clears it. (Was session-only; persisted since 2026-11-16.)
		/// </summary>
		public string BasemapStyleId
		{
			get => _basemapStyleId;
			set => SetProperty(ref _basemapStyleId, value ?? "");
		}

		private string _backdropId = "";
		/// <summary>
		/// Settings -> Appearance -> Backdrop for Water: a <see cref="Anvil.Models.BackdropChoice"/> id ("mica", "micaAlt", "acrylic").
		/// "" (default) or an unknown id = None, the solid ground colour.
		/// </summary>
		public string BackdropId
		{
			get => _backdropId;
			set => SetProperty(ref _backdropId, value ?? "");
		}

		private int _backdropWaterTint = 40;
		/// <summary>
		/// Settings -> Appearance -> Water tint: with a backdrop on, how much of the theme's water color covers it in the
		/// ocean and lakes, 0 (clear, only the backdrop) to 100 (solid water). Default 40. Read through
		/// <see cref="Anvil.Services.IThemeService.WaterTint"/>, which clamps it.
		/// </summary>
		public int BackdropWaterTint
		{
			get => _backdropWaterTint;
			set => SetProperty(ref _backdropWaterTint, value);
		}

		private int _radarCacheMaxGb = 5;
		/// <summary>
		/// Ceiling (GB) for the on-disk NEXRAD volume cache, enforced by <see cref="SettingsService"/>'s
		/// consumer <c>Level2RadarService</c> at startup (oldest-first). User-adjustable in the App Settings
		/// card's Storage section - the settings service's first real consumer.
		/// </summary>
		public int RadarCacheMaxGb
		{
			get => _radarCacheMaxGb;
			set => SetProperty(ref _radarCacheMaxGb, value);
		}

		// -- Settings -> Storage: the radar engine's other three limits, read live by Level2RadarService (user OK'd the
		//    engine edit 2026-11-15). Were the consts CacheMaxAge / DiagnosticsMaxBytes / DiagnosticsMaxAge. --
		private int _radarCacheKeepDays = 5;
		/// <summary>Radar volumes' Keep for (days): older cached volumes are deleted at launch and by the in-session sweeps.</summary>
		public int RadarCacheKeepDays
		{
			get => _radarCacheKeepDays;
			set => SetProperty(ref _radarCacheKeepDays, value);
		}

		private int _radarDiagnosticsMaxGb = 2;
		/// <summary>Radar diagnostics' Max size (GB).</summary>
		public int RadarDiagnosticsMaxGb
		{
			get => _radarDiagnosticsMaxGb;
			set => SetProperty(ref _radarDiagnosticsMaxGb, value);
		}

		private int _radarDiagnosticsKeepDays = 180;
		/// <summary>Radar diagnostics' Keep for (days).</summary>
		public int RadarDiagnosticsKeepDays
		{
			get => _radarDiagnosticsKeepDays;
			set => SetProperty(ref _radarDiagnosticsKeepDays, value);
		}

		// -- Settings -> Storage: weather data (every CachingHttpService folder) + logs, applied by StorageService
		//    at launch and on change. Choices = Models/Map/StorageLimits. --
		private int _weatherDataMaxMb = 500;
		/// <summary>Weather data's Max size (MB): past it, the oldest files go first.</summary>
		public int WeatherDataMaxMb
		{
			get => _weatherDataMaxMb;
			set => SetProperty(ref _weatherDataMaxMb, value);
		}

		private int _weatherDataKeepDays = 30;
		/// <summary>Weather data's Keep for (days). Was the fixed 30-day CachingHttpService sweep.</summary>
		public int WeatherDataKeepDays
		{
			get => _weatherDataKeepDays;
			set => SetProperty(ref _weatherDataKeepDays, value);
		}

		private int _logsMaxMb = 100;
		/// <summary>The app logs' Max size (MB).</summary>
		public int LogsMaxMb
		{
			get => _logsMaxMb;
			set => SetProperty(ref _logsMaxMb, value);
		}

		private int _logsKeepDays = 90;
		/// <summary>The app logs' Keep for (days). Was Serilog's 90-file limit.</summary>
		public int LogsKeepDays
		{
			get => _logsKeepDays;
			set => SetProperty(ref _logsKeepDays, value);
		}

		private double? _radarMemoryGb;
		/// <summary>
		/// "Radar memory" (Settings -> Radar): GB a PastCast loop's decoded geometry may hold, which sizes the loop's frame
		/// cap (<see cref="Models.RadarMemoryBudget"/>). NULL = the recommended default (a quarter of RAM), so a RAM
		/// upgrade moves it; clamped to this PC on read.
		/// </summary>
		public double? RadarMemoryGb
		{
			get => _radarMemoryGb;
			set => SetProperty(ref _radarMemoryGb, value);
		}

		private int _settingsTabIndex;
		/// <summary>
		/// Which tab the Settings window reopens on. Important: Persisted as a raw INDEX, so it can outlive the tab
		/// that wrote it: a Debug session can quit on the dev tab (index 4) and a Release build then has no
		/// such tab. <see cref="ViewModels.MapViewModel.SettingsTabIndex"/> clamps on load - never trust this
		/// value against a tab count without clamping first.
		/// </summary>
		public int SettingsTabIndex
		{
			get => _settingsTabIndex;
			set => SetProperty(ref _settingsTabIndex, value);
		}

		private int _atlasTabIndex;
		/// <summary>Which tab the Anvil Atlas reopens on: 0 = Radar sites, 1 = Past events. A raw index,
		/// clamped by <see cref="ViewModels.MapViewModel.AtlasTabIndex"/>.</summary>
		public int AtlasTabIndex
		{
			get => _atlasTabIndex;
			set => SetProperty(ref _atlasTabIndex, value);
		}

		private string _monitorMode = "Single";
		/// <summary>
		/// The monitor mode (<c>"Single"</c> or <c>"Multi"</c>), from the Settings window's Window Mode tab. A STRING
		/// rather than an enum so an unrecognized value from a hand-edited or future file parses back to the
		/// default instead of failing the whole settings load. Important: Multi is not built:
		/// <see cref="ViewModels.MapViewModel.MonitorMode"/> resolves any value to Single until it is.
		/// </summary>
		public string MonitorMode
		{
			get => _monitorMode;
			set => SetProperty(ref _monitorMode, value);
		}

		private string _scrubberStyle = "Dots";
		/// <summary>
		/// The bar's loop scrubber (Settings -> Radar Console): <c>"Classic"</c> (one solid cell per frame) or
		/// <c>"Dots"</c> (each frame a block of dots that fill as it loads). A STRING, read through
		/// <see cref="Models.ScrubberStyles"/>, so an unknown value falls back instead of failing the load.
		/// </summary>
		public string ScrubberStyle
		{
			get => _scrubberStyle;
			set => SetProperty(ref _scrubberStyle, value);
		}

		// -- PastCast timeframe (the replay window's pickers) -----------------------------------------
		// The last timeframe the user chose, so reopening PastCast offers the event they were last
		// watching instead of the built-in default. These three ARE the defaults now - RadarViewModel
		// restores from them on construction and writes them back on every picker change.
		// Important: Stored as VALUES, not as the picker INDICES the view model works in: the year index is
		// 1991-based and the duration index points into a fixed option list, so a persisted index would
		// silently change meaning if either list ever moved. A calendar day + a local time-of-day + a
		// window length can't.

		private string _pastCastDate = "2011-05-24";
		/// <summary>
		/// The replay window's calendar day as <c>yyyy-MM-dd</c> (a LOCAL calendar date, not an instant -
		/// see <c>RadarViewModel.LocalMidnight</c>). Default 2011-05-24, a frequently-revisited event.
		/// Important: A STRING for the same reason <see cref="MonitorMode"/> is one: an unparseable or
		/// hand-edited value falls back to the default instead of failing the whole settings load.
		/// </summary>
		public string PastCastDate
		{
			get => _pastCastDate;
			set => SetProperty(ref _pastCastDate, value);
		}

		private int _pastCastStartMinutes = 17 * 60;
		/// <summary>Start time-of-day of the replay window, as minutes past LOCAL midnight (default
		/// 5:00 PM). Minutes rather than a <c>TimeSpan</c>/<c>DateTime</c> so nothing about a time ZONE or
		/// a date is smuggled into the value - it is exactly what the TimePicker holds.</summary>
		public int PastCastStartMinutes
		{
			get => _pastCastStartMinutes;
			set => SetProperty(ref _pastCastStartMinutes, value);
		}

		private int _pastCastDurationMinutes = 120;
		/// <summary>How long a window the replay loads, in minutes (default 2 hours). Important: The LENGTH, not
		/// the segmented picker's index: the view model maps it back through its own minutes table, so a
		/// value that table no longer offers falls back to the default rather than selecting a different
		/// duration.</summary>
		public int PastCastDurationMinutes
		{
			get => _pastCastDurationMinutes;
			set => SetProperty(ref _pastCastDurationMinutes, value);
		}

		private string _themeId = "";
		/// <summary>
		/// Settings -> Appearance -> Theme: the user's CHOICE, as a <see cref="Anvil.Models.ThemeChoice"/> id. That is
		/// <see cref="Anvil.Models.ThemeChoice.SystemId"/> (follow Windows light or dark, live) or an <see cref="IThemeProvider"/>
		/// theme id (always that theme). Empty = System, the default since 2026-12-04.
		/// </summary>
		/// <remarks>
		/// Important: This is the CHOICE, never the drawn theme. With System chosen the drawn theme changes with Windows and is
		/// not saved anywhere; saving it here would turn System into a fixed theme on the next launch.
		/// Important: A STRING, for the same reason <see cref="MonitorMode"/> is: an id this build doesn't have falls back
		/// (to System) instead of failing the whole settings load.
		/// </remarks>
		public string ThemeId
		{
			get => _themeId;
			set => SetProperty(ref _themeId, value);
		}

		private string _mapIsolation = "";
		/// <summary>
		/// What the map's isolation picker was resting on: <c>"None"</c>, <c>"Conus"</c>, or a state NAME
		/// (matching <c>StateIsolationViewModel.States</c>). Empty or unrecognized = No Isolation, which is
		/// also the first-run default - the app opens on the whole map and masking is something you ask for.
		/// </summary>
		/// <remarks>
		/// Important: ONE string holding the resolved PICK, not the view model's three flags
		/// (<c>IsConusIsolated</c>/<c>IsArmed</c>/<c>SelectedState</c>). Those can't disagree this way: a pair
		/// of settings could persist "a state is isolated" with no state named. The kinds and the state names
		/// share one value space safely because no state is called "None" or "Conus".
		/// Important: "Select to Isolate" (armed, nothing picked) deliberately persists as <c>"None"</c> - arming is a
		/// pending GESTURE ("now click a state"), and relaunching into hover-armed mode with no mask on screen
		/// would read as the app having lost the pick rather than as a mode you left running.
		/// Important: A state NAME rather than an index, for the usual reason (see the PastCast block): the picker's
		/// list is positional and an index would silently name a different place if it ever moved.
		/// </remarks>
		public string MapIsolation
		{
			get => _mapIsolation;
			set => SetProperty(ref _mapIsolation, value);
		}

		private bool _mapControlsStripVisible = true;
		/// <summary>Whether the MapControlsStrip - the notched strip of camera tools straddling the bottom
		/// bar's pull-tab - is showing. Toggled by the bar's "Map" key. Default ON, so the tools it exists to
		/// un-hide are visible on a first run.</summary>
		/// <remarks>
		/// Important: It is NOT the same switch as the bar's own pull-tab. Hiding the bar carries the strip DOWN with
		/// it and leaves it visible; hiding both is deliberately two gestures, this one first.
		/// </remarks>
		public bool MapControlsStripVisible
		{
			get => _mapControlsStripVisible;
			set => SetProperty(ref _mapControlsStripVisible, value);
		}

		// -- Basemap layers (BasemapViewModel: the tools tier's Map key + its layer flyout) -----------------
		// Important: The Map key's HIDE is deliberately NOT here: launching into a blank map would read as broken, so it
		// is session-only. The flyout's choices ARE persisted. (BasemapDim went with the dimmer, 2026-10-01; an old
		// file's key is ignored on load.)

		private List<string> _hiddenBasemapGroups = new();
		/// <summary>The basemap groups the user unticked (<c>Models.BasemapGroups</c> ids); empty = all drawn.</summary>
		/// <remarks>Important: The UNTICKED set, so a group added later defaults to shown. REPLACE the list, never
		/// mutate it - see FavoriteSiteIds. A legacy "roads" entry is expanded by BasemapGroups.Normalize.</remarks>
		public List<string> HiddenBasemapGroups
		{
			get => _hiddenBasemapGroups;
			set => SetProperty(ref _hiddenBasemapGroups, value ?? new());
		}

		// -- Home + favorite radar sites (RadarSiteFavoritesViewModel) ---------------------------------
		// Important: All stored as ICAO ids ("KTLX"), never list positions - the site list is regenerated and an index
		// would silently name a different radar.

		private string _homeSiteId = "";
		/// <summary>The home radar site's ICAO; empty = none set. Pinned at the top of the tools tier's site picker.</summary>
		public string HomeSiteId
		{
			get => _homeSiteId;
			set => SetProperty(ref _homeSiteId, value ?? "");
		}

		private List<string> _favoriteSiteIds = new();
		/// <summary>Favorite radar site ICAOs, in the order they were starred (the flyout's order).</summary>
		/// <remarks>Important: REPLACE the list, never mutate it: auto-save listens to PropertyChanged, which only fires
		/// when a NEW list is assigned - an Add on the existing one would never reach disk.</remarks>
		public List<string> FavoriteSiteIds
		{
			get => _favoriteSiteIds;
			set => SetProperty(ref _favoriteSiteIds, value ?? new());
		}

		private List<double> _recentSiteLoadSeconds = new();
		/// <summary>How long the last NowCast site loads took from click to picture, in seconds, newest last. Times the ring
		/// round a loading site key (<see cref="SiteLoadEstimate"/>). Remembered, not chosen: no Settings row.</summary>
		/// <remarks>Important: REPLACE the list, never mutate it - see FavoriteSiteIds.</remarks>
		public List<double> RecentSiteLoadSeconds
		{
			get => _recentSiteLoadSeconds;
			set => SetProperty(ref _recentSiteLoadSeconds, value ?? new());
		}

		// Only home + favorites show on the map (radar-sites.js `favorites` rule). ONE setting behind TWO switches:
		// Settings -> Radar -> Radar site keys and the site picker's footer. Default off.
		private bool _showOnlyFavoriteSites;
		/// <summary>Show only the home and favorite radar-site keys on the map (the loaded site always shows).</summary>
		public bool ShowOnlyFavoriteSites
		{
			get => _showOnlyFavoriteSites;
			set => SetProperty(ref _showOnlyFavoriteSites, value);
		}

		// -- Overlay order (the temporal panes' draggable layer sections) -----------------------------
		// Important: ONE LIST PER WINDOW, by the user's call: Past and Now never run together, so each keeps its own
		// stack. Top-first Models.LayerOrder ids; EMPTY = the window's own default (its XAML order).
		// Important: REPLACE the list, never mutate it - see FavoriteSiteIds.

		private List<string> _nowCastLayerOrder = new();
		/// <summary>The NowCast window's layer-section order, top first (= top of the map). Important: SHARED with
		/// ForeCast: Now and Fore draw on one map, so ForeCast's ghost rows edit THIS list too (incl. "outlook").</summary>
		public List<string> NowCastLayerOrder
		{
			get => _nowCastLayerOrder;
			set => SetProperty(ref _nowCastLayerOrder, value ?? new());
		}

		private List<string> _pastCastLayerOrder = new();
		/// <summary>The PastCast window's layer-section order, top first (= top of the map).</summary>
		public List<string> PastCastLayerOrder
		{
			get => _pastCastLayerOrder;
			set => SetProperty(ref _pastCastLayerOrder, value ?? new());
		}

		// GHOST ROWS - each window's "show the other mode's layers" checkbox (MapViewModel's GHOST ROWS block).
		// Default OFF (the user's call, 2026-10-01).
		private bool _showForeCastGhostRows;
		/// <summary>The NowCast window's "Show ForeCast ghost rows" box.</summary>
		public bool ShowForeCastGhostRows
		{
			get => _showForeCastGhostRows;
			set => SetProperty(ref _showForeCastGhostRows, value);
		}

		// THE NOWCAST WARNING CARDS (2026-12-11): how far the user dragged the tiles open, and whether they are shut to
		// their title row. Height 0 = nothing saved: the top row alone at full height (the default).
		private double _nowCastWarningCardsHeight;
		/// <summary>The NowCast warning cards' dragged height in px (0 = nothing saved: the top row at full height).</summary>
		public double NowCastWarningCardsHeight
		{
			get => _nowCastWarningCardsHeight;
			set => SetProperty(ref _nowCastWarningCardsHeight, value);
		}

		private string _nowCastWarningCardsOrder = "";
		/// <summary>The NowCast warning cards' order, dragged by the user: their x:Names, comma separated, first first.
		/// Empty = the declared order.</summary>
		public string NowCastWarningCardsOrder
		{
			get => _nowCastWarningCardsOrder;
			set => SetProperty(ref _nowCastWarningCardsOrder, value ?? "");
		}

		private bool _nowCastWarningCardsCollapsed;
		/// <summary>Whether the NowCast warning cards are shut to their title row.</summary>
		public bool NowCastWarningCardsCollapsed
		{
			get => _nowCastWarningCardsCollapsed;
			set => SetProperty(ref _nowCastWarningCardsCollapsed, value);
		}

		// SELECTED DETAILS (2026-12-17), the text of what was clicked on the map: how tall the pane's section is (one height for NowCast
		// and PastCast). The keys AlertDetailsPlace and SelectedDetailsCardSize in an older file (the map card, gone 2026-12-24) are ignored.

		/// <summary>The pane's section before it was ever dragged: a warning's band, its facts and a few lines of its text.</summary>
		public const double SelectedDetailsDefaultHeight = 224;

		// A new key on 2026-12-22, when the section went from "how much of the text" to a plain height: the old
		// SelectedDetailsPaneSize in a settings file is ignored.
		private double _selectedDetailsHeight = SelectedDetailsDefaultHeight;
		/// <summary>The height in px the pane's Selected Details section was left at, without its title row.</summary>
		public double SelectedDetailsHeight
		{
			get => _selectedDetailsHeight;
			set => SetProperty(ref _selectedDetailsHeight, value);
		}

		private bool _selectedDetailsCollapsed;
		/// <summary>Whether the Selected Details section is shut to its title row.</summary>
		public bool SelectedDetailsCollapsed
		{
			get => _selectedDetailsCollapsed;
			set => SetProperty(ref _selectedDetailsCollapsed, value);
		}

		private bool _showNowCastGhostRows;
		/// <summary>The ForeCast window's "Show NowCast ghost rows" box.</summary>
		public bool ShowNowCastGhostRows
		{
			get => _showNowCastGhostRows;
			set => SetProperty(ref _showNowCastGhostRows, value);
		}

		// (HoldPastCastLoads is GONE, 2026-10-10: every PastCast load is held behind the gate, no opt-out. An old
		// settings file's key is simply ignored on load.)

		// NowCast's live poll times itself from the volume's own scan plan (LivePollPlanner, docs/regime-aware-polling.md)
		// instead of a fixed interval. Default ON; off = the fixed interval.
		private bool _regimeAwarePolling = true;
		/// <summary>Time live polls from the scan regime (on) or a fixed interval (off).</summary>
		public bool RegimeAwarePolling
		{
			get => _regimeAwarePolling;
			set => SetProperty(ref _regimeAwarePolling, value);
		}

		// The fixed-time side's interval, seconds (20/30/45/60; anything else reads as 20). Default 30.
		private int _livePollSeconds = 30;
		/// <summary>NowCast's fixed live-poll interval, seconds.</summary>
		public int LivePollSeconds
		{
			get => _livePollSeconds;
			set => SetProperty(ref _livePollSeconds, value);
		}

		// While a site is loaded, hide every other site key (radar-sites.js `focus` rule); click it again to unload.
		// Settings -> Radar -> Radar site keys. Default ON.
		private bool _hideOtherSitesWhileLoaded = true;
		/// <summary>Hide the other radar-site keys while a site is loaded.</summary>
		public bool HideOtherSitesWhileLoaded
		{
			get => _hideOtherSitesWhileLoaded;
			set => SetProperty(ref _hideOtherSitesWhileLoaded, value);
		}

		// Mark the NEXRAD site keys with what each site is seeing. Settings -> Radar -> Site keys. Default ON.
		private bool _showSiteReturns = true;
		/// <summary>Mark the radar sites that have rain, snow, hail or birds in range (NowCast).</summary>
		public bool ShowSiteReturns
		{
			get => _showSiteReturns;
			set => SetProperty(ref _showSiteReturns, value);
		}

		// SITE-REVEAL (experimental bolt-on): only the radar sites within a ring round the cursor show on the map.
		// Settings -> Radar -> Site reveal. Default off.
		private bool _revealSitesNearCursor;
		/// <summary>Show only the radar sites near the cursor (site-reveal.js). Experimental, default off.</summary>
		public bool RevealSitesNearCursor
		{
			get => _revealSitesNearCursor;
			set => SetProperty(ref _revealSitesNearCursor, value);
		}

		// -- Temporal-pane choices (ViewModels/Map/TemporalPanePersistence restores + tracks these) ------
		// Important: NULLABLE ON PURPOSE: null = "never changed", and the view model keeps ITS OWN default. The
		// defaults therefore live in exactly one place (the VM field initialisers), and a settings file from
		// before these existed loads as all-null - no behaviour change until the user touches something.
		// Important: Outlook products are SpcOutlookType NAMES ("Categorical"), "None" for the off option - never a
		// list index: the product lists cascade with the day, so a position names different products.

		private double? _radarOpacity;
		public double? RadarOpacity { get => _radarOpacity; set => SetProperty(ref _radarOpacity, value); }
		private bool? _showRadarLayer;
		public bool? ShowRadarLayer { get => _showRadarLayer; set => SetProperty(ref _showRadarLayer, value); }

		private bool _radarTiltsLinked;
		/// <summary>The Radar menu's chain link: every pane shows the same tilt. Off by default, the tilts are separate.</summary>
		public bool RadarTiltsLinked { get => _radarTiltsLinked; set => SetProperty(ref _radarTiltsLinked, value); }

		private bool? _warningsShowTornado;
		public bool? WarningsShowTornado { get => _warningsShowTornado; set => SetProperty(ref _warningsShowTornado, value); }
		private bool? _warningsShowSevere;
		public bool? WarningsShowSevere { get => _warningsShowSevere; set => SetProperty(ref _warningsShowSevere, value); }
		private bool? _warningsShowFlashFlood;
		public bool? WarningsShowFlashFlood { get => _warningsShowFlashFlood; set => SetProperty(ref _warningsShowFlashFlood, value); }
		private bool? _warningsShowMarine;
		public bool? WarningsShowMarine { get => _warningsShowMarine; set => SetProperty(ref _warningsShowMarine, value); }
		private bool? _warningsShowSnowSquall;
		public bool? WarningsShowSnowSquall { get => _warningsShowSnowSquall; set => SetProperty(ref _warningsShowSnowSquall, value); }
		private double? _warningsOpacity;
		public double? WarningsOpacity { get => _warningsOpacity; set => SetProperty(ref _warningsOpacity, value); }
		private bool? _warningsShowEnded;
		/// <summary>The Warnings section's ENDED list is unfolded (null = folded, the VM's default).</summary>
		public bool? WarningsShowEnded { get => _warningsShowEnded; set => SetProperty(ref _warningsShowEnded, value); }

		private bool? _watchesShowTornado;
		public bool? WatchesShowTornado { get => _watchesShowTornado; set => SetProperty(ref _watchesShowTornado, value); }
		private bool? _watchesShowSevere;
		public bool? WatchesShowSevere { get => _watchesShowSevere; set => SetProperty(ref _watchesShowSevere, value); }
		private bool? _watchesShowFlood;
		public bool? WatchesShowFlood { get => _watchesShowFlood; set => SetProperty(ref _watchesShowFlood, value); }
		private double? _watchesOpacity;
		public double? WatchesOpacity { get => _watchesOpacity; set => SetProperty(ref _watchesOpacity, value); }

		// ONE set for both windows - NowCast and PastCast share StormReportsViewModel.
		private bool? _stormReportsShowTornado;
		public bool? StormReportsShowTornado { get => _stormReportsShowTornado; set => SetProperty(ref _stormReportsShowTornado, value); }
		private bool? _stormReportsShowWind;
		public bool? StormReportsShowWind { get => _stormReportsShowWind; set => SetProperty(ref _stormReportsShowWind, value); }
		private bool? _stormReportsShowHail;
		public bool? StormReportsShowHail { get => _stormReportsShowHail; set => SetProperty(ref _stormReportsShowHail, value); }
		private double? _stormReportsOpacity;
		public double? StormReportsOpacity { get => _stormReportsOpacity; set => SetProperty(ref _stormReportsOpacity, value); }

		private bool? _stormCellsShowTracks;
		public bool? StormCellsShowTracks { get => _stormCellsShowTracks; set => SetProperty(ref _stormCellsShowTracks, value); }
		private bool? _stormCellsShowTvs;
		public bool? StormCellsShowTvs { get => _stormCellsShowTvs; set => SetProperty(ref _stormCellsShowTvs, value); }
		private bool? _stormCellsShowMeso;
		public bool? StormCellsShowMeso { get => _stormCellsShowMeso; set => SetProperty(ref _stormCellsShowMeso, value); }
		private bool? _stormCellsShowHail;
		public bool? StormCellsShowHail { get => _stormCellsShowHail; set => SetProperty(ref _stormCellsShowHail, value); }
		private double? _stormCellsOpacity;
		public double? StormCellsOpacity { get => _stormCellsOpacity; set => SetProperty(ref _stormCellsOpacity, value); }

		// PastCast's own warning/watch sections (separate from the NowCast ones above).
		private bool? _pastWarningsShowTornado;
		public bool? PastWarningsShowTornado { get => _pastWarningsShowTornado; set => SetProperty(ref _pastWarningsShowTornado, value); }
		private bool? _pastWarningsShowSevere;
		public bool? PastWarningsShowSevere { get => _pastWarningsShowSevere; set => SetProperty(ref _pastWarningsShowSevere, value); }
		private bool? _pastWarningsShowFlashFlood;
		public bool? PastWarningsShowFlashFlood { get => _pastWarningsShowFlashFlood; set => SetProperty(ref _pastWarningsShowFlashFlood, value); }
		private bool? _pastWarningsShowMarine;
		public bool? PastWarningsShowMarine { get => _pastWarningsShowMarine; set => SetProperty(ref _pastWarningsShowMarine, value); }
		private double? _pastWarningsOpacity;
		public double? PastWarningsOpacity { get => _pastWarningsOpacity; set => SetProperty(ref _pastWarningsOpacity, value); }
		private bool? _pastWatchesShowTornado;
		public bool? PastWatchesShowTornado { get => _pastWatchesShowTornado; set => SetProperty(ref _pastWatchesShowTornado, value); }
		private bool? _pastWatchesShowSevere;
		public bool? PastWatchesShowSevere { get => _pastWatchesShowSevere; set => SetProperty(ref _pastWatchesShowSevere, value); }
		private bool? _pastWatchesShowFlood;
		public bool? PastWatchesShowFlood { get => _pastWatchesShowFlood; set => SetProperty(ref _pastWatchesShowFlood, value); }
		// Mesoscale discussions (Now + Past share them). Important: Kinds persist as the HIDDEN ids, so a kind added to
		// DiscussionKinds later is shown by default and needs no new setting.
		private List<string>? _discussionsHiddenKinds;
		public List<string>? DiscussionsHiddenKinds { get => _discussionsHiddenKinds; set => SetProperty(ref _discussionsHiddenKinds, value); }
		private double? _discussionsOpacity;
		public double? DiscussionsOpacity { get => _discussionsOpacity; set => SetProperty(ref _discussionsOpacity, value); }

		// Tropical (TropicalViewModel): the products UNTICKED (ids "HU.A"...; null = all shown) + the layer's opacity.
		private List<string>? _tropicalHiddenKinds;
		public List<string>? TropicalHiddenKinds { get => _tropicalHiddenKinds; set => SetProperty(ref _tropicalHiddenKinds, value); }
		private double? _tropicalOpacity;
		public double? TropicalOpacity { get => _tropicalOpacity; set => SetProperty(ref _tropicalOpacity, value); }

		// ForeCast's Short Range section (ShortRangeViewModel): the box, the product (an HrrrFields id), the tracks mode
		// ("hour" | "run") and the layer's opacity. Null = the VM default. The held earlier RUN is not persisted (Latest is).
		private bool? _shortRangeShown;
		public bool? ShortRangeShown { get => _shortRangeShown; set => SetProperty(ref _shortRangeShown, value); }
		private string? _shortRangeProduct;
		public string? ShortRangeProduct { get => _shortRangeProduct; set => SetProperty(ref _shortRangeProduct, value); }
		private string? _shortRangeTracks;
		public string? ShortRangeTracks { get => _shortRangeTracks; set => SetProperty(ref _shortRangeTracks, value); }
		private bool? _shortRangeExtended; // "Extend to f48": the console lists a 48 h run's whole length
		public bool? ShortRangeExtended { get => _shortRangeExtended; set => SetProperty(ref _shortRangeExtended, value); }
		private double? _shortRangeOpacity;
		public double? ShortRangeOpacity { get => _shortRangeOpacity; set => SetProperty(ref _shortRangeOpacity, value); }
		private bool? _shortRangeCompare; // "Compare with radar": radar | HRRR in two panes, the radar console sets the time
		public bool? ShortRangeCompare { get => _shortRangeCompare; set => SetProperty(ref _shortRangeCompare, value); }

		private double? _pastWatchesOpacity;
		public double? PastWatchesOpacity { get => _pastWatchesOpacity; set => SetProperty(ref _pastWatchesOpacity, value); }

		private bool? _damageSurveysShowAreas;
		public bool? DamageSurveysShowAreas { get => _damageSurveysShowAreas; set => SetProperty(ref _damageSurveysShowAreas, value); }
		private bool? _damageSurveysShowTracks;
		public bool? DamageSurveysShowTracks { get => _damageSurveysShowTracks; set => SetProperty(ref _damageSurveysShowTracks, value); }
		private bool? _damageSurveysShowPoints;
		public bool? DamageSurveysShowPoints { get => _damageSurveysShowPoints; set => SetProperty(ref _damageSurveysShowPoints, value); }
		private double? _damageSurveysOpacity;
		public double? DamageSurveysOpacity { get => _damageSurveysOpacity; set => SetProperty(ref _damageSurveysOpacity, value); }

		// PastCast's historical outlook. Cycle: the issuance hour (UTC); null = Auto.
		private int? _pastOutlookDay;
		public int? PastOutlookDay { get => _pastOutlookDay; set => SetProperty(ref _pastOutlookDay, value); }
		private string? _pastOutlookProduct;
		public string? PastOutlookProduct { get => _pastOutlookProduct; set => SetProperty(ref _pastOutlookProduct, value); }
		private int? _pastOutlookCycle;
		public int? PastOutlookCycle { get => _pastOutlookCycle; set => SetProperty(ref _pastOutlookCycle, value); }
		private double? _pastOutlookOpacity;
		public double? PastOutlookOpacity { get => _pastOutlookOpacity; set => SetProperty(ref _pastOutlookOpacity, value); }
		private bool? _pastOutlookShown;
		/// <summary>The section header's show/hide box - separate from the product pick (None = no product).</summary>
		public bool? PastOutlookShown { get => _pastOutlookShown; set => SetProperty(ref _pastOutlookShown, value); }

		// ForeCast's live outlook.
		private int? _foreCastOutlookDay;
		public int? ForeCastOutlookDay { get => _foreCastOutlookDay; set => SetProperty(ref _foreCastOutlookDay, value); }
		private string? _foreCastOutlookProduct;
		public string? ForeCastOutlookProduct { get => _foreCastOutlookProduct; set => SetProperty(ref _foreCastOutlookProduct, value); }
		private double? _foreCastOutlookOpacity;
		public double? ForeCastOutlookOpacity { get => _foreCastOutlookOpacity; set => SetProperty(ref _foreCastOutlookOpacity, value); }
		private bool? _foreCastShowHatching;
		public bool? ForeCastShowHatching { get => _foreCastShowHatching; set => SetProperty(ref _foreCastShowHatching, value); }
		private double? _foreCastHatchOpacity;
		public double? ForeCastHatchOpacity { get => _foreCastHatchOpacity; set => SetProperty(ref _foreCastHatchOpacity, value); }
		private bool? _foreCastOutlookShown;
		public bool? ForeCastOutlookShown { get => _foreCastOutlookShown; set => SetProperty(ref _foreCastOutlookShown, value); }

		// -- Temporal SESSION: which modes were on (MapViewModel "Temporal session") --
		// Important: Restored at MAP-READY (a mode drives the map), before the home-site launch. Modes default OFF
		// (the app has always launched clean), so these are plain bools. A mode's pane comes back with it, as its layout has it.
		private bool _pastCastOn;
		public bool PastCastOn { get => _pastCastOn; set => SetProperty(ref _pastCastOn, value); }
		private bool _nowCastOn;
		public bool NowCastOn { get => _nowCastOn; set => SetProperty(ref _nowCastOn, value); }
		private bool _foreCastOn;
		public bool ForeCastOn { get => _foreCastOn; set => SetProperty(ref _foreCastOn, value); }

		// -- A running mode's pane HIDDEN from the top bar's View menu (MapViewModel "The three temporal panes") --
		// Only means something while the mode runs. This and every setting below that is part of a layout is the one ON SCREEN;
		// TemporalLayouts holds the other mode combos' (2026-12-24).
		private bool _pastCastPaneHidden;
		public bool PastCastPaneHidden { get => _pastCastPaneHidden; set => SetProperty(ref _pastCastPaneHidden, value); }
		private bool _nowCastPaneHidden;
		public bool NowCastPaneHidden { get => _nowCastPaneHidden; set => SetProperty(ref _nowCastPaneHidden, value); }
		private bool _foreCastPaneHidden;
		public bool ForeCastPaneHidden { get => _foreCastPaneHidden; set => SetProperty(ref _foreCastPaneHidden, value); }

		// A temporal pane MINIMIZED to its key column (the collapse tab on its edge). Independent of the mode and of
		// hidden: a minimized pane that shows, shows as keys.
		private bool _pastCastPaneMinimized;
		public bool PastCastPaneMinimized { get => _pastCastPaneMinimized; set => SetProperty(ref _pastCastPaneMinimized, value); }
		private bool _nowCastPaneMinimized;
		public bool NowCastPaneMinimized { get => _nowCastPaneMinimized; set => SetProperty(ref _nowCastPaneMinimized, value); }
		private bool _foreCastPaneMinimized;
		public bool ForeCastPaneMinimized { get => _foreCastPaneMinimized; set => SetProperty(ref _foreCastPaneMinimized, value); }

		// -- The TOP BAR (MainWindow's menu bar) and the floating pane selectors (View -> Pane selectors) --
		private bool _menuBarVisible = true;
		public bool MenuBarVisible { get => _menuBarVisible; set => SetProperty(ref _menuBarVisible, value); }
		private bool _paneSelectorsVisible = true;
		public bool PaneSelectorsVisible { get => _paneSelectorsVisible; set => SetProperty(ref _paneSelectorsVisible, value); }
		// View -> Radar console: the floating radar console over the tools strip (2026-11-03).
		private bool _radarConsoleVisible = true;
		public bool RadarConsoleVisible { get => _radarConsoleVisible; set => SetProperty(ref _radarConsoleVisible, value); }

		// (The per-window pin + lock settings are gone: the temporal panes are in-window overlays, 2026-10-29. An older
		// file's PastWindowOnTop / ...Locked keys are simply ignored on load.)

		private Dictionary<string, bool> _sectionExpanded = new();
		/// <summary>Which temporal-pane sections the user opened or closed, keyed "window/section"
		/// (e.g. "now/warnings"). A key that is absent = the section's XAML default.</summary>
		/// <remarks>Important: REPLACE the dictionary, never mutate it - see FavoriteSiteIds.</remarks>
		public Dictionary<string, bool> SectionExpanded
		{
			get => _sectionExpanded;
			set => SetProperty(ref _sectionExpanded, value ?? new());
		}

		private Dictionary<string, Models.SavedWindowPlacement> _windowPlacements = new();
		/// <summary>Where the user left each separate window, keyed by its WindowManager id (e.g. "settings"). A key that is
		/// absent = the window opens in its default spot.</summary>
		/// <remarks>Important: REPLACE the dictionary, never mutate it - see FavoriteSiteIds.</remarks>
		public Dictionary<string, Models.SavedWindowPlacement> WindowPlacements
		{
			get => _windowPlacements;
			set => SetProperty(ref _windowPlacements, value ?? new());
		}

		private DragDock.DockLayoutState? _dockLayout;
		/// <summary>The DragDock layout: which parts are docked, floating (and where) or hidden (MapViewModel.DockLayout).
		/// Null = nothing saved: every part docked.</summary>
		/// <remarks>Important: REPLACE the value, never mutate it - see FavoriteSiteIds. DockLayout.Save makes a new one.</remarks>
		public DragDock.DockLayoutState? DockLayout
		{
			get => _dockLayout;
			set => SetProperty(ref _dockLayout, value);
		}

		private string _temporalLayoutKey = "";
		/// <summary>Whose layout is on screen: a mode combo (TemporalLayoutKeys). Empty = saved before there was one per combo; the
		/// first combo that runs takes it.</summary>
		public string TemporalLayoutKey { get => _temporalLayoutKey; set => SetProperty(ref _temporalLayoutKey, value ?? ""); }

		private Dictionary<string, Models.TemporalLayout> _temporalLayouts = new();
		/// <summary>The remembered layout of each mode combo the user has been in (MapViewModel.TemporalLayouts.cs). The one on screen
		/// may be stale here: its live values are the settings themselves.</summary>
		/// <remarks>Important: REPLACE the dictionary, never mutate it - see FavoriteSiteIds.</remarks>
		public Dictionary<string, Models.TemporalLayout> TemporalLayouts
		{
			get => _temporalLayouts;
			set => SetProperty(ref _temporalLayouts, value ?? new());
		}

		// -- HATCH SCRUBBER look (Settings -> Radar Console) - its OWN values, not the edge's. Models/Radar/HatchScrubberLook --
		private string _hatchScrubberColor = Models.HatchScrubberLook.Accent;
		/// <summary>A <c>#RRGGBB</c>, or empty = the accent.</summary>
		public string HatchScrubberColor { get => _hatchScrubberColor; set => SetProperty(ref _hatchScrubberColor, value); }

		private double _hatchScrubberSpacing = Models.HatchScrubberLook.DefaultSpacing;
		public double HatchScrubberSpacing { get => _hatchScrubberSpacing; set => SetProperty(ref _hatchScrubberSpacing, value); }

		private double _hatchScrubberWeight = Models.HatchScrubberLook.DefaultWeight;
		public double HatchScrubberWeight { get => _hatchScrubberWeight; set => SetProperty(ref _hatchScrubberWeight, value); }

		private double _hatchScrubberOpacity = Models.HatchScrubberLook.DefaultOpacity;
		/// <summary>The lines' opacity, percent (the frame on screen is always full).</summary>
		public double HatchScrubberOpacity { get => _hatchScrubberOpacity; set => SetProperty(ref _hatchScrubberOpacity, value); }

		// -- Temporal panes' ACTIVITY EXPANDER state (Models.ActivityExpanderStates tokens), one per window --
		private string _nowCastActivity = Models.ActivityExpanderStates.Hidden;
		/// <summary>The NowCast window's activity expander: hidden / min-up / full / min-down.</summary>
		public string NowCastActivity
		{
			get => _nowCastActivity;
			set => SetProperty(ref _nowCastActivity, value);
		}

		private string _pastCastActivity = Models.ActivityExpanderStates.Hidden;
		/// <summary>The PastCast window's activity expander (no activity yet - kept for when it has some).</summary>
		public string PastCastActivity
		{
			get => _pastCastActivity;
			set => SetProperty(ref _pastCastActivity, value);
		}

		private string _foreCastActivity = Models.ActivityExpanderStates.Hidden;
		/// <summary>The ForeCast window's activity expander (no activity yet - kept for when it has some).</summary>
		public string ForeCastActivity
		{
			get => _foreCastActivity;
			set => SetProperty(ref _foreCastActivity, value);
		}

		// -- Live data (Settings -> Live Data; Models.LiveSources, Models.LiveFeedKinds) --
		private string _liveSource = Models.LiveSources.Iem;
		/// <summary>Where live updates come from: a <c>Models.LiveSources</c> token ("iem" default, "nwws", "poll").</summary>
		public string LiveSource
		{
			get => _liveSource;
			set => SetProperty(ref _liveSource, value);
		}

		private string _nwwsUsername = "";
		/// <summary>The NOAA Weather Wire account name. Important: Its PASSWORD lives in Windows Credential Manager
		/// (ICredentialStore), never here.</summary>
		public string NwwsUsername
		{
			get => _nwwsUsername;
			set => SetProperty(ref _nwwsUsername, value ?? "");
		}

		// Each feed's POLLING interval in seconds; null = Models.LiveFeedKinds.DefaultPoll (clamped on read - PollOf).
		private int? _pollWarningsSeconds;
		public int? PollWarningsSeconds { get => _pollWarningsSeconds; set => SetProperty(ref _pollWarningsSeconds, value); }

		private int? _pollDiscussionsSeconds;
		public int? PollDiscussionsSeconds { get => _pollDiscussionsSeconds; set => SetProperty(ref _pollDiscussionsSeconds, value); }

		private int? _pollStormReportsSeconds;
		public int? PollStormReportsSeconds { get => _pollStormReportsSeconds; set => SetProperty(ref _pollStormReportsSeconds, value); }

		private int? _pollWatchesSeconds;
		public int? PollWatchesSeconds { get => _pollWatchesSeconds; set => SetProperty(ref _pollWatchesSeconds, value); }

		private int? _pollTropicalSeconds;
		public int? PollTropicalSeconds { get => _pollTropicalSeconds; set => SetProperty(ref _pollTropicalSeconds, value); }

		private int? _pollStormCellsSeconds;
		public int? PollStormCellsSeconds { get => _pollStormCellsSeconds; set => SetProperty(ref _pollStormCellsSeconds, value); }

		private int? _pollOutlooksSeconds;
		public int? PollOutlooksSeconds { get => _pollOutlooksSeconds; set => SetProperty(ref _pollOutlooksSeconds, value); }

		private int? _pollHrrrSeconds;
		public int? PollHrrrSeconds { get => _pollHrrrSeconds; set => SetProperty(ref _pollHrrrSeconds, value); }

		private int? _pollSiteReturnsSeconds;
		public int? PollSiteReturnsSeconds { get => _pollSiteReturnsSeconds; set => SetProperty(ref _pollSiteReturnsSeconds, value); }

		/// <summary>The stored polling interval for <paramref name="kind"/> (seconds; null = default).</summary>
		public int? PollSecondsOf(Models.LiveFeedKind kind) => kind switch
		{
			Models.LiveFeedKind.Warnings => PollWarningsSeconds,
			Models.LiveFeedKind.Discussions => PollDiscussionsSeconds,
			Models.LiveFeedKind.StormReports => PollStormReportsSeconds,
			Models.LiveFeedKind.Watches => PollWatchesSeconds,
			Models.LiveFeedKind.Tropical => PollTropicalSeconds,
			Models.LiveFeedKind.Outlooks => PollOutlooksSeconds,
			Models.LiveFeedKind.Hrrr => PollHrrrSeconds,
			Models.LiveFeedKind.SiteReturns => PollSiteReturnsSeconds,
			_ => PollStormCellsSeconds,
		};

		/// <summary>Sets the stored polling interval for <paramref name="kind"/> (null = back to the default).</summary>
		public void SetPollSeconds(Models.LiveFeedKind kind, int? seconds)
		{
			switch (kind)
			{
				case Models.LiveFeedKind.Warnings: PollWarningsSeconds = seconds; break;
				case Models.LiveFeedKind.Discussions: PollDiscussionsSeconds = seconds; break;
				case Models.LiveFeedKind.StormReports: PollStormReportsSeconds = seconds; break;
				case Models.LiveFeedKind.Watches: PollWatchesSeconds = seconds; break;
				case Models.LiveFeedKind.Tropical: PollTropicalSeconds = seconds; break;
				case Models.LiveFeedKind.Outlooks: PollOutlooksSeconds = seconds; break;
				case Models.LiveFeedKind.Hrrr: PollHrrrSeconds = seconds; break;
				case Models.LiveFeedKind.SiteReturns: PollSiteReturnsSeconds = seconds; break;
				default: PollStormCellsSeconds = seconds; break;
			}
		}

		// -- Startup (Settings -> Startup) --
		private bool _startupResume = true;
		/// <summary>Open Anvil on the LAST session's modes (default) - else on <see cref="StartupMode"/>.</summary>
		public bool StartupResume
		{
			get => _startupResume;
			set => SetProperty(ref _startupResume, value);
		}

		private string _startupMode = Models.StartupModes.Now;
		/// <summary>The fixed start ("Start in..."), a <c>Models.StartupModes</c> token. Kept while resume is chosen.</summary>
		public string StartupMode
		{
			get => _startupMode;
			set => SetProperty(ref _startupMode, value);
		}

		private bool _loadHomeOnLaunch;
		/// <summary>Start the home site's live loop when the app opens (Settings -> Startup). Default OFF - the
		/// app has always launched with no radar, and that stays the first-run behaviour.</summary>
		public bool LoadHomeOnLaunch
		{
			get => _loadHomeOnLaunch;
			set => SetProperty(ref _loadHomeOnLaunch, value);
		}

		private bool _startInFullScreen;
		/// <summary>Open Anvil in full screen (Settings -> General -> Startup). Default OFF. Full screen itself is still never
		/// saved - this is the one way to start in it (MainWindow.FullScreen.cs).</summary>
		public bool StartInFullScreen
		{
			get => _startInFullScreen;
			set => SetProperty(ref _startInFullScreen, value);
		}

		private bool _askBeforeOpeningLinks = true;
		/// <summary>Ask before a -> link opens the browser (Dialogs/LeaveAnvilDialog). Default ON; its "Don't ask again" box
		/// turns it OFF for every link in Anvil.</summary>
		public bool AskBeforeOpeningLinks
		{
			get => _askBeforeOpeningLinks;
			set => SetProperty(ref _askBeforeOpeningLinks, value);
		}

		private string _distanceUnits = Models.DistanceUnits.Kilometers;
		/// <summary>
		/// The unit every GROUND-DISTANCE readout is shown in - the range ruler's chip and the Inspector's
		/// range - as a <see cref="Models.DistanceUnits"/> token (<c>"km"</c> / <c>"mi"</c> / <c>"nm"</c>).
		/// Set in Settings -> Units -> Distance.
		/// </summary>
		/// <remarks>
		/// Important: A TOKEN STRING, not an enum, for the same reason as <see cref="MonitorMode"/>: an
		/// unrecognized value falls back to kilometres (<c>DistanceUnits.Normalize</c>) instead of failing the
		/// whole settings load. It is also pushed into the map page verbatim, so the two sides format alike.
		/// Important: It does NOT reach heights or wind-profile layer bounds - see the remarks on
		/// <see cref="Models.DistanceUnits"/>.
		/// </remarks>
		public string DistanceUnits
		{
			get => _distanceUnits;
			set => SetProperty(ref _distanceUnits, Models.DistanceUnits.Normalize(value));
		}

		// -- Settings -> Units (Models/Map/UnitChoices tokens; Models/Map/UnitFormat formats with them) --

		private string _clockFormat = Models.UnitChoices.Clock.Default;
		/// <summary>"12h" | "24h". Ignored while <see cref="TimeZoneChoice"/> is "utc" (always 24-hour Z).</summary>
		public string ClockFormat { get => _clockFormat; set => SetProperty(ref _clockFormat, Models.UnitChoices.Clock.Normalize(value)); }

		private string _timeZoneChoice = Models.UnitChoices.Zone.Default;
		/// <summary>"local" | "utc" - the zone every clock time in the app is shown in.</summary>
		public string TimeZoneChoice { get => _timeZoneChoice; set => SetProperty(ref _timeZoneChoice, Models.UnitChoices.Zone.Normalize(value)); }

		private string _speedUnits = Models.UnitChoices.Speed.Default;
		/// <summary>"kt" | "mph" | "kmh" | "ms".</summary>
		public string SpeedUnits { get => _speedUnits; set => SetProperty(ref _speedUnits, Models.UnitChoices.Speed.Normalize(value)); }

		private string _heightUnits = Models.UnitChoices.Height.Default;
		/// <summary>"km" | "kft" | "ft".</summary>
		public string HeightUnits { get => _heightUnits; set => SetProperty(ref _heightUnits, Models.UnitChoices.Height.Normalize(value)); }

		private string _hailUnits = Models.UnitChoices.Hail.Default;
		/// <summary>"in" | "cm".</summary>
		public string HailUnits { get => _hailUnits; set => SetProperty(ref _hailUnits, Models.UnitChoices.Hail.Normalize(value)); }

		private string _dateFormat = Models.UnitChoices.Date.Default;
		/// <summary>"written" | "monthfirst" | "dayfirst" | "iso" - how every calendar date reads.</summary>
		public string DateFormat { get => _dateFormat; set => SetProperty(ref _dateFormat, Models.UnitChoices.Date.Normalize(value)); }

		private string _coordinateFormat = Models.UnitChoices.Coords.Default;
		/// <summary>"decimal" | "dms" - how every latitude / longitude reads.</summary>
		public string CoordinateFormat { get => _coordinateFormat; set => SetProperty(ref _coordinateFormat, Models.UnitChoices.Coords.Normalize(value)); }

		private string _unitSet = Models.UnitChoices.Set.Default;
		/// <summary>
		/// "us" | "metric" | "forecaster" | "custom" (Settings -> General -> Units -> Unit set). A preset FIXES the unit
		/// properties above (written through); "custom" leaves them free. Important: While a preset is chosen, the last CUSTOM picks
		/// live in the <c>Custom...</c> properties below, so choosing Custom again brings them back.
		/// </summary>
		public string UnitSetChoice { get => _unitSet; set => SetProperty(ref _unitSet, Models.UnitChoices.Set.Normalize(value)); }

		// The last CUSTOM unit picks, saved when a preset is chosen (MapViewModel.UnitSetIndex) - only READ on the way back
		// to Custom. Defaults = the shipped defaults.
		private string _customClockFormat = Models.UnitChoices.Clock.Default;
		public string CustomClockFormat { get => _customClockFormat; set => SetProperty(ref _customClockFormat, Models.UnitChoices.Clock.Normalize(value)); }
		private string _customTimeZoneChoice = Models.UnitChoices.Zone.Default;
		public string CustomTimeZoneChoice { get => _customTimeZoneChoice; set => SetProperty(ref _customTimeZoneChoice, Models.UnitChoices.Zone.Normalize(value)); }
		private string _customDistanceUnits = Models.DistanceUnits.Kilometers;
		public string CustomDistanceUnits { get => _customDistanceUnits; set => SetProperty(ref _customDistanceUnits, Models.DistanceUnits.Normalize(value)); }
		private string _customSpeedUnits = Models.UnitChoices.Speed.Default;
		public string CustomSpeedUnits { get => _customSpeedUnits; set => SetProperty(ref _customSpeedUnits, Models.UnitChoices.Speed.Normalize(value)); }
		private string _customHeightUnits = Models.UnitChoices.Height.Default;
		public string CustomHeightUnits { get => _customHeightUnits; set => SetProperty(ref _customHeightUnits, Models.UnitChoices.Height.Normalize(value)); }
		private string _customHailUnits = Models.UnitChoices.Hail.Default;
		public string CustomHailUnits { get => _customHailUnits; set => SetProperty(ref _customHailUnits, Models.UnitChoices.Hail.Normalize(value)); }
		private string _customDateFormat = Models.UnitChoices.Date.Default;
		public string CustomDateFormat { get => _customDateFormat; set => SetProperty(ref _customDateFormat, Models.UnitChoices.Date.Normalize(value)); }
		private string _customCoordinateFormat = Models.UnitChoices.Coords.Default;
		public string CustomCoordinateFormat { get => _customCoordinateFormat; set => SetProperty(ref _customCoordinateFormat, Models.UnitChoices.Coords.Normalize(value)); }

		private string _scopeColor = Models.ScopeColors.ThemeDefault;
		/// <summary>
		/// The colour of the range ring AND the range ruler (one colour, so the ruler reads as part of the
		/// ring it ends on), as a <see cref="Models.ScopeColors"/> token: <c>#RRGGBB</c>, or empty for the
		/// theme's own. Set in Settings -> Radar -> Range ring &amp; ruler.
		/// </summary>
		/// <remarks>Important: Written into the page as a CSS custom-property override, so it only ever holds what
		/// <c>ScopeColors.Normalize</c> lets through. It overrides BOTH themes.</remarks>
		public string ScopeColor
		{
			get => _scopeColor;
			set => SetProperty(ref _scopeColor, Models.ScopeColors.Normalize(value));
		}

		private string _rulerAnchor = Models.RulerAnchors.Site;
		/// <summary>Where the range ruler starts: <c>"Site"</c> (default) or <c>"Location"</c> (the user-location
		/// marker). A <see cref="Models.RulerAnchors"/> token. Important: "Location" with no marker placed is kept as-is -
		/// the page falls back to the site and says so, rather than this forgetting the preference.</summary>
		public string RulerAnchor
		{
			get => _rulerAnchor;
			set => SetProperty(ref _rulerAnchor, Models.RulerAnchors.Normalize(value));
		}

		// -- Range rings (Settings -> Radar Range Ring) -------------------------------------------------
		// Three independent rings around the loaded site. The page sizes the first two from the DISPLAYED
		// frame: where its reflectivity ends (the outline, default on) and where its velocity ends (default
		// on). The third is fixed-spacing distance rings (default off). Important: Hiding the reflectivity ring does
		// NOT move the range ruler: it still ends at the reflectivity reach.

		private bool _showReflectivityRing = true;
		/// <summary>The outline where the displayed frame's reflectivity data ends (the ring the app always had).</summary>
		public bool ShowReflectivityRing
		{
			get => _showReflectivityRing;
			set => SetProperty(ref _showReflectivityRing, value);
		}

		private bool _showVelocityRing = true;
		/// <summary>Where the displayed frame's velocity data ends - past it, no velocity or SRV.</summary>
		public bool ShowVelocityRing
		{
			get => _showVelocityRing;
			set => SetProperty(ref _showVelocityRing, value);
		}

		private bool _showDistanceRings;
		/// <summary>Faint fixed-spacing rings for judging distance, in <see cref="DistanceUnits"/>.</summary>
		public bool ShowDistanceRings
		{
			get => _showDistanceRings;
			set => SetProperty(ref _showDistanceRings, value);
		}

		private int _distanceRingSpacing = Models.RangeRingSpacings.Auto;
		/// <summary>The distance rings' step in the distance unit - a <see cref="Models.RangeRingSpacings"/> value
		/// (0 = Auto).</summary>
		public int DistanceRingSpacing
		{
			get => _distanceRingSpacing;
			set => SetProperty(ref _distanceRingSpacing, Models.RangeRingSpacings.Normalize(value));
		}

		// -- Range ring LOOK (Settings -> Radar Range Ring) ---------------------------------------------
		// Each ring's stroke is ONE record (opacity/width/pattern), replaced whole - see Models.RingStyle. Colours
		// are separate ScopeColors tokens ("" = the theme's colour for that ring); the OUTLINE's colour is
		// ScopeColor above, because the ruler wears it too. Important: Every colour here reaches a MapLibre paint
		// property, so only a ScopeColors.Normalize'd #RRGGBB is stored.

		private Models.RingStyle _outlineRingStyle = Models.RingStyle.OutlineDefault;
		/// <summary>The reflectivity outline's stroke.</summary>
		public Models.RingStyle OutlineRingStyle
		{
			get => _outlineRingStyle;
			set => SetProperty(ref _outlineRingStyle, (value ?? Models.RingStyle.OutlineDefault).Normalized());
		}

		private Models.RingStyle _velocityRingStyle = Models.RingStyle.VelocityDefault;
		/// <summary>The velocity reach ring's stroke.</summary>
		public Models.RingStyle VelocityRingStyle
		{
			get => _velocityRingStyle;
			set => SetProperty(ref _velocityRingStyle, (value ?? Models.RingStyle.VelocityDefault).Normalized());
		}

		private Models.RingStyle _distanceRingStyle = Models.RingStyle.DistanceDefault;
		/// <summary>The distance rings' stroke.</summary>
		public Models.RingStyle DistanceRingStyle
		{
			get => _distanceRingStyle;
			set => SetProperty(ref _distanceRingStyle, (value ?? Models.RingStyle.DistanceDefault).Normalized());
		}

		private string _velocityRingColor = Models.ScopeColors.ThemeDefault;
		/// <summary>The velocity ring's colour; empty = the map theme's <c>--anvil-scope-vel</c>.</summary>
		public string VelocityRingColor
		{
			get => _velocityRingColor;
			set => SetProperty(ref _velocityRingColor, Models.ScopeColors.Normalize(value));
		}

		private string _distanceRingColor = Models.ScopeColors.ThemeDefault;
		/// <summary>The distance rings' colour; empty = the map theme's <c>--anvil-scope-dist</c>.</summary>
		public string DistanceRingColor
		{
			get => _distanceRingColor;
			set => SetProperty(ref _distanceRingColor, Models.ScopeColors.Normalize(value));
		}

		private string _distanceLabelColor = Models.ScopeColors.ThemeDefault;
		/// <summary>The distance labels' colour; empty = whatever colour the distance rings are.</summary>
		public string DistanceLabelColor
		{
			get => _distanceLabelColor;
			set => SetProperty(ref _distanceLabelColor, Models.ScopeColors.Normalize(value));
		}

		private Models.RingLabelStyle _distanceLabelStyle = Models.RingLabelStyle.Default;
		/// <summary>The distance labels' opacity, text size and halo.</summary>
		public Models.RingLabelStyle DistanceLabelStyle
		{
			get => _distanceLabelStyle;
			set => SetProperty(ref _distanceLabelStyle, (value ?? Models.RingLabelStyle.Default).Normalized());
		}

		private double _distanceLabelBearing;
		/// <summary>Where the distance labels sit around the site, degrees clockwise from north (0 = north, the
		/// old fixed spot). Written by dragging the label HANDLE on the map, or by the Settings slider.</summary>
		public double DistanceLabelBearing
		{
			get => _distanceLabelBearing;
			set => SetProperty(ref _distanceLabelBearing, Models.RingLabelBearing.Normalize(value));
		}

		private string _distanceLabelHaloColor = Models.ScopeColors.ThemeDefault;
		/// <summary>The halo behind the distance labels; empty = the theme's dark casing (the ruler's).</summary>
		public string DistanceLabelHaloColor
		{
			get => _distanceLabelHaloColor;
			set => SetProperty(ref _distanceLabelHaloColor, Models.ScopeColors.Normalize(value));
		}

		private double _ringKnobSize = Models.RingKnobSize.Default;
		/// <summary>Size (px) of the knobs that ride the outer ring: the label handle AND the ruler's knob.</summary>
		public double RingKnobSize
		{
			get => _ringKnobSize;
			set => SetProperty(ref _ringKnobSize, Models.RingKnobSize.Normalize(value));
		}

		private bool _showSiteRing = true;
		/// <summary>The simple SITE RING - one plain ring at the data's edge around every loaded site. Important: NOT under
		/// <see cref="RangeRingsVisible"/>: it is the ring that stays when the range-ring set is keyed off (it
		/// yields to the styled reflectivity outline whenever that one draws).</summary>
		public bool ShowSiteRing
		{
			get => _showSiteRing;
			set => SetProperty(ref _showSiteRing, value);
		}

		private bool _rangeRingsVisible = true;
		/// <summary>The MASTER show/hide for every range ring, label and the handle - the tools tier's key beside
		/// the Ruler. Which rings (above) is kept underneath it.</summary>
		public bool RangeRingsVisible
		{
			get => _rangeRingsVisible;
			set => SetProperty(ref _rangeRingsVisible, value);
		}

		private bool _showDistanceLabelHandle = true;
		/// <summary>Whether the map shows the drag handle that swings the distance labels (primary pane only).</summary>
		public bool ShowDistanceLabelHandle
		{
			get => _showDistanceLabelHandle;
			set => SetProperty(ref _showDistanceLabelHandle, value);
		}
	}
}
