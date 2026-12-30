using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Anvil.Models;
using Anvil.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Anvil.ViewModels
{
	/// <summary>Which temporal feature a toggle click refers to (PastCast / NowCast / ForeCast). Identifies
	/// the mode for <see cref="MapViewModel.ToggleTemporalMode"/>, and whose sections, layer order and activity are meant.</summary>
	public enum TemporalMode { Past, Now, Fore }

	/// <summary>Which tab the Settings window shows. Identifies a tab for <see cref="MapViewModel.OpenSettings"/>
	/// and nothing else - the window's own strip holds the display order and the labels. Important: The ordinal IS the
	/// persisted index, so REORDERING these silently moves a saved tab choice; only ever add - and add BEFORE
	/// <c>Dev</c>, which must stay LAST: it exists in every build but is only reachable in Debug (the strip
	/// omits its entry, and the window never loads its body, in Release), so anything after it would leave
	/// Release with a hole in its indices. Inserting before Dev only shifts Dev's own saved index, which a
	/// Debug session shrugs off (it reopens on the tab before it, once).
	/// Important: ONE deliberate exception: <c>RangeRing</c> was inserted after <c>Radar</c> (2026-09-24) because the user
	/// asked for it to sit there. The cost was a one-time shift - a Settings window last closed on Storage or
	/// Window Mode reopened one tab to the left, once. Don't take that as licence to reorder.
	/// Important: A MERGED page keeps its member (its ordinal is still someone's saved index) and is HIDDEN in the rail
	/// (<c>TabEntry.IsHidden</c>); <see cref="MapViewModel.SettingsTabIndex"/> sends it to the page that absorbed it.
	/// <c>Map</c> is shown as "Appearance" (<c>Edges</c> retired into it); <c>Startup</c> is shown as "General" (<c>Units</c> and
	/// <c>WindowMode</c> retired into it) - 2026-11-16. The rail's DISPLAY order is its own (<c>TabEntry.PageIndex</c>).</summary>
	public enum SettingsTab { Map, Radar, RangeRing, Storage, WindowMode, RadarConsole, Startup, LiveData, Basemap, Units, Edges, About }

	/// <summary>
	/// View model for the NON-radar map concerns: selectable basemap styles + current selection,
	/// the SPC outlook day/product selection + overlay opacity, SPC watches, the outlook info/times,
	/// and map markers + user location. The radar subsystem lives in <see cref="Radar"/>
	/// (<see cref="RadarViewModel"/>). Drives the map through <see cref="IMapService"/>.
	/// </summary>
	public sealed partial class MapViewModel : ObservableObject
	{
		private readonly IMapService _mapService;
		private readonly ILogger<MapViewModel> _startupLog; // the "Map-ready startup" timing line
		private readonly IStyleProvider _styleProvider;
		private readonly IRegionProvider _regionProvider;
		private readonly ISettingsService _settingsService;
		private readonly ILocationService _locationService;
		private readonly IPlaceSearchService _placeSearchService;

		// Readiness guard: the map page must have reported 'mapReady' before style /
		// outlook commands can succeed. The view calls OnMapsReadyAsync() once the map
		// loads; until then a style change is stored and the overlay is deferred.
		private bool _isMapReady;

		private MapStyle? _selectedStyle;

		// The region the main map is framed on (CONUS).
		private MapRegion? _mainRegion;


		public MapViewModel(IMapService mapService, IStyleProvider styleProvider, IThemeService theme, IRegionProvider regionProvider, ISpcOutlookService spcOutlookService, ISpcWatchService watchService, IWarningService warningService, IStormReportService stormReportService, IDamageSurveyService damageSurveyService, IStormCellService stormCellService, IPastAlertService pastAlertService, IMesoDiscussionService discussionService, ITropicalService tropicalService, IRadarSiteProvider radarSiteProvider, ILevel2RadarService radarService, ILocationService locationService, IPlaceSearchService placeSearchService, ISavedEventLibrary savedEventLibrary, IDispatcher dispatcher, ISettingsService settingsService, ILoggerFactory loggerFactory, SiteUsageStore siteUsageStore, IRadarNwsStatusService radarNwsStatusService, IRadarUptimeService uptimeService, IRadarMessageHistoryService messageHistoryService, IRadarScanPatternService scanPatternService, NonStandardVcpLog nonStandardVcps, StormMotionService? stormMotion, LoopLoadLog? loopLoadLog = null, LivePollTimingLog? livePollTimingLog = null, LiveFeedHub? liveFeed = null, BasemapSetupViewModel? basemapSetup = null, IHrrrService? hrrrService = null, IStorageService? storageService = null, ISiteReturnsService? siteReturnsService = null)
		{
			_mapService = mapService;
			_startupLog = loggerFactory.CreateLogger<MapViewModel>();
			_styleProvider = styleProvider;
			_regionProvider = regionProvider;
			_settingsService = settingsService;
			_locationService = locationService;
			_placeSearchService = placeSearchService;

			// DragDock: every section, and where it is. Loaded BEFORE the items are added, so each starts where it was left without
			// counting as a change; every change after that is saved at once (a crash loses nothing). Unavailable until its mode runs
			// (SetSectionsAvailable).
			DockLayout = new DragDock.DockLayout { Snaps = SectionSnaps };
			DockLayout.Load(settingsService.Settings.DockLayout);
			WarningCardsDock = AddSection(WarningCardsDockId, "Warning Cards", TemporalMode.Now);
			WarningCardsDock.Compact = WarningCardsCompact;
			WarningCardsDock.Snaps = WarningCardsSnaps;
			NowCastSelectedDetailsDock = AddSection(NowCastSelectedDetailsDockId, "Selected Details", TemporalMode.Now);
			NowCastSelectedDetailsDock.Compact = SelectedDetailsCompact;
			NowCastSelectedDetailsDock.Snaps = SelectedDetailsSnaps;
			NowCastLayersDock = AddSection(NowCastLayersDockId, "Layers", TemporalMode.Now);
			NowCastLayersDock.Compact = LayersCompact;
			NowCastLayersDock.Snaps = NowCastLayersSnaps;
			NowCastActivityDock = AddSection(NowCastActivityDockId, "Activity", TemporalMode.Now);
			NowCastActivityDock.Compact = ActivityCompact;
			NowCastActivityDock.Snaps = NowCastActivitySnaps;
			PastCastCastingDock = AddSection(PastCastCastingDockId, "Casting", TemporalMode.Past);
			PastCastCastingDock.Compact = CastingCompact;
			PastCastCastingDock.Snaps = CastingSnaps;
			PastCastSelectedDetailsDock = AddSection(PastCastSelectedDetailsDockId, "Selected Details", TemporalMode.Past);
			PastCastSelectedDetailsDock.Compact = SelectedDetailsCompact;
			PastCastSelectedDetailsDock.Snaps = SelectedDetailsSnaps;
			PastCastLayersDock = AddSection(PastCastLayersDockId, "Layers", TemporalMode.Past);
			PastCastLayersDock.Compact = LayersCompact;
			PastCastLayersDock.Snaps = PastCastLayersSnaps;
			PastCastActivityDock = AddSection(PastCastActivityDockId, "Activity", TemporalMode.Past);
			PastCastActivityDock.Compact = ActivityCompact;
			PastCastActivityDock.Snaps = PastCastActivitySnaps;
			ForeCastLayersDock = AddSection(ForeCastLayersDockId, "Layers", TemporalMode.Fore);
			ForeCastLayersDock.Compact = LayersCompact;
			ForeCastLayersDock.Snaps = ForeCastLayersSnaps;
			ForeCastActivityDock = AddSection(ForeCastActivityDockId, "Activity", TemporalMode.Fore);
			ForeCastActivityDock.Compact = ActivityCompact;
			ForeCastActivityDock.Snaps = ForeCastActivitySnaps;
			RadarConsoleDock = DockLayout.Add(RadarConsoleDockId, "Radar Console", this);
			RadarConsoleDock.IsAvailable = false;
			RadarConsoleDock.Compact = RadarConsoleCompact;
			RadarConsoleDock.Snaps = RadarConsoleSnaps;
			ProductsAndTiltsDock = DockLayout.Add(ProductsAndTiltsDockId, "Products and Tilts", this);
			ProductsAndTiltsDock.IsAvailable = false;
			ProductsAndTiltsDock.Compact = ProductsAndTiltsCompact;
			ProductsAndTiltsDock.Snaps = ProductsAndTiltsSnaps;
			MapToolsDock = DockLayout.Add(MapToolsDockId, "Map Tools", this);
			MapToolsDock.Compact = MapToolsCompact;
			MapToolsDock.Snaps = MapToolsSnaps;
			MapDock = DockLayout.AddBackground(MapDockId, "Map", this);
			MapDock.Least = new DragDock.DockLeast(120, 100);
			DockLayout.Tree.SetDefault(DefaultSections());
			CreateTemporalLayouts(); // one arrangement of these per mode combo
			DockLayout.Changed += (_, _) => OnDockLayoutChanged();
			DockLayout.Tree.Changed += (_, _) => OnDockLayoutChanged();
			DockLayout.Floats.Changed += (_, _) => OnDockLayoutChanged();
			DockLayout.Arranged += (_, _) => OnDockLayoutChanged();

			// Built before IsSettingsWindowOpen can fire (its setter refreshes the cache readout on open).
			// Settings -> Storage. Only the DI app sweeps weather data + logs at launch - a test passes no storage
			// service, and must never trim the real %LocalAppData% folders.
			Storage = new StorageSettingsViewModel(radarService, settingsService, storageService ?? new StorageService(radarService));
			if (storageService is not null) Storage.SweepAtLaunch();
			// Settings -> Basemap. The app's DI singleton, so the map setup window shown before launch is the same
			// instance; tests get their own.
			BasemapSetup = basemapSetup ?? new BasemapSetupViewModel(settingsService, radarSiteProvider);
			// The basemap source is set from several places (this tab, Settings -> Basemap, the map setup window) -
			// follow the SETTINGS, so every one of them is drawn live.
			_settingsService.Settings.PropertyChanged += OnBasemapSettingChanged;

			// Restore the last Settings tab. Assigned through the PROPERTY so the clamp runs - a persisted
			// index can name a tab this build does not have (a Debug session quitting on the dev tab).
			SettingsTabIndex = settingsService.Settings.SettingsTabIndex;

			// Each subsystem lives in its own view model (progressively split out of this class);
			// the transport-bar section controls bind slices of them.
			Radar = new RadarViewModel(mapService, radarSiteProvider, radarService, settingsService, radarNwsStatusService, stormMotion, stormCellService);
			Activity = new BarActivityViewModel();
			Activity.WatchSiteCheck(Radar);
			Activity.WatchLiveFrame(Radar);
			Activity.WatchSiteLoad(Radar);
			// ONE live-feed hub schedules every NowCast feed and ForeCast's outlooks (Settings -> Live Data). Tests get one
			// that never starts.
			LiveFeed = liveFeed ?? new LiveFeedHub(settingsService, null, null, loggerFactory.CreateLogger<LiveFeedHub>());
			LiveData = new LiveDataViewModel(LiveFeed, settingsService.Settings, dispatcher);
			SiteReturns = new SiteReturnsViewModel(mapService, siteReturnsService, Radar, settingsService.Settings, dispatcher,
				loggerFactory.CreateLogger<SiteReturnsViewModel>(), LiveFeed.Channel(LiveFeedKind.SiteReturns));
			Outlook = new OutlookViewModel(mapService, spcOutlookService, dispatcher, loggerFactory.CreateLogger<OutlookViewModel>(), LiveFeed.Channel(LiveFeedKind.Outlooks));
			PastOutlook = new PastOutlookViewModel(mapService, spcOutlookService, Radar);
			Watches = new WatchesViewModel(mapService, watchService, dispatcher, loggerFactory.CreateLogger<WatchesViewModel>(), LiveFeed.Channel(LiveFeedKind.Watches));
			Warnings = new WarningsViewModel(mapService, warningService, dispatcher, loggerFactory.CreateLogger<WarningsViewModel>(), LiveFeed.Channel(LiveFeedKind.Warnings), pastAlertService);
			// What PastCast has loaded: the radar's window, or a Reports only range of days. The five layers that can
			// cover a range read it; radar, storm cells and the past outlook still follow the radar alone.
			PastCast = new PastCastSpan(Radar);
			StormReports = new StormReportsViewModel(mapService, stormReportService, Radar, dispatcher, loggerFactory.CreateLogger<StormReportsViewModel>(), LiveFeed.Channel(LiveFeedKind.StormReports), span: PastCast);
			DamageSurveys = new DamageSurveysViewModel(mapService, damageSurveyService, Radar, loggerFactory.CreateLogger<DamageSurveysViewModel>(), span: PastCast);
			StormCells = new StormCellsViewModel(mapService, stormCellService, Radar, dispatcher, loggerFactory.CreateLogger<StormCellsViewModel>(), LiveFeed.Channel(LiveFeedKind.StormCells));
			PastAlerts = new PastAlertsViewModel(mapService, pastAlertService, Radar, loggerFactory.CreateLogger<PastAlertsViewModel>(), span: PastCast);
			Discussions = new MesoDiscussionsViewModel(mapService, discussionService, Radar, dispatcher, loggerFactory.CreateLogger<MesoDiscussionsViewModel>(), LiveFeed.Channel(LiveFeedKind.Discussions), span: PastCast);
			// A map click, a section row or the section's button -> the Mesoscale Discussions window.
			Discussions.ReaderRequested += (_, _) => IsMesoDiscussionOpen = true;
			Tropical = new TropicalViewModel(mapService, tropicalService, Radar, dispatcher, loggerFactory.CreateLogger<TropicalViewModel>(), LiveFeed.Channel(LiveFeedKind.Tropical), span: PastCast);
			// Future radar draws in RADAR'S reflectivity colours, so its legend is radar's ramp (the page pushes the table at load).
			var reflectivityOption = Radar.RadarProductOptions.First(o => o.Id == "reflectivity");
			ShortRange = new ShortRangeViewModel(mapService, hrrrService, dispatcher, loggerFactory.CreateLogger<ShortRangeViewModel>(),
				() => reflectivityOption.Ramp, LiveFeed.Channel(LiveFeedKind.Hrrr));
			reflectivityOption.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(RadarProductOption.Ramp)) ShortRange.RefreshLegend(); };
			Markers = new MarkersViewModel(mapService, locationService);
			PlaceSearch = new PlaceSearchViewModel(placeSearchService, Markers);
			// SEARCH STATUS HIDDEN (2026-10-16, the user's call): activity now shows in the NowCast window's Activity section, and a
			// search isn't NowCast work. The source stays (BarActivityViewModel.WatchPlaceSearch) - re-add this line to show it.
			// Activity.WatchPlaceSearch(PlaceSearch);
			// Each mode's ACTIVITY SECTION - that mode's work only. NowCast: the radar's live poll + site check and
			// its six live feeds and the site returns' check (in the window's layer order, re-sorted when it changes); ForeCast: the SPC outlooks; Past: none yet.
			// Now + Fore both end on the live source line (LiveData).
			NowCastActivity = new TemporalActivityViewModel(Activity,
				new[] { Warnings.Status, Watches.Status, StormReports.Status, StormCells.Status, Tropical.Status, Discussions.Status },
				LiveData);
			// PastCast: what the LOADED EVENT downloaded - one LAYER, RESULT, SOURCE row per layer (each VM's PastStatus),
			// the radar's read off the loop holding gate (PastRadarLoadRow), in PastCast's own layer order.
			var pastRadar = new PastLayerStatus(LayerOrder.Radar, "Radar", "NEXRAD (AWS)");
			PastCastActivity = new TemporalActivityViewModel(null, Array.Empty<FeedStatus>(),
				pastLayers: new[]
				{
					pastRadar, StormCells.PastStatus, StormReports.PastStatus, DamageSurveys.PastStatus,
					PastAlerts.WarningsStatus, PastAlerts.WatchesStatus, Tropical.PastStatus, Discussions.PastStatus,
					PastOutlook.PastStatus,
				});
			_pastRadarRow = PastRadarLoadRow.Attach(Radar, pastRadar, PastCastActivity);
			PastCastActivity.ApplyLayerOrder(LayerOrderFor(TemporalMode.Past));
			ForeCastActivity = new TemporalActivityViewModel(null, new[] { Outlook.Status },
				LiveData);
			// The HRRR's row only while Short Range is ticked; Fore shares Now's layer order (GHOST ROWS), so it sorts by it.
			ShortRange.PropertyChanged += (_, e) =>
			{
				if (e.PropertyName != nameof(ShortRangeViewModel.IsShown)) return;
				ForeCastActivity.SetFeedShown(ShortRange.Status, ShortRange.IsShown);
				ForeCastActivity.ApplyLayerOrder(LayerOrderFor(TemporalMode.Now));
			};
			// The site returns' row only while its switch is on (Settings, Radar, Site keys).
			NowCastActivity.SetFeedShown(SiteReturns.Status, SiteReturns.IsShown);
			SiteReturns.PropertyChanged += (_, e) =>
			{
				if (e.PropertyName == nameof(SiteReturnsViewModel.IsShown)) NowCastActivity.SetFeedShown(SiteReturns.Status, SiteReturns.IsShown);
			};
			NowCastActivity.ApplyLayerOrder(LayerOrderFor(TemporalMode.Now));
			LayerOrderChanged += (_, mode) =>
			{
				if (mode == TemporalMode.Now) NowCastActivity.ApplyLayerOrder(LayerOrderFor(TemporalMode.Now));
				if (mode == TemporalMode.Now) ForeCastActivity.ApplyLayerOrder(LayerOrderFor(TemporalMode.Now));
				if (mode == TemporalMode.Past) PastCastActivity.ApplyLayerOrder(LayerOrderFor(TemporalMode.Past));
			};
			SiteFavorites = new RadarSiteFavoritesViewModel(Radar, settingsService, mapService);
			PaneKeys = new RadarPaneKeysViewModel(Radar, ShortRange);
			ProductsAndTilts = new ProductsAndTiltsViewModel(Radar, ShortRange, PaneKeys);
			LoopKeys = new RadarLoopKeysViewModel(Radar, ShortRange);
			// The home site loads at launch ONLY into a NowCast start: its live loop ARMS NowCast (the HasRadarLoop rule below),
			// so loading it into Map only / ForeCast only / a resumed session without NowCast brought NowCast + its pane up
			// against the user's start (docs/bugs.md S33). And a restored model field owns the map: the loop would untick it.
			SiteFavorites.HoldLaunchLoad = () => !_isNowCast || ShortRange.IsDrawing;
			SiteUsage = new SiteUsageTracker(Radar, siteUsageStore);
			Storage.AttachSiteUsage(SiteUsage.ClearAll);
			Storage.AttachMaps(BasemapSetup.MapFilePaths, () => BasemapSetup.SaveFolder); // the Maps row = the Map card's files
			// The PastCast load-time log (one line per load). Optional so tests that don't care can omit it.
			if (loopLoadLog is not null) LoadTimes = new LoopLoadRecorder(Radar, loopLoadLog);
			// The live-poll timing log (one line per new live frame / volume change): proof regime-aware polling holds. Every build.
			if (livePollTimingLog is not null)
			{
				LivePollTiming = new LivePollTimingRecorder(Radar, livePollTimingLog);
				LivePollTiming.FrameTimed += (_, r) => Activity.NoteLastFrame(r); // the idle "Last frame: ..." line
			}
			RadarNws = new RadarNwsStatusViewModel(radarNwsStatusService,
				() => Radar.RadarSiteRows.Select(r => (r.Id, r.Site.Class == RadarSiteClass.Tdwr)));
			var siteHistory = new RadarSiteHistoryViewModel(uptimeService, messageHistoryService, scanPatternService,
				nonStandardVcps, () => Radar.RadarSiteRows.Select(r => r.Site).ToList(), dispatcher);
			RadarAtlas = new RadarAtlasViewModel(Radar, Markers, radarService, SiteFavorites, SiteUsage, RadarNws, siteHistory);
			SavedEvents = new SavedEventsViewModel(savedEventLibrary, Radar, mapService, PlaceSearch);
			Casting = new PastCastCastingViewModel(Radar, PastCast, SavedEvents);
			StateIso = new StateIsolationViewModel(mapService, settingsService);
			Basemap = new BasemapViewModel(mapService, settingsService);

			// Settings -> Units: the formatter every readout goes through (UnitFormat) starts on the saved choices.
			UnitFormat.Apply(UnitsFromSettings());

			// Every temporal-pane choice (ticks, opacities, outlook pickers) comes back from settings and is
			// saved as it changes. Before map-ready on purpose - see the class remarks.
			TemporalPanePersistence.Attach(settingsService.Settings, Radar, Warnings, Watches, StormReports,
				DamageSurveys, PastOutlook, Outlook, StormCells, PastAlerts, Discussions);
			TemporalPanePersistence.AttachTropical(settingsService.Settings, Tropical);
			TemporalPanePersistence.AttachShortRange(settingsService.Settings, ShortRange);
			// The row follows the RESTORED box (the handler above only sees changes).
			ForeCastActivity.SetFeedShown(ShortRange.Status, ShortRange.IsShown);
			ShortRange.DrawingChanged += (_, _) => OnModelDrawingChanged();
			ShortRange.CompareChanged += (_, _) => OnModelDrawingChanged();
			// Compare with radar: the model follows radar's DISPLAYED frame, and its hint needs to know a site is loaded.
			ShortRange.HasRadarSite = Radar.HasRadarLoop;
			Radar.PropertyChanged += (_, e) =>
			{
				switch (e.PropertyName)
				{
					case nameof(RadarViewModel.DisplayedFrameTimeUtc):
						ShortRange.RadarFrameTime = Radar.DisplayedFrameTimeUtc;
						break;
					case nameof(RadarViewModel.HasRadarLoop):
						ShortRange.HasRadarSite = Radar.HasRadarLoop;
						break;
					case nameof(RadarViewModel.PaneLayout):
						OnPaneLayoutWhileComparing();
						break;
				}
			};

			// The temporal SESSION: modes + open panes restore at map-ready. See that region.
			PropertyChanged += (_, e) => SaveTemporalSession(e.PropertyName);

			// The loading screen hides the docked sections while it's up - see "Loading screen" below.
			Radar.PropertyChanged += (_, e) =>
			{
				if (e.PropertyName == nameof(RadarViewModel.AreControlsLocked)) OnLoadingScreenChanged(Radar.AreControlsLocked);
			};

			// The range ruler can measure FROM the user-location marker, which Markers owns and Radar does not
			// know about - so the coordinator hands the point across. Placed, dragged, re-located or removed:
			// all of them end here. (HasUserLocationMarker covers add/remove/relocate; UserLocationMarker a drag.)
			Markers.PropertyChanged += (_, e) =>
			{
				if (e.PropertyName is nameof(MarkersViewModel.HasUserLocationMarker) or nameof(MarkersViewModel.UserLocationMarker))
				{
					var u = Markers.UserLocationMarker;
					Radar.SetRulerLocation(u?.Latitude, u?.Longitude);
				}
			};

			// The Past/Now/Fore toggles PROJECT subsystem state (see the Temporal toggles region), so keep
			// them honest: re-raise them whenever the radar mode/loop or the outlook overlay changes,
			// including changes NOT driven by the toggles (e.g. clicking an on-map radar site marker starts a
			// live loop, which should light NowCast).
			// Important: These paths all end at OnTemporalModesChanged, which HIDES the pane of a mode that has just
			// stopped. A pane configures a RUNNING mode - it shows exactly while its mode runs.
			Radar.PropertyChanged += (_, e) =>
			{
				if (e.PropertyName == nameof(RadarViewModel.IsPastEventMode))
				{
					OnPropertyChanged(nameof(IsPastCast));
					ClearDetails(); // a live warning is not PastCast's, nor the other way round
					// Entering replay takes the radar layer - disarm the (mutually exclusive) live toggle.
					if (Radar.IsPastEventMode && _isNowCast) { _isNowCast = false; OnPropertyChanged(nameof(IsNowCast)); }
					// NB: a replay used to FORCE ShowRadarLayer on, because only NowCast had the show/hide box.
					// PastCast has its own now, and the choice is persisted - forcing it would overwrite it.
					// The map has ONE outlook layer: hand it to the historical (PastOutlook) overlay in past
					// mode and back to the live outlook otherwise. Entering clears the live outlook (showing
					// today's forecast over historical radar would be wrong); PastOutlook then drives it.
					if (Radar.IsPastEventMode && Outlook.IsOutlookVisible) { Outlook.IsOutlookVisible = false; }
					// The live "now" overlays (watch boxes + storm-based warnings) are CURRENT-conditions data,
					// so they must not hang over a historical replay. Entering replay disarmed NowCast above,
					// and OnTemporalModesChanged below gates them off - their ticks are left alone.
					PastOutlook.OnPastModeChanged(Radar.IsPastEventMode);
					OnTemporalModesChanged();
				}
				else if (e.PropertyName == nameof(RadarViewModel.HasLoadedReplayWindow))
				{
					ClearDetailsOfAnotherTimeframe();
				}
				else if (e.PropertyName == nameof(RadarViewModel.HasRadarLoop))
				{
					// A live loop starting (e.g. an on-map site-marker click) arms NowCast so it reflects reality.
					// Important: This path writes the FIELD (bypassing the setter's model-field rule below); the NowCast PANE still
					// comes with the mode (OnTemporalModesChanged) - it follows its mode, as its layout has it.
					if (Radar.HasRadarLoop && !Radar.IsPastEventMode && !_isNowCast)
					{
						// Live radar wins over a drawing model field (NowCast <-> MODEL): untick it, and don't bring NowCast
						// "back" afterwards - it is already here.
						if (ShortRange.IsDrawing && !ShortRange.IsCompareActive) { _resumeNowCastAfterModel = false; ShortRange.IsShown = false; }
						_isNowCast = true;
						OnPropertyChanged(nameof(IsNowCast));
						OnTemporalModesChanged();
					}
				}
			};
			// The Radar Console and the Products and Tilts sections. Hooked after the mode handler above, so a new mode's layout is there before they show.
			Radar.PropertyChanged += (_, e) =>
			{
				if (e.PropertyName is nameof(RadarViewModel.HasRadarLoop) or nameof(RadarViewModel.IsPastEventMode)) { RefreshRadarSections(); }
			};
			ShortRange.PropertyChanged += (_, e) =>
			{
				if (e.PropertyName is nameof(ShortRangeViewModel.IsModelConsoleShown) or nameof(ShortRangeViewModel.IsDrawing)) { RefreshRadarSections(); }
			};
			RefreshRadarSections();
			Outlook.PropertyChanged += (_, e) =>
			{
				if (e.PropertyName == nameof(OutlookViewModel.IsOutlookVisible))
				{
					OnPropertyChanged(nameof(IsForeCast));
					OnTemporalModesChanged();
				}
				else if (e.PropertyName is nameof(OutlookViewModel.CardHeadline) or nameof(OutlookViewModel.OutlookNarrativeText))
				{
					RaiseOutlookDiscussion();
				}
			};
			PastOutlook.PropertyChanged += (_, e) =>
			{
				if (e.PropertyName is nameof(PastOutlookViewModel.CardHeadline) or nameof(PastOutlookViewModel.NarrativeText))
				{
					RaiseOutlookDiscussion();
				}
			};

			AvailableStyles = _styleProvider.GetStyles();

			// The app's visual identity lives in Services/Theme (ThemeService): the choice, the drawn theme, Windows'
			// light or dark and the backdrop. This VM only keeps the BASEMAP in step with the drawn theme.
			Theme = theme;
			Theme.DrawnThemeChanged += OnDrawnThemeChanged;

			// Assign the backing field directly (not the setter) so the default selection does NOT trigger a
			// map command during construction. The page loads this style via its URL, so there is nothing to
			// re-apply.
			// Important: The basemap is the THEME's choice unless you picked another one (Settings -> Appearance -> Basemap) -
			// that pick is PERSISTED (AppSettings.BasemapStyleId, the user's call 2026-11-16; it used to be session-only).
			// "" or an id no bundled style has = follow the theme. Picking a theme resets it to that theme's basemap.
			_selectedStyle = AvailableStyles.FirstOrDefault(s => s.Id == settingsService.Settings.BasemapStyleId)
				?? AvailableStyles.FirstOrDefault(s => s.Id == Theme.DrawnTheme?.MapStyleId)
				?? AvailableStyles.FirstOrDefault();

			// The Map flyout greys the rows the loaded basemap has nothing for. Every style change raises
			// SelectedStyle (a theme switch included - its setter raises it by name), so one subscription covers both.
			Basemap.SetStyle(_selectedStyle);
			PropertyChanged += (_, e) =>
			{
				if (e.PropertyName == nameof(SelectedStyle)) { Basemap.SetStyle(_selectedStyle); }
			};

			// The main map is framed on CONUS.
			var regions = _regionProvider.GetRegions();
			_mainRegion = regions.FirstOrDefault(r => r.Id == "conus") ?? regions.FirstOrDefault();
		}

		/// <summary>The radar subsystem view model (sites, loop, live frame, past-event, card,
		/// color scale, inspector). The transport-bar section controls bind to this.</summary>
		public RadarViewModel Radar { get; }

		/// <summary>The radar's live work (the live poll, the site check) - NowCast's Activity section shows it, through
		/// <see cref="NowCastActivity"/>. Fed by the subsystems; see <see cref="BarActivityViewModel"/>.</summary>
		public BarActivityViewModel Activity { get; }

		/// <summary>The live-update hub: the ONE source picked in Settings -> Live Data, and every NowCast feed's schedule.
		/// <c>MainWindow</c> starts it before the feeds' loops.</summary>
		public LiveFeedHub LiveFeed { get; }

		/// <summary>Settings -> Live Data, and the NowCast Activity section's source line.</summary>
		public LiveDataViewModel LiveData { get; }

		/// <summary>NATIVE-MAP (bolt-on, dev switch): MapLibre or NativeMaps draws the main map. Settings -> Dev -> Map engine.</summary>
		public MapEngineViewModel MapEngine { get; } = new();

		/// <summary>Settings -> Basemap, and the map setup window shown before launch (<see cref="BasemapSetupViewModel"/>).</summary>
		public BasemapSetupViewModel BasemapSetup { get; }

		/// <summary>Each mode's Activity section (<c>TemporalPanes/TemporalPane...Activity</c>, a view per mode).</summary>
		public TemporalActivityViewModel NowCastActivity { get; }
		public TemporalActivityViewModel PastCastActivity { get; }

		// Keeps the radar row's gate listeners rooted for the app's life (the gate lives as long as Radar).
		private readonly PastRadarLoadRow _pastRadarRow;
		public TemporalActivityViewModel ForeCastActivity { get; }

		/// <summary>The Activity section of <paramref name="mode"/>'s window.</summary>
		public TemporalActivityViewModel ActivityFor(TemporalMode mode) => mode switch
		{
			TemporalMode.Past => PastCastActivity,
			TemporalMode.Fore => ForeCastActivity,
			_ => NowCastActivity,
		};

		/// <summary>The SPC outlook subsystem view model (day/product selection, info card,
		/// next-update progress, background refresh).</summary>
		public OutlookViewModel Outlook { get; }

		/// <summary>The historical SPC outlook overlay for PastCast (day 1-3 product for the replay date,
		/// from the IEM archive). Shares the map's single outlook layer with <see cref="Outlook"/>; this VM
		/// owns it in past mode (see the IsPastEventMode handler above).</summary>
		public PastOutlookViewModel PastOutlook { get; }

		/// <summary>The SPC watch-box subsystem view model (Tornado / Severe Thunderstorm Watches -
		/// current-conditions alerts surfaced under NowCast, with their own toggle + refresh loop).</summary>
		public WatchesViewModel Watches { get; }

		/// <summary>The storm-based warning subsystem view model (active Tornado / Severe Thunderstorm
		/// Warnings - the modern forecaster-drawn polygons - surfaced under NowCast with their own toggle
		/// + faster refresh loop; sits above the watch boxes on the map).</summary>
		public WarningsViewModel Warnings { get; }

		/// <summary>The SPC storm-reports verification overlay VM (Tornado / Wind / Hail dots for the active
		/// convective day - the replay day in PastCast, today in NowCast - with per-type toggles). Its own
		/// map overlay (top of the stack); surfaced in both the Past and Now windows.</summary>
		public StormReportsViewModel StormReports { get; }

		/// <summary>The NWS damage-survey overlay VM (DAT tornado polygons / tracks / points for the LOADED
		/// replay window). PastCast only; drawn just under the storm-report dots.</summary>
		public DamageSurveysViewModel DamageSurveys { get; }

		/// <summary>The radar's storm-cell attributes (tracks, TVS, mesocyclones, hail) for the loaded site,
		/// following the displayed frame. Both the Now and Past windows.</summary>
		public StormCellsViewModel StormCells { get; }

		/// <summary>The marks on the site keys: which NEXRAD sites have something to look at.</summary>
		public SiteReturnsViewModel SiteReturns { get; }

		/// <summary>PastCast's warnings + watches, as in effect at the displayed frame of the loaded replay
		/// (IEM VTEC archive). Its own layers - never the live ones.</summary>
		public PastAlertsViewModel PastAlerts { get; }

		/// <summary>SPC mesoscale + WPC precipitation discussions: areas on the map, a list and a reader. Now
		/// and Past (Past follows the scrubber).</summary>
		public MesoDiscussionsViewModel Discussions { get; }

		/// <summary>Tropical-cyclone watches + warnings (hurricane, tropical storm, storm surge, extreme wind) as zones
		/// in the NWS's colours. Now (live) and Past (the loaded window, following the scrubber).</summary>
		public TropicalViewModel Tropical { get; }

		/// <summary>ForeCast's Short Range section: the HRRR's future radar / updraft helicity tracks on the map. While it
		/// draws, NowCast is off (the NowCast <-> MODEL rule below).</summary>
		public ShortRangeViewModel ShortRange { get; }

		/// <summary>The map markers + user-location subsystem view model (locate action + marker editor).</summary>
		public MarkersViewModel Markers { get; }

		/// <summary>The map-tools tier's place search (gazetteer suggestions, online fallback, fly-to + pin).</summary>
		public PlaceSearchViewModel PlaceSearch { get; }

		/// <summary>The Radar Atlas subsystem view model (searchable/filterable browser over the
		/// whole radar network + per-site detail). Opened by the "Atlas" key on the bar.</summary>
		public RadarAtlasViewModel RadarAtlas { get; }

		/// <summary>Per-site usage (loads + the site-hours clock) behind the Atlas's "Your use" strip. MainWindow
		/// pushes minimize/restore into it (<see cref="SiteUsageTracker.SetMinimized"/>).</summary>
		public SiteUsageTracker SiteUsage { get; }

		/// <summary>Writes each PastCast load's timings to the load-time log; null when no log was injected (tests).</summary>
		public LoopLoadRecorder? LoadTimes { get; }

		/// <summary>Writes the live-poll timing log (docs/regime-aware-polling.md); null when no log was injected (tests).</summary>
		public LivePollTimingRecorder? LivePollTiming { get; }

		/// <summary>The NWS's own account of every radar (state, alarms, outage messages) behind the Atlas's NWS
		/// STATUS section. Checked once at map-ready, then on the section's Re-check (5-min cooldown).</summary>
		public RadarNwsStatusViewModel RadarNws { get; }

		/// <summary>The home radar site + favorite sites (the tools tier's site picker, the Atlas's pinned
		/// sections, load-home-on-launch).</summary>
		public RadarSiteFavoritesViewModel SiteFavorites { get; }

		/// <summary>Product and tilt by key, and the pane those keys act on (the Radar menu shows it).</summary>
		public RadarPaneKeysViewModel PaneKeys { get; }

		/// <summary>The Products and Tilts section, and the panes' names on the map.</summary>
		public ProductsAndTiltsViewModel ProductsAndTilts { get; }

		/// <summary>Play / stop and frame steps by key, on whichever console is showing.</summary>
		public RadarLoopKeysViewModel LoopKeys { get; }

		/// <summary>PastCast's saved events - the curated built-ins plus the user's own, each a set of radar
		/// legs that fill the Timeframe pickers and select a site (see SavedEventsViewModel).</summary>
		public SavedEventsViewModel SavedEvents { get; }

		/// <summary>State Isolation mode (hover-to-highlight + click-to-isolate a single US state, masking
		/// everything else). An app-wide mode toggled by the "Isolate" button on the top bar; a building
		/// block for the planned stream mode.</summary>
		public StateIsolationViewModel StateIso { get; }

		/// <summary>What of the basemap draws: the tools tier's Map key (hide it all) + its layer flyout and
		/// dimmer. Overlays are untouched.</summary>
		public BasemapViewModel Basemap { get; }

		/// <summary>The App Settings "Storage" section VM (radar cache size readout + Clear + the persisted
		/// size cap). The settings service's first real consumer.</summary>
		public StorageSettingsViewModel Storage { get; }

		// (Every panel window used to carry a title-bar PIN and LOCK, each with an Is...OnTop / Is...Locked flag here.
		// Both were removed 2026-11-19, the user's call: panels are ordinary windows now - always OWNED by the main
		// window (above Anvil only), movable, resizable, maximizable. See WindowManager's header.)


		// ===== Temporal toggles (Past / Now / Fore) - INDEPENDENT, deselectable ==========================
		// The three toggles are independent on/off switches, each a PROJECTION of its subsystem's real
		// state (no duplicated flag that could desync): IsPastCast <-> Radar replay mode, IsNowCast <-> a live
		// radar loop being shown, IsForeCast <-> the SPC outlook overlay. Setting a toggle drives its
		// subsystem; the Radar/Outlook PropertyChanged subscriptions (in the ctor) re-raise the toggles
		// when that state changes from anywhere (e.g. clicking an on-map site marker lights NowCast).
		// PAST is exclusive with EVERYTHING (a historical replay can't share the map with live radar OR the
		// live forecast): entering Past clears Now + Fore, and turning Now or Fore on exits Past. NOW and FORE
		// may be up TOGETHER (live radar under the live outlook). So: Past alone, or Now and/or Fore. Turning
		// one on clears whatever it excludes - see the IsPastCast/IsNowCast/IsForeCast setters + the ctor
		// Radar/Outlook subscriptions. With ALL THREE OFF the map is a blank basemap (the "cleared" state - click the active
		// toggle to reach it). ALL THREE START OFF - nothing is armed at launch (a clean map).
		//
		// Important: A TOGGLE ONLY TOGGLES ITS MODE (2026-10-28): the bar keys are plain on/off keys, and a
		// mode's SECTIONS simply follow it - there while it runs, gone when it stops, back as the combo's layout left them (hidden
		// ones stay hidden until the View menu shows them). HISTORY, do not undo: the keys once meant "turn on" when unlit and
		// "flip my window" when lit (state you could not see); then the panels were tabs of one window; then each key was SPLIT
		// into a mode square + a window side car; then each mode had one pane (until 2026-12-24).

		/// <summary>PastCast (historical replay). Projection of <see cref="RadarViewModel.IsPastEventMode"/>:
		/// on enters replay (clearing any live loop), off exits replay to a blank basemap. Turning it on
		/// takes the radar layer from NowCast. Re-raised via the Radar subscription.</summary>
		public bool IsPastCast
		{
			get => Radar.IsPastEventMode;
			set
			{
				if (value == Radar.IsPastEventMode) { return; }
				Radar.IsPastEventMode = value; // both directions clear the layer (enter = arm replay, leave = blank)
				if (value) { ReleaseLaunchHold(TemporalMode.Past); } // its pane follows the mode (OnTemporalModesChanged)
			}
		}

		// NowCast is an ARMED toggle (a stored flag), NOT a pure projection: "live radar mode is on." Unlike
		// PastCast (Radar.IsPastEventMode) and ForeCast (Outlook.IsOutlookVisible) - both genuine persistent
		// states - "live mode" has no subsystem flag (it's just "not replay", the default), so a projection
		// off loop-existence would snap back + DISABLE the cog whenever no site is loaded. Storing it lets
		// the toggle/cog stay on with a blank-but-armed radar. Default OFF (nothing is armed at launch - a
		// clean map); clicking a site marker starts a live loop, which arms it via the Radar subscription
		// (that path writes this FIELD directly, bypassing the setter; the Now pane still follows, via OnTemporalModesChanged).
		// Entering replay disarms it. Set as a field initializer so construction issues no map command.
		private bool _isNowCast;

		/// <summary>NowCast (live radar). On = live mode armed (leaves replay; a site is then picked by
		/// clicking its on-map marker); off = clears the live loop to a blank basemap. Mutually exclusive
		/// with PastCast (the radar layer is live OR replaying).</summary>
		public bool IsNowCast
		{
			get => _isNowCast;
			set
			{
				if (!SetProperty(ref _isNowCast, value)) { return; }
				if (value)
				{
					if (Radar.IsPastEventMode) { Radar.IsPastEventMode = false; } // leave replay for live mode
					// NowCast <-> MODEL: turning live radar on unticks a drawing model field (see that region) - unless the two
					// are being COMPARED, which is the one time they draw together.
					if (ShortRange.IsDrawing && !ShortRange.IsCompareActive) { _resumeNowCastAfterModel = false; ShortRange.IsShown = false; }
					ReleaseLaunchHold(TemporalMode.Now); // its pane follows the mode (OnTemporalModesChanged, below)
				}
				else if (!Radar.IsPastEventMode)
				{
					// Turning NowCast off ENDS a comparison (the user's call) - the model keeps drawing on its own.
					// (Not at shutdown: modes switching off then are not a user choice - see Temporal SESSION.)
					if (ShortRange.IsCompareActive && !_shuttingDown) { ShortRange.IsComparing = false; }
					Radar.SelectedRadarOption = Radar.RadarOptions[0]; // "None" -> clear the live loop to a blank basemap
				}
				// NowCast is the one mode with no subsystem flag behind it (see the field note above), so this
				// setter is the only place its change surfaces - the other two are re-raised from their
				// subsystem subscriptions, which call this for us.
				OnTemporalModesChanged();
			}
		}

		/// <summary>ForeCast (SPC outlook overlay). Independent projection of
		/// <see cref="OutlookViewModel.IsOutlookVisible"/> - stacks on live or replay radar. Re-raised via
		/// the Outlook subscription.</summary>
		public bool IsForeCast
		{
			get => Outlook.IsOutlookVisible;
			set
			{
				if (value == Outlook.IsOutlookVisible) { return; }
				// Fore excludes Past (both directions): entering Past already clears Fore (Radar subscription);
				// turning Fore on must likewise exit replay, so Past + Fore are never up together. (Now + Fore
				// DO coexist - no exclusion between them.) Mirrors how arming NowCast leaves replay.
				if (value && Radar.IsPastEventMode) { Radar.IsPastEventMode = false; }
				Outlook.IsOutlookVisible = value;
				if (value) { ReleaseLaunchHold(TemporalMode.Fore); } // its pane follows the mode (OnTemporalModesChanged)
			}
		}

		// ===== NowCast <-> MODEL (the user's rule, 2026-10-21) ===========================================
		// A forecast-model field (ForeCast -> Short Range) and live radar never draw together: the HRRR's future radar is
		// drawn in radar's own colours, and the two on one map would be read as one. So:
		//   - the field starts drawing (box ticked while ForeCast runs) -> NowCast turns OFF, remembering the site;
		//   - it stops (box unticked, or ForeCast off) -> NowCast comes BACK on that site - unless PastCast now runs;
		//   - in between NowCast is PAUSED (IsNowCastPaused): its sections keep their place, dimmed (2026-12-24, the user's call);
		//   - NowCast turned on while the field draws (the key, or a site marker click) -> the box is unticked, and that
		//     is the end of it (nothing to bring back).
		// Important: COMPARE WITH RADAR is the one exception (the user's call, 2026-10-21): while ShortRange.IsCompareActive the two
		// DO draw together - radar in pane 0, the model in pane 1 (two across, the layout before it put back after), and
		// radar's console sets the time. Turning compare on brings NowCast back (on the remembered site); turning it off
		// while the field still draws applies the rule above again. Turning NowCast off, or picking another pane
		// layout, ENDS the comparison.
		private bool _resumeNowCastAfterModel;
		private RadarOption? _nowCastSiteBeforeModel;
		private PaneLayout? _layoutBeforeCompare;
		private bool _applyingCompareLayout;

		private void OnModelDrawingChanged()
		{
			ApplyCompareLayout();
			if (ShortRange.IsCompareActive)
			{
				_resumeNowCastAfterModel = false;
				if (_isNowCast || IsPastCast) { return; }
				var back = _nowCastSiteBeforeModel;
				_nowCastSiteBeforeModel = null;
				IsNowCast = true;
				if (back?.Site is not null) { Radar.SelectedRadarOption = back; }
				return;
			}
			if (ShortRange.IsDrawing)
			{
				if (!_isNowCast) { return; }
				_nowCastSiteBeforeModel = Radar.SelectedRadarOption;
				_resumeNowCastAfterModel = true;
				IsNowCast = false;
				return;
			}
			if (!_resumeNowCastAfterModel) { return; }
			_resumeNowCastAfterModel = false;
			if (_shuttingDown || IsPastCast) { return; }
			var site = _nowCastSiteBeforeModel;
			_nowCastSiteBeforeModel = null;
			IsNowCast = true;
			if (site?.Site is not null) { Radar.SelectedRadarOption = site; }
		}

		// Comparing -> two across (remembering the layout before); not comparing -> that layout back.
		private void ApplyCompareLayout()
		{
			_applyingCompareLayout = true;
			try
			{
				if (ShortRange.IsCompareActive)
				{
					_layoutBeforeCompare ??= Radar.PaneLayout;
					Radar.PaneLayout = PaneLayout.TwoAcross;
				}
				else if (_layoutBeforeCompare is { } before)
				{
					_layoutBeforeCompare = null;
					Radar.PaneLayout = before;
				}
			}
			finally { _applyingCompareLayout = false; }
		}

		// The user picked another layout mid-comparison: that ends it (the model pane would be gone), keeping their pick.
		private void OnPaneLayoutWhileComparing()
		{
			if (_applyingCompareLayout || !ShortRange.IsCompareActive || Radar.PaneLayout == PaneLayout.TwoAcross) { return; }
			_layoutBeforeCompare = null;
			ShortRange.IsComparing = false;
		}

		/// <summary>Handles a click on a temporal bar key: it TOGGLES THAT MODE, and nothing else. Unlit -> on;
		/// lit -> off. The mode's pane follows on its own - see the Important: note at the top of this region.</summary>
		/// <remarks>
		/// The lit state is bound OneWay to the mode PROJECTION, and a ToggleButton has already flipped its own
		/// IsChecked by the time this runs - so if a subsystem declines the change (nothing to project onto),
		/// the binding would not push back and the key would be left lying. The re-raise at the end re-asserts
		/// it either way; it is cheap, and it is the same trap TabStrip and the pane-layout key documented.
		/// </remarks>
		public void ToggleTemporalMode(TemporalMode which)
		{
			switch (which)
			{
				case TemporalMode.Past: IsPastCast = !IsPastCast; break;
				case TemporalMode.Now: IsNowCast = !IsNowCast; break;
				case TemporalMode.Fore: IsForeCast = !IsForeCast; break;
			}

			OnPropertyChanged(which switch
			{
				TemporalMode.Past => nameof(IsPastCast),
				TemporalMode.Now => nameof(IsNowCast),
				TemporalMode.Fore => nameof(IsForeCast),
				_ => string.Empty,
			});
		}

		// ===== A mode's SECTIONS =========================================================================
		// Each mode has sections (SectionsOf), and they come and go WITH IT: DragDock puts them where that mode combo's layout has
		// them (MapViewModel.TemporalLayouts.cs), docked round the map or floating. One the user hid stays hidden until View brings
		// it back. There are no panes any more (2026-12-24, the user's call): a side is only what is docked there.
		// Two things hold sections back for a while, and neither changes the layout:
		//   - the LAUNCH order: restored modes' sections come up one mode at a time (LAUNCH WINDOWS below);
		//   - the LOOP HOLDING GATE: the docked ones step aside while a PastCast loop loads (Loading screen below).

		private bool _areSectionsShown = true;

		/// <summary>False while the PastCast loading screen is up and the map is the background: the docked sections step aside
		/// (DockHost.AreSectionsShown).</summary>
		public bool AreSectionsShown { get => _areSectionsShown; private set => SetProperty(ref _areSectionsShown, value); }

		/// <summary>Whether any section of <paramref name="which"/> mode is docked and on screen.</summary>
		internal bool HasSectionsOnScreen(TemporalMode which) => AreSectionsShown && SectionsOf(which).Any(s => s.IsAvailable && s.IsDocked);

		// ===== TOP BAR (MainWindow's menu bar) =====
		/// <summary>The top menu bar is showing (its centred tab hides it). Persisted.</summary>
		public bool IsMenuBarVisible
		{
			get => _settingsService.Settings.MenuBarVisible;
			set
			{
				if (_settingsService.Settings.MenuBarVisible == value) { return; }
				_settingsService.Settings.MenuBarVisible = value;
				OnPropertyChanged();
			}
		}

		/// <summary>View -> Pane names: the small name tag on each map pane. Persisted (under its old name).</summary>
		public bool ArePaneSelectorsVisible
		{
			get => _settingsService.Settings.PaneSelectorsVisible;
			set
			{
				if (_settingsService.Settings.PaneSelectorsVisible == value) { return; }
				_settingsService.Settings.PaneSelectorsVisible = value;
				OnPropertyChanged();
			}
		}

		/// <summary>
		/// Keep the sections and every mode-gated layer honest about which modes are running. Called from every place a
		/// mode can change: the Radar subscriptions (Past + the marker-click arming of Now), the Outlook subscription
		/// (Fore) and the <see cref="IsNowCast"/> setter.
		/// </summary>
		private void OnTemporalModesChanged()
		{
			// The sections and the layout follow the modes. Here, not in the IsNowCast setter, because replay and a marker click
			// change NowCast through the field. The session restore picks its layout itself, once, before its modes come on.
			SetSectionsAvailable(leavingOnly: true);
			if (!_restoringSession) { SwitchTemporalLayout(CurrentLayoutKey); }
			SetSectionsAvailable(leavingOnly: false);
			foreach (var section in SectionsOf(TemporalMode.Now)) { section.IsEnabled = !IsNowCastPaused; }
			OnPropertyChanged(nameof(IsNowCastPaused));
			OnPropertyChanged(nameof(CanResetTemporalLayout));
			RefreshSelectedDetailsOnScreen(); // the other mode's section may be hidden where this one's is not
			// The discussion window reads the outlook of whichever outlook mode runs; with neither, it has none.
			if (!IsPastCast && !IsForeCast) { IsOutlookDiscussionOpen = false; }
			// The MD window reads the discussions of Now or Past; with neither, the list is cleared.
			if (!IsPastCast && !IsNowCast) { IsMesoDiscussionOpen = false; }
			RaiseOutlookDiscussion();
			// A ghost row shows only while its mode runs.
			OnPropertyChanged(nameof(AreForeCastGhostsShown));
			OnPropertyChanged(nameof(AreNowCastGhostsShown));

			// Important: THE OVERLAY TICKS MEAN "SHOW WHILE THE MODE RUNS", so the mode is the draw gate. Everything
			// starts ticked and the map still launches clean, because no mode is on yet. Watches + warnings
			// are NowCast's; storm reports appear in BOTH the Now and Past windows, so either mode draws them.
			Watches.IsModeActive = IsNowCast;
			Warnings.IsModeActive = IsNowCast;
			SiteReturns.IsModeActive = IsNowCast;
			StormReports.IsModeActive = IsNowCast || IsPastCast;
			DamageSurveys.IsModeActive = IsPastCast;
			StormCells.IsModeActive = IsNowCast || IsPastCast;
			PastAlerts.IsModeActive = IsPastCast;
			Discussions.IsModeActive = IsNowCast || IsPastCast;
			Tropical.IsModeActive = IsNowCast || IsPastCast;
			ShortRange.IsModeActive = IsForeCast; // may turn NowCast off (NowCast <-> MODEL) - last, after the gates above

			PushOverlayOrder(); // Past and Now keep separate stacks, so a mode change can swap which one draws
		}

		// ===== Overlay ORDER (the layer lists' draggable layers) ===========================
		// The user drags a window's layer sections into any order and the map follows, top of the list on
		// top. Important: Each window keeps its OWN order (AppSettings.NowCastLayerOrder / PastCastLayerOrder), and
		// the map draws the one for the mode that owns the overlays: PastCast while it runs, NowCast
		// otherwise. Important: ForeCast has NO list of its own: its outlook lives in NowCast's (one map), placed by
		// either window through the GHOST ROWS below. No lock on radar, by the user's call: any layer may go anywhere.

		/// <summary>A window's saved layer order, top first. Empty = that window's XAML default (Past).
		/// Important: NOW and FORE share ONE order (one map), and it comes back COMPLETED (<see cref="LayerOrder.Complete"/>):
		/// a layer the save never named - the outlook, in a save from before ghost rows - appears where the map
		/// already draws it, not at the bottom of the window.</summary>
		public IReadOnlyList<string> LayerOrderFor(TemporalMode mode) =>
			mode == TemporalMode.Past
				? _settingsService.Settings.PastCastLayerOrder
				: LayerOrder.Complete(_settingsService.Settings.NowCastLayerOrder);

		/// <summary>Called by a window when its layer sections are re-ordered (drag or Alt+Arrow): persists
		/// the order and, if that window's mode is the one drawing, re-stacks the map. Now and Fore both write
		/// the shared Now order; <see cref="LayerOrderChanged"/> tells the other window to follow.</summary>
		public void SetLayerOrder(TemporalMode mode, IEnumerable<string> topFirst)
		{
			var ids = LayerOrder.Normalize(topFirst);
			var shared = mode == TemporalMode.Past ? TemporalMode.Past : TemporalMode.Now;
			if (shared == TemporalMode.Past) { _settingsService.Settings.PastCastLayerOrder = ids; }
			else { _settingsService.Settings.NowCastLayerOrder = ids; }
			HasReorderedLayers = true;
			PushOverlayOrder();
			LayerOrderChanged?.Invoke(this, shared);
		}

		private bool _hasReorderedLayers;

		/// <summary>The user has re-ordered a layer list (any pane, drag or Alt+Arrow) SINCE LAUNCH. Never saved: each
		/// restart begins false. Hides the panes' layer hint (TemporalPaneLayerHint; the user's rule, 2026-12-14).</summary>
		public bool HasReorderedLayers
		{
			get => _hasReorderedLayers;
			private set => SetProperty(ref _hasReorderedLayers, value);
		}

		/// <summary>A saved order changed - <see cref="TemporalMode.Past"/>, or <see cref="TemporalMode.Now"/> for the
		/// shared Now + Fore order. The NowCast and ForeCast bodies re-apply it, so a drag in one moves the other.</summary>
		public event EventHandler<TemporalMode>? LayerOrderChanged;

		// ===== GHOST ROWS (NowCast <-> ForeCast) ===========================================================
		// Now and Fore coexist on ONE map, so their layers share one stack - but each window only listed its own,
		// leaving the outlook's place among NowCast's layers unreachable. A window's "Show ... ghost rows" box adds
		// the OTHER mode's layers as dimmed, drag-only rows. Shown only while that other mode RUNS (nothing of it
		// is on the map otherwise); the boxes persist, default off. (The user's design, 2026-10-01.)

		/// <summary>The NowCast window's "Show ForeCast ghost rows" box. Persisted.</summary>
		public bool ShowForeCastGhostRows
		{
			get => _settingsService.Settings.ShowForeCastGhostRows;
			set
			{
				if (_settingsService.Settings.ShowForeCastGhostRows == value) { return; }
				_settingsService.Settings.ShowForeCastGhostRows = value;
				OnPropertyChanged();
				OnPropertyChanged(nameof(AreForeCastGhostsShown));
			}
		}

		/// <summary>The ForeCast window's "Show NowCast ghost rows" box. Persisted.</summary>
		public bool ShowNowCastGhostRows
		{
			get => _settingsService.Settings.ShowNowCastGhostRows;
			set
			{
				if (_settingsService.Settings.ShowNowCastGhostRows == value) { return; }
				_settingsService.Settings.ShowNowCastGhostRows = value;
				OnPropertyChanged();
				OnPropertyChanged(nameof(AreNowCastGhostsShown));
			}
		}

		// -- DRAGDOCK: the sections (DragDock/DragDock.Core) --

		// Important: every id is SAVED in the layouts and names its templates (Anvil.App Controls/DockItemTemplates.xaml, "DockItem"
		// + id): never rename one.
		public const string WarningCardsDockId = "WarningCards";
		public const string NowCastSelectedDetailsDockId = "NowCastSelectedDetails";
		public const string NowCastLayersDockId = "NowCastLayers";
		public const string NowCastActivityDockId = "NowCastActivity";
		public const string PastCastCastingDockId = "PastCastCasting";
		public const string PastCastSelectedDetailsDockId = "PastCastSelectedDetails";
		public const string PastCastLayersDockId = "PastCastLayers";
		public const string PastCastActivityDockId = "PastCastActivity";
		public const string ForeCastLayersDockId = "ForeCastLayers";
		public const string ForeCastActivityDockId = "ForeCastActivity";
		public const string RadarConsoleDockId = "RadarConsole";
		public const string ProductsAndTiltsDockId = "ProductsAndTilts";
		public const string MapToolsDockId = "MapTools";
		public const string MapDockId = "Map";

		/// <summary>Every section, and where each is. Saved in AppSettings.DockLayout on every change; MainWindow's DockHost shows the
		/// docked ones and DragDock's floating windows the rest.</summary>
		public DragDock.DockLayout DockLayout { get; }

		/// <summary>NowCast's warning cards.</summary>
		public DragDock.DockItem WarningCardsDock { get; }

		/// <summary>NowCast's Selected Details. PastCast's is a section of its own, named after its mode; the two never show together.</summary>
		public DragDock.DockItem NowCastSelectedDetailsDock { get; }

		/// <summary>NowCast's layer list. Hiding a list hides no layer on the map.</summary>
		public DragDock.DockItem NowCastLayersDock { get; }

		/// <summary>What Anvil is working on for NowCast.</summary>
		public DragDock.DockItem NowCastActivityDock { get; }

		/// <summary>What PastCast plays, and where to pick it.</summary>
		public DragDock.DockItem PastCastCastingDock { get; }

		/// <summary>PastCast's Selected Details.</summary>
		public DragDock.DockItem PastCastSelectedDetailsDock { get; }

		/// <summary>PastCast's layer list.</summary>
		public DragDock.DockItem PastCastLayersDock { get; }

		/// <summary>What the loaded event downloaded.</summary>
		public DragDock.DockItem PastCastActivityDock { get; }

		/// <summary>ForeCast's layer list.</summary>
		public DragDock.DockItem ForeCastLayersDock { get; }

		/// <summary>What Anvil is working on for ForeCast.</summary>
		public DragDock.DockItem ForeCastActivityDock { get; }

		/// <summary>The clock, the scrubber and the transport of what plays: radar, or a ForeCast model's run. ONE section for every
		/// mode (2026-12-27), so it is in every combo's layout, and its group follows what it plays.</summary>
		public DragDock.DockItem RadarConsoleDock { get; }

		/// <summary>Each map pane's product and tilt (2026-12-28). One section for every mode, like the radar console.</summary>
		public DragDock.DockItem ProductsAndTiltsDock { get; }

		/// <summary>The map's tools (MapControlsStrip; 2026-12-28, a tab at the map's foot before). Always there, in every mode and
		/// with none, so it has no group.</summary>
		public DragDock.DockItem MapToolsDock { get; }

		/// <summary>THE MAP AS A SECTION (2026-12-29, the user's call), or as the background behind the others. Its IsVisible is the switch:
		/// on = a section, docked anywhere, off = the background. It is DragDock's background item, so it never floats or hides, and it
		/// has no template: the map view stays in MainWindow, which moves it to where the section is.</summary>
		public DragDock.DockItem MapDock { get; }

		// NO SITE, NO CONSOLE (the user's call, 2026-11-04): the radar sections step aside unless a radar site is picked or a model plays.
		private void RefreshRadarSections()
		{
			var playsModel = ShortRange.IsModelConsoleShown;
			RadarConsoleDock.Group = ProductsAndTiltsDock.Group = TemporalLayoutKeys.Name(
				playsModel ? TemporalMode.Fore : Radar.IsPastEventMode ? TemporalMode.Past : TemporalMode.Now);
			RadarConsoleDock.IsAvailable = playsModel || Radar.HasRadarLoop;
			ProductsAndTiltsDock.IsAvailable = ShortRange.IsDrawing || Radar.HasRadarLoop;
		}

		private DragDock.DockItem AddSection(string id, string title, TemporalMode mode)
		{
			var section = DockLayout.Add(id, title, this, TemporalLayoutKeys.Name(mode));
			section.IsAvailable = false;
			return section;
		}

		// Where everything goes until the user moves it, and what "Reset this layout" goes back to: NowCast's and PastCast's sections
		// share the left side (they never run together), ForeCast's are on the right, each side a fifth of the window. Products and
		// Tilts is on top of the left side. The map is the background, with the map tools and the radar console side by side under it
		// (canvas options 10A, 13A and 20A), as low as they get, two strips: their share is less than that in any window. So is each
		// mode's Activity at the foot of its side (21A, 25A).
		// Each number is a part's share of what it sits in.
		private static DragDock.DockNodeState DefaultSections()
		{
			static DragDock.DockNodeState Section(double share, string id) => DragDock.DockNodeState.Tabs(share, id);
			return DragDock.DockNodeState.Row(
				DragDock.DockNodeState.Column(0.2,
					Section(0.34, ProductsAndTiltsDockId),
					Section(0.24, WarningCardsDockId),
					Section(0.24, NowCastSelectedDetailsDockId),
					Section(0.44, NowCastLayersDockId),
					Section(0.01, NowCastActivityDockId),
					Section(0.2, PastCastCastingDockId),
					Section(0.24, PastCastSelectedDetailsDockId),
					Section(0.48, PastCastLayersDockId),
					Section(0.01, PastCastActivityDockId)),
				DragDock.DockNodeState.Column(0.6,
					DragDock.DockNodeState.Background(0.99, MapDockId),
					DragDock.DockNodeState.Row(0.01,
						Section(0.4, MapToolsDockId),
						Section(0.6, RadarConsoleDockId))),
				DragDock.DockNodeState.Column(0.2,
					Section(0.99, ForeCastLayersDockId),
					Section(0.01, ForeCastActivityDockId)));
		}

		// The sizes a section takes hold at while it is resized (Ctrl held = none). Widths and heights are parts of the window;
		// 0.2 is the width a side starts at.
		private static DragDock.DockSnaps SectionSnaps { get; } = new()
		{
			Widths = [DragDock.DockSize.Part(0.2), DragDock.DockSize.Part(0.25), DragDock.DockSize.Part(1.0 / 3), DragDock.DockSize.Part(0.5)],
			Heights = [DragDock.DockSize.Part(0.25), DragDock.DockSize.Part(1.0 / 3), DragDock.DockSize.Part(0.5), DragDock.DockSize.Part(2.0 / 3)],
		};

		// A section just high enough for its view to be this high, under its title row.
		private static DragDock.DockSize Around(double viewHeight) => DragDock.DockSize.Px(DragDock.DockViewSize.SectionHeightFor(viewHeight));

		// The radar console gets as low as Map Tools (RadarConsoleLayout), a strip under 70 high, but is never a column (0): the user's
		// call, 2026-12-28. 640 by 46 = all of it but the scan line on one line in a window of its own.
		private static DragDock.DockCompact RadarConsoleCompact { get; } = new(Thickness: 40, TitleFromHeight: 70, TitleFromWidth: 0, ViewWidth: 640, ViewHeight: 46);

		// Its own sizes: as low as it gets, then just high enough for the title and one row, two, three and four (RadarConsoleShapes), and
		// 1 px over.
		private static DragDock.DockSnaps RadarConsoleSnaps { get; } = new()
		{
			Widths = SectionSnaps.Widths,
			Heights = [DragDock.DockSize.Px(RadarConsoleCompact.Thickness), DragDock.DockSize.Px(RadarConsoleCompact.TitleFromHeight), Around(RadarConsoleShapes.Two + 1), Around(RadarConsoleShapes.Three + 1), Around(RadarConsoleShapes.Four + 1), .. SectionSnaps.Heights],
		};

		// Each mode's Activity gets as low as those, never a column either. 420 by 46 = its line (NowCast's with its arrows).
		private static DragDock.DockCompact ActivityCompact { get; } = new(Thickness: 40, TitleFromHeight: 70, TitleFromWidth: 0, ViewWidth: 420, ViewHeight: 46);

		// NowCast's own sizes: as low as it gets, the title and one line, two, three, then the table's first rows (NowCastActivityShapes), and all
		// of it: 289 under the title, or 315 with the site returns' row.
		private static DragDock.DockSnaps NowCastActivitySnaps { get; } = new()
		{
			Widths = SectionSnaps.Widths,
			Heights = [DragDock.DockSize.Px(ActivityCompact.Thickness), DragDock.DockSize.Px(ActivityCompact.TitleFromHeight), DragDock.DockSize.Px(NowCastActivityShapes.TwoFrom), DragDock.DockSize.Px(NowCastActivityShapes.ThreeFrom), DragDock.DockSize.Px(NowCastActivityShapes.TableFrom), Around(289), Around(315), .. SectionSnaps.Heights],
		};

		// PastCast's: as low as it gets, the title and one line, two, then the table's first rows (PastCastActivityShapes), and all nine.
		private static DragDock.DockSnaps PastCastActivitySnaps { get; } = new()
		{
			Widths = SectionSnaps.Widths,
			Heights = [DragDock.DockSize.Px(ActivityCompact.Thickness), DragDock.DockSize.Px(ActivityCompact.TitleFromHeight), DragDock.DockSize.Px(PastCastActivityShapes.TwoFrom), DragDock.DockSize.Px(PastCastActivityShapes.TableFrom), Around(308), .. SectionSnaps.Heights],
		};

		// ForeCast's: as low as it gets, the title and one line, two (ForeCastActivityShapes).
		private static DragDock.DockSnaps ForeCastActivitySnaps { get; } = new()
		{
			Widths = SectionSnaps.Widths,
			Heights = [DragDock.DockSize.Px(ActivityCompact.Thickness), DragDock.DockSize.Px(ActivityCompact.TitleFromHeight), DragDock.DockSize.Px(ForeCastActivityShapes.TwoFrom), .. SectionSnaps.Heights],
		};

		// So does Warning Cards, but it starts high enough for its cards. 360 by 46 = three counts.
		private static DragDock.DockCompact WarningCardsCompact { get; } = new(Thickness: 40, TitleFromHeight: 70, TitleFromWidth: 0, ViewWidth: 360, ViewHeight: 46);

		// Its own sizes (WarningCardsLayout): as low as it gets, the title and a row of counts, two rows, three lines, then a row of cards,
		// two and three. Three is all nine where three go side by side.
		private static DragDock.DockSnaps WarningCardsSnaps { get; } = new()
		{
			Widths = SectionSnaps.Widths,
			Heights = [DragDock.DockSize.Px(WarningCardsCompact.Thickness), DragDock.DockSize.Px(WarningCardsCompact.TitleFromHeight),
				AroundCards(WarningCardsLayout.TwoRowsFrom), AroundCards(WarningCardsLayout.LinesFrom), AroundCards(WarningCardsLayout.CardsFrom),
				AroundCards(WarningCardsLayout.CardsHeight(2)), AroundCards(WarningCardsLayout.CardsHeight(3)), .. SectionSnaps.Heights],
		};

		private static DragDock.DockSize AroundCards(double height) => Around(height + WarningCardsLayout.SectionFoot);

		// And Selected Details, NowCast's and PastCast's. It starts high enough for its text. 360 by 46 = a title and its key fact.
		private static DragDock.DockCompact SelectedDetailsCompact { get; } = new(Thickness: 40, TitleFromHeight: 70, TitleFromWidth: 0, ViewWidth: 360, ViewHeight: 46);

		// Its own sizes (SelectedDetailsShapes): as low as it gets, the title and one line, a warning's short heading, its whole one, then text.
		private static DragDock.DockSnaps SelectedDetailsSnaps { get; } = new()
		{
			Widths = SectionSnaps.Widths,
			Heights = [DragDock.DockSize.Px(SelectedDetailsCompact.Thickness), DragDock.DockSize.Px(SelectedDetailsCompact.TitleFromHeight), DragDock.DockSize.Px(SelectedDetailsShapes.ShortHeadingFrom), DragDock.DockSize.Px(SelectedDetailsShapes.HeadingFrom), DragDock.DockSize.Px(SelectedDetailsShapes.TextFrom), .. SectionSnaps.Heights],
		};

		// And PastCast's Casting. It starts high enough for its card. 360 by 46 = the two choices with their names.
		private static DragDock.DockCompact CastingCompact { get; } = new(Thickness: 40, TitleFromHeight: 70, TitleFromWidth: 0, ViewWidth: 360, ViewHeight: 46);

		// Its own sizes (PastCastCastingShapes): as low as it gets, the title and one line, two, the buttons named, the card.
		private static DragDock.DockSnaps CastingSnaps { get; } = new()
		{
			Widths = SectionSnaps.Widths,
			Heights = [DragDock.DockSize.Px(CastingCompact.Thickness), DragDock.DockSize.Px(CastingCompact.TitleFromHeight), DragDock.DockSize.Px(PastCastCastingShapes.TwoFrom), DragDock.DockSize.Px(PastCastCastingShapes.NamedFrom), DragDock.DockSize.Px(PastCastCastingShapes.CardFrom), .. SectionSnaps.Heights],
		};

		// And each mode's Layers. They start high enough for their list. 360 by 46 = a key for each layer.
		private static DragDock.DockCompact LayersCompact { get; } = new(Thickness: 40, TitleFromHeight: 70, TitleFromWidth: 0, ViewWidth: 360, ViewHeight: 46);

		// Their own sizes (LayerKeysLayout): as low as they get, the title and one row of keys, the keys with names, the list's first four
		// rows, all of it. ForeCast's two layers go from keys straight to the list.
		private static DragDock.DockSnaps NowCastLayersSnaps { get; } = new()
		{
			Widths = SectionSnaps.Widths,
			Heights = [DragDock.DockSize.Px(LayersCompact.Thickness), DragDock.DockSize.Px(LayersCompact.TitleFromHeight), Around(LayerKeysLayout.KeysHeight(2)), Around(LayerKeysLayout.ListHeight(4)), Around(LayerKeysLayout.ListHeight(7)), .. SectionSnaps.Heights],
		};

		private static DragDock.DockSnaps PastCastLayersSnaps { get; } = new()
		{
			Widths = SectionSnaps.Widths,
			Heights = [DragDock.DockSize.Px(LayersCompact.Thickness), DragDock.DockSize.Px(LayersCompact.TitleFromHeight), Around(LayerKeysLayout.KeysHeight(3)), Around(LayerKeysLayout.ListHeight(4)), Around(LayerKeysLayout.ListHeight(9)), .. SectionSnaps.Heights],
		};

		private static DragDock.DockSnaps ForeCastLayersSnaps { get; } = new()
		{
			Widths = SectionSnaps.Widths,
			Heights = [DragDock.DockSize.Px(LayersCompact.Thickness), DragDock.DockSize.Px(LayersCompact.TitleFromHeight), Around(LayerKeysLayout.ListHeight(2)), .. SectionSnaps.Heights],
		};

		// So does Products and Tilts. It starts high enough for four panes' cards. 360 by 46 = a key for each of four panes.
		private static DragDock.DockCompact ProductsAndTiltsCompact { get; } = new(Thickness: 40, TitleFromHeight: 70, TitleFromWidth: 0, ViewWidth: 360, ViewHeight: 46);

		// Its own sizes (ProductsAndTiltsLayout): as low as it gets, the title and one line, one pane's card, two lines, two cards, four
		// lines, four cards. The lines have 2 px over.
		private static DragDock.DockSnaps ProductsAndTiltsSnaps { get; } = new()
		{
			Widths = SectionSnaps.Widths,
			Heights = [DragDock.DockSize.Px(ProductsAndTiltsCompact.Thickness), DragDock.DockSize.Px(ProductsAndTiltsCompact.TitleFromHeight),
				AroundPaneCards(1), AroundPaneLines(2), AroundPaneCards(2), AroundPaneLines(4), AroundPaneCards(4), .. SectionSnaps.Heights],
		};

		private static DragDock.DockSize AroundPaneCards(int rows) => Around(ProductsAndTiltsLayout.HeightOf(rows, ProductsAndTiltsLayout.CardHeight));

		private static DragDock.DockSize AroundPaneLines(int rows) => Around(ProductsAndTiltsLayout.HeightOf(rows, ProductsAndTiltsLayout.LineHeight) + 2);

		// Map Tools gets as thin as a toolbar (MapControlsStrip): a strip under 70 high, a column under 165 wide. 384 by 46 = all its tools
		// on one line in a window of its own.
		private static DragDock.DockCompact MapToolsCompact { get; } = new(Thickness: 40, TitleFromHeight: 70, TitleFromWidth: 165, ViewWidth: 384, ViewHeight: 46);

		// Its own sizes: as thin as it gets, and just high enough for the title and one, two or three rows of tools, then
		// for every tool with its name: two side by side, or one under the other in a narrow place.
		private static DragDock.DockSnaps MapToolsSnaps { get; } = new()
		{
			Widths = [DragDock.DockSize.Px(MapToolsCompact.Thickness), .. SectionSnaps.Widths],
			Heights = [DragDock.DockSize.Px(MapToolsCompact.Thickness), DragDock.DockSize.Px(MapToolsCompact.TitleFromHeight), Around(73), Around(109), Around(192), Around(320), .. SectionSnaps.Heights],
		};

		private void OnDockLayoutChanged()
		{
			if (DockLayout.IsArranging) { return; } // several sections on the move: once, when they are all there (Arranged)
			_settingsService.Settings.DockLayout = DockLayout.Save();
			RefreshSectionsShown(); // the map may be a section now, or the background
			RefreshSelectedDetailsOnScreen();
		}

		private DragDock.DockItem SelectedDetailsDock => IsPastCast ? PastCastSelectedDetailsDock : NowCastSelectedDetailsDock;

		/// <summary>The NowCast warning cards' dragged order (their x:Names, first first; empty = as declared). Persisted.</summary>
		public IReadOnlyList<string> NowCastWarningCardsOrder
		{
			get => _settingsService.Settings.NowCastWarningCardsOrder.Split(',', StringSplitOptions.RemoveEmptyEntries);
			set
			{
				_settingsService.Settings.NowCastWarningCardsOrder = string.Join(",", value);
				NowCastWarningCardsOrderChanged?.Invoke(this, EventArgs.Empty);
			}
		}

		/// <summary>The cards were dragged to a new order. The docked and the floating copy both exist at once (DragDock makes
		/// the floating one ahead), so each follows the other's order through this.</summary>
		public event EventHandler? NowCastWarningCardsOrderChanged;

		// -- SELECTED DETAILS: the text of whatever was last clicked on the map. One place for it (2026-12-24, the user's call; there
		// was a card on the map too): its section, docked or floating. --

		private bool _isSelectedDetailsOnScreen;

		/// <summary>Whether a Selected Details section's text is on screen, docked or floating: in front of its tabs and not
		/// shut to its title row.</summary>
		public bool IsSelectedDetailsOnScreen { get => _isSelectedDetailsOnScreen; private set => SetProperty(ref _isSelectedDetailsOnScreen, value); }

		private void RefreshSelectedDetailsOnScreen() =>
			IsSelectedDetailsOnScreen = IsSectionOnScreen(NowCastSelectedDetailsDock) || IsSectionOnScreen(PastCastSelectedDetailsDock);

		private bool IsSectionOnScreen(DragDock.DockItem section) =>
			DockLayout.IsOpen(section) && (section.IsFloating || AreSectionsShown);

		// A click never goes nowhere (2026-12-24, the user's call): a hidden section comes back where it last was, a shut one opens, and
		// one behind another tab comes to the front.
		private void BringSelectedDetailsOnScreen()
		{
			var section = SelectedDetailsDock;
			if (!section.IsAvailable) { return; }
			section.Show();
			DockLayout.Open(section);
		}

		private MapPopup? _clickedDetails;

		/// <summary>What the last clicked map feature says, for the Selected Details section (null = nothing selected). Not persisted.</summary>
		public MapPopup? ClickedDetails => _clickedDetails;

		/// <summary>Whether something is selected. Important: for XAML. x:Bind does not call a function again when an object it is given
		/// becomes null, so nothing on screen can be hidden by "ClickedDetails is null" (docs/bugs.md S50). A bool always gets through.</summary>
		public bool HasClickedDetails => _clickedDetails is not null;

		private void SetClickedDetails(MapPopup? details)
		{
			_clickedDetails = details;
			OnPropertyChanged(nameof(ClickedDetails));
			OnPropertyChanged(nameof(HasClickedDetails));
		}

		/// <summary>A click found details: show them, and bring the section on screen if it is not.</summary>
		public void ShowDetails(MapPopup details)
		{
			_detailsTimeframe = (PastCast.StartUtc, PastCast.EndUtc);
			SetClickedDetails(details);
			BringSelectedDetailsOnScreen();
		}

		// What PastCast had loaded when the details were clicked (nothing in NowCast).
		private (DateTimeOffset? Start, DateTimeOffset? End) _detailsTimeframe;

		// A radar window landed: details from another one go. The same window on another site keeps them, and so does "Load
		// radar here" (a report's own action), which keeps the Reports only range they came from.
		private void ClearDetailsOfAnotherTimeframe()
		{
			if (!Radar.HasLoadedReplayWindow || PastCast.HasRange) { return; }
			if (_detailsTimeframe != (PastCast.StartUtc, PastCast.EndUtc)) { ClearDetails(); }
		}

		/// <summary>Nothing is selected any more (a click on empty map, PastCast's Clear, another timeframe, a mode change, the
		/// clicked thing is gone): the section says so.</summary>
		public void ClearDetails()
		{
			if (_clickedDetails is not null) { SetClickedDetails(null); }
		}

		/// <summary>The rest of a click's text came in: it takes the place of what was shown meanwhile, quietly (a section shut
		/// or hidden since stays so). Nothing when another feature was clicked in between.</summary>
		public void CompleteDetails(MapPopup shown, MapPopup complete)
		{
			if (ReferenceEquals(_clickedDetails, shown)) { SetClickedDetails(complete); }
		}

		/// <summary>Whether NowCast's ForeCast ghost rows show: its box is on AND ForeCast runs.</summary>
		public bool AreForeCastGhostsShown => ShowForeCastGhostRows && IsForeCast;

		/// <summary>Whether ForeCast's NowCast ghost rows show: its box is on AND NowCast runs.</summary>
		public bool AreNowCastGhostsShown => ShowNowCastGhostRows && IsNowCast;

		/// <summary>A temporal-pane section's saved open/closed state, keyed "window/section"; null = never
		/// toggled, so the section keeps its XAML default.</summary>
		public bool? IsSectionExpanded(string key) =>
			_settingsService.Settings.SectionExpanded.TryGetValue(key, out var open) ? open : null;

		/// <summary>A section was opened or closed (its key). The docked and the floating copy of a layer list both exist at once
		/// (DragDock makes the floating one ahead), so each follows the other through this.</summary>
		public event EventHandler<string>? SectionExpandedChanged;

		/// <summary>Saves a section's open/closed state (the window calls this as the user toggles it).</summary>
		public void SetSectionExpanded(string key, bool expanded)
		{
			var current = _settingsService.Settings.SectionExpanded;
			if (current.TryGetValue(key, out var was) && was == expanded) { return; }
			// A NEW dictionary - auto-save only sees a replaced value (see AppSettings.SectionExpanded).
			_settingsService.Settings.SectionExpanded = new Dictionary<string, bool>(current) { [key] = expanded };
			SectionExpandedChanged?.Invoke(this, key);
		}

		private void PushOverlayOrder()
		{
			if (!_isMapReady) { return; } // replayed by OnMapsReadyAsync
			var mode = IsPastCast ? TemporalMode.Past : TemporalMode.Now;
			_ = _mapService.SetOverlayOrderAsync(LayerOrder.Normalize(LayerOrderFor(mode)));
		}

		// The user turned a mode on (its setter): sections still waiting their LAUNCH turn come up now. Not while the session
		// restores - that is the launch.
		private void ReleaseLaunchHold(TemporalMode which)
		{
			if (_restoringSession) { return; }
			var (past, now, fore) = _launchHeld;
			_launchHeld = (past && which != TemporalMode.Past, now && which != TemporalMode.Now, fore && which != TemporalMode.Fore);
			SetSectionsAvailable(leavingOnly: false);
		}

		// ===== Temporal SESSION (which modes were on) - persisted =====================================
		// Important: MODES + SECTIONS restore at MAP-READY (RestoreTemporalSession): turning a mode on drives the map.
		// Saving starts only after that restore, and stops at Shutdown - the app closing is not the user
		// switching things off.
		// Important: PastCast comes back ARMED, not loaded: the saved timeframe is in the pickers, Load is one click.
		private bool _restoringSession;
		private bool _sessionRestored;
		private bool _shuttingDown;

		// ===== LAUNCH WINDOWS (2026-10-10): the restored sections show AFTER the home radar's first frame, ONE MODE AT A TIME =====
		// Building + first-laying-out NowCast's and ForeCast's sections froze the UI ~1-2 s at launch (Start-menu runs; ~2x under
		// the debugger), while the home loop started and the map sat behind them. Map-ready now restores the MODES at once but
		// holds their sections (deferPanes -> _launchHeld -> unavailable) for ShowLaunchPanesAsync, which releases each mode's and
		// waits for them to draw (OnSectionsDrawn <- DockHost.ContentShown; PaneShownTimeoutMs) before the next, so two layouts
		// never stack.
		// Important: 2026-10-19 (user's call): the FIRST mode's don't wait for the home radar's first frame - the radar's ~2-3 s of
		// download + decompress runs on pool threads, so the UI thread is idle enough to build one mode's in that gap. Every
		// LATER one still waits for that first frame too (only when a live loop is starting; LaunchPaneFallbackMs if it
		// never comes), so at most ONE build lands on the radar's startup. "Launch:" log lines measure both.
		// A mode turned on by the user meanwhile shows its sections at once (ReleaseLaunchHold).
		private (bool Past, bool Now, bool Fore) _launchHeld;
		private TaskCompletionSource? _paneShown;

		/// <summary>No first radar frame by then -> the held sections show anyway.</summary>
		internal int LaunchPaneFallbackMs { get; set; } = 5000;

		/// <summary>Sections that never report drawing don't hold the next past this.</summary>
		internal int PaneShownTimeoutMs { get; set; } = 1500;

		/// <summary>True when the launch is starting a live radar loop worth waiting for (test seam).</summary>
		internal Func<bool>? LaunchLoopStarting { get; set; }

		/// <summary>MainWindow: a section's view drew for the first time.</summary>
		public void OnSectionsDrawn() => _paneShown?.TrySetResult();

		internal async Task ShowLaunchPanesAsync()
		{
			var want = _launchHeld;
			if (!(want.Past || want.Now || want.Fore)) return;

			// Armed NOW (the frame can land while the first pane builds), awaited only before a SECOND pane.
			var loopStarting = LaunchLoopStarting?.Invoke() ?? (!IsPastCast && Radar.SelectedRadarOption?.Site is not null);
			var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			void OnFirst(object? sender, EventArgs e) => first.TrySetResult();
			if (loopStarting)
			{
				Radar.FirstFrameShown += OnFirst;
				_ = Task.Delay(LaunchPaneFallbackMs).ContinueWith(_ => first.TrySetResult(), TaskScheduler.Default);
			}
			else
			{
				first.TrySetResult();
			}

			try
			{
				var shownOne = false;
				foreach (var mode in new[] { TemporalMode.Past, TemporalMode.Now, TemporalMode.Fore })
				{
					if (!IsHeldAtLaunch(mode) || _shuttingDown) continue;
					if (shownOne)
					{
						var shown = _paneShown?.Task ?? Task.CompletedTask;
						await Task.WhenAll(Task.WhenAny(shown, Task.Delay(PaneShownTimeoutMs)), first.Task);
						if (!IsHeldAtLaunch(mode) || _shuttingDown) continue; // the user already turned it on meanwhile
					}
					_paneShown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
					ReleaseLaunchHold(mode);
					// Off meanwhile, or the loading screen holds it (it shows when that goes): nothing built, no wait.
					shownOne = HasSectionsOnScreen(mode);
				}
			}
			finally
			{
				Radar.FirstFrameShown -= OnFirst;
				_launchHeld = default; // nothing stays held past the launch
				SetSectionsAvailable(leavingOnly: false);
			}

		}

		internal void RestoreTemporalSession(bool deferPanes = false) // internal: TemporalSessionTests call it without a full map-ready
		{
			if (_sessionRestored) { return; }
			var s = _settingsService.Settings;

			// WHAT TO START ON (Settings -> Startup): the last session (default), or one fixed start. Important: A fixed start
			// is NOT saved over the last session - nothing set here is saved (_sessionRestored is still false), so
			// switching back to "Pick up where I left off" resumes what you actually last did.
			bool past, now, fore;
			if (s.StartupResume)
			{
				past = s.PastCastOn; now = s.NowCastOn; fore = s.ForeCastOn;
			}
			else
			{
				var mode = StartupModes.Normalize(s.StartupMode);
				past = mode == StartupModes.Past;
				now = mode is StartupModes.Now or StartupModes.NowFore;
				fore = mode is StartupModes.Fore or StartupModes.NowFore;
			}

			// The combo's own layout, a fixed start's too, before anything shows. Once, not per mode: NowCast then ForeCast is
			// not a visit to NowCast alone.
			SwitchTemporalLayout(TemporalLayoutKeys.For(past, now, fore));

			// At launch the sections are HELD for ShowLaunchPanesAsync (LAUNCH WINDOWS above) - set BEFORE the modes come
			// back, or each would show (and build) the moment its mode turns on. A mode with every section HIDDEN isn't held:
			// nothing is coming up, and the launch must not wait for it to draw.
			if (deferPanes)
			{
				bool Shows(TemporalMode m) => SectionsOf(m).Any(section => section.IsVisible);
				_launchHeld = (past && Shows(TemporalMode.Past), now && !past && Shows(TemporalMode.Now), fore && !past && Shows(TemporalMode.Fore));
			}

			_restoringSession = true;
			try
			{
				// Past excludes Now + Fore, so a file can't honestly hold both; Past wins if it somehow does.
				if (past) { IsPastCast = true; }
				else
				{
					if (now) { IsNowCast = true; }
					if (fore) { IsForeCast = true; }
				}
			}
			finally { _restoringSession = false; }
			_sessionRestored = true;
		}

		private void SaveTemporalSession(string? property)
		{
			if (_shuttingDown) { return; }
			var s = _settingsService.Settings;
			if (!_sessionRestored) { return; } // the launch state (all off) isn't a choice
			switch (property)
			{
				case nameof(IsPastCast): s.PastCastOn = IsPastCast; break;
				case nameof(IsNowCast): s.NowCastOn = IsNowCast; break;
				case nameof(IsForeCast): s.ForeCastOn = IsForeCast; break;
			}
		}

		// ===== Loading screen: the docked sections step aside ==========================================
		// While a PastCast loop loads the map is frosted behind the loading screen, and a section sat UNBLURRED over it
		// (the user's call, 2026-10-04: it looked odd). The screen's FROST clock decides (Radar.AreControlsLocked: on with
		// the dim after FadeInDelayMs, so a cached load that never shows the screen never flickers a section; off at once).
		// Down - "View event", "Got it" after a cancel, a dismiss - they are back. Nothing is saved either way.
		// THE MAP AS A SECTION (2026-12-29, the user's call): the screen covers only the map then, so the others stay. The map
		// comes to the front of its tabs, or the screen would be up behind another one.
		private bool _isLoadingScreenUp;

		internal void OnLoadingScreenChanged(bool up) // internal: TemporalSessionTests drive it without a real load
		{
			_isLoadingScreenUp = up;
			if (up && MapDock.IsVisible) { DockLayout.Open(MapDock); }
			RefreshSectionsShown();
			RefreshSelectedDetailsOnScreen();
		}

		private void RefreshSectionsShown() => AreSectionsShown = !_isLoadingScreenUp || MapDock.IsVisible;

		// ===== App-wide windows (Settings / Radar Atlas) ================================================
		// One independent bool per window, opened by its key on the
		// bar's right edge and closed by the window's caption Close. No one-at-a-time grouping - these are real
		// OS windows, so any combination may be open at once.
		// Important: There used to be FOUR keys here. Map Controls and the dev tools are no longer windows of their own
		// - they are TABS of the Settings window (see SettingsTabIndex below), which is why the bar's right
		// cluster is down to Panes / Atlas / Settings. A new group of settings is a tab, not a window.
		private bool _isSettingsWindowOpen;
		private bool _isAtlasOpen;

		/// <summary>Whether the Settings window is open. Opening it freshens whatever the landing tab shows
		/// live (today: the Storage tab's radar-cache size).</summary>
		public bool IsSettingsWindowOpen
		{
			get => _isSettingsWindowOpen;
			set
			{
				if (SetProperty(ref _isSettingsWindowOpen, value) && value)
				{
					RefreshForSettingsTab();
				}
			}
		}

		/// <summary>Whether the Anvil Atlas window is open (toggled by the "Atlas" key).</summary>
		public bool IsAtlasOpen
		{
			get => _isAtlasOpen;
			set
			{
				if (SetProperty(ref _isAtlasOpen, value))
				{
					RadarAtlas.History.IsActive = value; // the history sections fetch only while someone can see them
				}
			}
		}

		// ===== The Theme Tuner window (Debug builds only) ===============================================
		// The menu bar's Dev menu opens it; MainWindow registers the window only under #if DEBUG, so in Release this flag
		// has no window and nothing sets it. Not saved: the tuner always starts closed.
		private bool _isThemeTunerOpen;

		/// <summary>Whether the Debug-only Theme Tuner window is open.</summary>
		public bool IsThemeTunerOpen
		{
			get => _isThemeTunerOpen;
			set => SetProperty(ref _isThemeTunerOpen, value);
		}

		// ===== The Map Tuner window (Debug builds only) =================================================
		// The Dev menu opens it; MainWindow registers the window only under #if DEBUG, like the Theme Tuner's. Not saved.
		private bool _isMapTunerOpen;

		/// <summary>Whether the Debug-only Map Tuner window is open.</summary>
		public bool IsMapTunerOpen
		{
			get => _isMapTunerOpen;
			set => SetProperty(ref _isMapTunerOpen, value);
		}

		// ===== The Dev Tools window (Debug builds only) =================================================
		// The Dev menu opens it (site sweep, load-time seeding and the rest; it replaced Settings' Dev page, 2026-12-14).
		// MainWindow registers the window only under #if DEBUG. Not saved.
		private bool _isDevToolsOpen;

		/// <summary>Whether the Debug-only Dev Tools window is open.</summary>
		public bool IsDevToolsOpen
		{
			get => _isDevToolsOpen;
			set => SetProperty(ref _isDevToolsOpen, value);
		}

		// ===== The Outlook Discussion window ===========================================================
		// SPC's forecast discussion for the outlook ON THE MAP, opened by the "Discussion." button on the Product
		// row of BOTH outlook sections (ForeCast + PastCast). ONE window: Past excludes Fore, so at most one
		// outlook mode runs, and the window reads that one. It replaced ForeCast's inline "Forecast discussion"
		// section (2026-10-01); the text is still SPC's raw teletype - a readable layout is the next step.
		// Important: Closed by OnTemporalModesChanged when neither outlook mode runs (nothing left to read).
		private bool _isOutlookDiscussionOpen;

		/// <summary>Whether the Outlook Discussion window is open.</summary>
		public bool IsOutlookDiscussionOpen
		{
			get => _isOutlookDiscussionOpen;
			set => SetProperty(ref _isOutlookDiscussionOpen, value);
		}

		// ===== The Mesoscale Discussions window =======================================================
		// SPC MDs + WPC MPDs to READ, out of the Now/Past windows' section (which keeps only the card, the kinds
		// and what's in effect - the reader there was cramped into a 480 px column, 2026-10-07). Opened by
		// Discussions.ReaderRequested: a click on an area on the map, or the section's button.
		// Important: Closed by OnTemporalModesChanged when neither Now nor Past runs (the list is cleared then).
		private bool _isMesoDiscussionOpen;

		/// <summary>Whether the Mesoscale Discussions window is open.</summary>
		public bool IsMesoDiscussionOpen
		{
			get => _isMesoDiscussionOpen;
			set => SetProperty(ref _isMesoDiscussionOpen, value);
		}

		/// <summary>Which outlook the window is reading - the card headline of the running outlook mode.</summary>
		public string OutlookDiscussionTitle => IsPastCast ? PastOutlook.CardHeadline : Outlook.CardHeadline;

		/// <summary>The discussion text: the live outlook's, or in PastCast the drawn issuance's from SPC's archive.</summary>
		public string OutlookDiscussionText => IsPastCast ? PastOutlook.NarrativeText : Outlook.OutlookNarrativeText;

		/// <summary>The same text, PARSED into labelled parts - what the Outlook Discussion window draws.</summary>
		public OutlookDiscussionViewModel OutlookDiscussion { get; } = new();

		private void RaiseOutlookDiscussion()
		{
			OnPropertyChanged(nameof(OutlookDiscussionTitle));
			OnPropertyChanged(nameof(OutlookDiscussionText));
			OutlookDiscussion.Load(OutlookDiscussionText,
				IsPastCast ? PastOutlook.NarrativeSourceUrl : Outlook.NarrativeSourceUrl, isArchive: IsPastCast,
				riskAreas: IsPastCast ? PastOutlook.NarrativeRiskAreas : Outlook.NarrativeRiskAreas,
				areasFile: IsPastCast ? PastOutlook.NarrativeAreasFile : Outlook.NarrativeAreasFile,
				distanceUnit: DistanceUnits);
		}

		// Important: The LOCATION SERVICE (Windows), never the map's location marker - the user's call, 2026-10-02. Asked once
		// at app open; a denied or unavailable fix says so in the window rather than falling back to an IP guess.
		private async Task LocateForOutlookAsync()
		{
			OutlookDiscussion.SetLocating();
			UserLocation? fix = null;
			try { fix = await _locationService.GetFromOperatingSystemAsync(); }
			catch { /* treated as off */ }
			if (fix is null)
			{
				OutlookDiscussion.SetLocationOff();
				return;
			}
			OutlookDiscussion.SetPosition(fix.Latitude, fix.Longitude,
				_placeSearchService.NearestPlace(fix.Latitude, fix.Longitude)?.Display);
		}

		// ===== The Anvil Atlas: two tabs (Radar sites | Past events) =====================================
		// Everything you can point the radar at: a PLACE (a site) or a MOMENT (a saved event). The tab is
		// PERSISTED like the Settings window's. Playing an event is the cross-subsystem act here, so it lives on
		// the coordinator: PastCast on (Past excludes Now + Fore), load, close the Atlas. (A third tab, DOW
		// mobile-radar frames, was REMOVED 2026-11-11 - the data is too hard to get and to redistribute.)

		/// <summary>Tab count - the clamp for <see cref="AtlasTabIndex"/>.</summary>
		public const int AtlasTabCount = 2;

		/// <summary>0 = Radar sites, 1 = Past events. PERSISTED, clamped on the way in.</summary>
		public int AtlasTabIndex
		{
			get => Math.Clamp(_settingsService.Settings.AtlasTabIndex, 0, AtlasTabCount - 1);
			set
			{
				var clamped = Math.Clamp(value, 0, AtlasTabCount - 1);
				if (clamped == _settingsService.Settings.AtlasTabIndex) return;
				_settingsService.Settings.AtlasTabIndex = clamped;
				OnPropertyChanged();
			}
		}

		/// <summary>Open the Atlas on Radar sites, on one site (a map key's menu -> "Open in Atlas"). Important: It selects
		/// the row WITHOUT loading it - the map's radar is left alone, which is the point for an offline site.</summary>
		public void OpenAtlasOnSite(RadarSiteRow row)
		{
			RadarAtlas.SelectedSite = row;
			AtlasTabIndex = 0;
			IsAtlasOpen = true;
		}

		/// <summary>Open the Atlas on Past events, on the event PastCast has picked (PastCast's Timeframe card
		/// "Atlas" button).</summary>
		public void OpenAtlasOnEvents()
		{
			SavedEvents.SelectInAtlas(SavedEvents.PickedId);
			AtlasTabIndex = 1;
			IsAtlasOpen = true;
		}

		/// <summary>PastCast's Timeframe Clear: forget the loaded window (Radar.ClearReplay) AND take off the town pin
		/// a saved-event pick dropped - only that pin; a place the user searched for stays. A CUSTOM window keeps its
		/// date + start in the pickers; a played saved event's go to now (RadarViewModel.ClearReplay).</summary>
		public void ClearPastCastTimeframe()
		{
			ClearDetails();
			PastCast.Clear();
			Radar.ClearReplay(keepPickers: SavedEvents.PickedId is null);
			SavedEvents.ForgetPick();
			PlaceSearch.ClearEventPlace();
		}

		/// <summary>What PastCast has loaded: the radar's window, or a Reports only range of days.</summary>
		public PastCastSpan PastCast { get; }

		/// <summary>What is casting, for the Casting section's low forms.</summary>
		public PastCastCastingViewModel Casting { get; }

		/// <summary>
		/// Timeframe's Reports only load: up to seven days of reports, warnings, discussions, damage surveys and
		/// tropical, with no radar. A loaded radar window is cleared first (the radar always wins while it is
		/// loaded). Only Storm reports is ticked afterwards, so the map opens on the reports; the user adds the
		/// other layers from the window.
		/// </summary>
		public void LoadReportsOnly(DateOnly first, DateOnly last)
		{
			// The start of a Reports only load, for timing it against the overlays' own log lines.
			_startupLog.LogInformation("Reports only: Load pressed for {First} to {Last}", first, last);
			// A failed load's words go too: they would stand in for this range in the Casting section.
			if (Radar.HasLoadedReplayWindow || Radar.HasReplayError) { ClearPastCastTimeframe(); }
			ClearDetails();
			SetAllShown(() => StormReports.AllShown, StormReports.ToggleAll, true);
			SetAllShown(() => PastAlerts.Warnings.AllShown, PastAlerts.Warnings.ToggleAll, false);
			SetAllShown(() => PastAlerts.Watches.AllShown, PastAlerts.Watches.ToggleAll, false);
			SetAllShown(() => Discussions.AllShown, Discussions.ToggleAll, false);
			SetAllShown(() => DamageSurveys.AllShown, DamageSurveys.ToggleAll, false);
			SetAllShown(() => Tropical.AllShown, Tropical.ToggleAll, false);
			PastCast.LoadReportsOnly(first, last);
		}

		// ===== "Load radar here" on a storm report's card (Reports only step 2, the user's call, 2026-12-07) =====

		/// <summary>How long the window "Load radar here" opens on, in minutes.</summary>
		public const int ReportRadarMinutes = 120;

		/// <summary>Whether a storm report's card offers "Load radar here": PastCast is holding a Reports only range.</summary>
		public bool CanLoadRadarAtReport => PastCast.HasRange;

		/// <summary>The window "Load radar here" opens on for a report at <paramref name="reportUtc"/>: two hours centred on
		/// it, the start rounded to the nearest half hour (the Timeframe window's step). Its length index is the radar's.</summary>
		public static (DateTimeOffset StartUtc, int DurationIndex) ReportRadarWindow(DateTimeOffset reportUtc)
		{
			var step = TimeSpan.FromMinutes(PastCastTimeframeDraft.StepMinutes).Ticks;
			var start = reportUtc.UtcTicks - TimeSpan.FromMinutes(ReportRadarMinutes / 2).Ticks;
			var snapped = new DateTimeOffset((start + step / 2) / step * step, TimeSpan.Zero);
			return (snapped, Array.IndexOf(RadarViewModel.PastEventMinutesByIndex, ReportRadarMinutes));
		}

		/// <summary>The working WSR-88D nearest a report (research radars and TDWRs left out, a site retired before
		/// <paramref name="whenUtc"/> too), or null when the list has none.</summary>
		public RadarOption? NearestRadarAt(double latitude, double longitude, DateTimeOffset whenUtc) =>
			NearestRadar(Radar.RadarOptions, latitude, longitude, whenUtc);

		internal static RadarOption? NearestRadar(IEnumerable<RadarOption> options, double latitude, double longitude, DateTimeOffset whenUtc) =>
			options
				.Where(o => o.Site is { Class: RadarSiteClass.Operational } s && RadarSiteEra.IsInEra(s, whenUtc))
				.MinBy(o => StormCellTracks.DistanceKm(latitude, longitude, o.Site!.Latitude, o.Site.Longitude));

		/// <summary>The Timeframe window's Load, from "Load radar here": the pickers already hold the window. Selects
		/// <paramref name="site"/> and loads it, and the Reports only range stays (storm reports keep the whole range;
		/// the rest follow the radar). A load that doesn't land leaves Reports only as it was.</summary>
		public async Task<bool> LoadRadarAtReportAsync(RadarOption? site)
		{
			PastCast.KeepRangeThroughNextRadarLoad();
			var ok = false;
			try
			{
				ok = await Radar.LoadReplayAtSiteAsync(site);
			}
			finally
			{
				if (!ok) PastCast.CancelKeepRange();
			}
			return ok;
		}

		// A section's header checkbox ticks all unless all are ticked, then clears; two presses reach any state.
		private static void SetAllShown(Func<bool?> all, Action toggle, bool on)
		{
			for (var i = 0; i < 2 && all() != on; i++) { toggle(); }
		}

		/// <summary>Open the Atlas on Radar sites - the bar's Atlas key and the site picker's "Open Atlas".
		/// Important: THE DOOR PICKS THE TAB (the user's call, 2026-10-01): the persisted tab is only what an already-open
		/// Atlas shows; every way IN says where it lands.</summary>
		public void OpenAtlasOnSites()
		{
			AtlasTabIndex = 0;
			IsAtlasOpen = true;
		}

		/// <summary>
		/// The Past events tab's Play in PastCast: turn PastCast on if needed, load the shown leg, close the
		/// Atlas. Important: ASKS FIRST (unless <paramref name="confirmed"/>) when PastCast already holds a DIFFERENT
		/// replay - the question shows in place of the button (SavedEvents.ShowReplaceConfirm).
		/// </summary>
		public void PlayAtlasEvent(bool confirmed)
		{
			if (!SavedEvents.HasAtlasSelection)
			{
				return;
			}
			if (!confirmed && SavedEvents.NeedsReplaceConfirm())
			{
				SavedEvents.ShowReplaceConfirm();
				return;
			}

			if (!IsPastCast)
			{
				IsPastCast = true; // synchronous: replay mode is armed before the load below reads it
			}
			SavedEvents.PlayAtlasSelection();
			IsAtlasOpen = false;
		}

		// ===== Monitor mode (Single now, Multi later) =====================================================
		// The DISTINCTION exists before the second mode does: every panel behaviour built so far (placement off
		// the main window, pinned = owned by the main window, default-locked) is the SINGLE-monitor design, and
		// WindowManager reads MonitorMode at each point where Multi would differ (grep "MONITOR MODE").
		// Important: MULTI IS NOT BUILT. It shows on the Window Mode tab, greyed; MonitorMode resolves to Single whatever
		// the settings file says, so a hand-edited "Multi" can't half-switch anything. Building Multi = flip
		// IsMultiMonitorModeBuilt, then fill in every MONITOR MODE (multi: TODO) branch.

		/// <summary>Whether the multi-monitor mode has been built. False - see the region note.</summary>
		public static bool IsMultiMonitorModeBuilt => false;

		/// <summary>The picker's labels, indexed by <see cref="Models.MonitorMode"/>'s ordinal.</summary>
		public IReadOnlyList<string> MonitorModeLabels { get; } = new[] { "Single monitor", "Multi-monitor" };

		/// <summary>The EFFECTIVE monitor mode: the persisted choice, but always Single until Multi is built.</summary>
		public MonitorMode MonitorMode =>
			IsMultiMonitorModeBuilt && Enum.TryParse<MonitorMode>(_settingsService.Settings.MonitorMode, out var mode)
				? mode
				: MonitorMode.Single;

		/// <summary>Two-way for the Window Mode tab's picker. PERSISTED. A write of an unbuilt mode is refused and
		/// the picker re-asserted.</summary>
		public int MonitorModeIndex
		{
			get => (int)MonitorMode;
			set
			{
				var requested = (MonitorMode)Math.Clamp(value, 0, 1);
				var effective = IsMultiMonitorModeBuilt ? requested : MonitorMode.Single;
				var name = effective.ToString();
				if (!string.Equals(name, _settingsService.Settings.MonitorMode, StringComparison.Ordinal))
				{
					_settingsService.Settings.MonitorMode = name;
					OnPropertyChanged(nameof(MonitorMode));
				}
				OnPropertyChanged(); // re-assert, so a refused pick doesn't leave the picker lying
			}
		}

		// ===== Distance units =============================================================================
		// The unit every GROUND-DISTANCE readout is shown in. It lives on the coordinator rather than on
		// RadarViewModel because it is an app-wide display preference, not a radar one - the ruler is simply
		// its first consumer. Important: It is also pushed INTO the page (which formats the ruler's chip and tick
		// labels itself), so the token crosses the seam verbatim and both sides share one meaning.

		/// <summary>The picker's labels, in <see cref="Models.DistanceUnits.All"/> order.</summary>
		public IReadOnlyList<string> DistanceUnitLabels { get; } = Models.DistanceUnits.Labels;

		/// <summary>The chosen unit as a <see cref="Models.DistanceUnits"/> token. PERSISTED.</summary>
		public string DistanceUnits => Models.DistanceUnits.Normalize(_settingsService.Settings.DistanceUnits);

		/// <summary>Two-way for Settings -> Units -> Distance. Writes the TOKEN, never the index.</summary>
		public int DistanceUnitIndex
		{
			get => Models.DistanceUnits.IndexOf(DistanceUnits);
			set
			{
				var token = Models.DistanceUnits.FromIndex(value);
				if (string.Equals(token, DistanceUnits, StringComparison.Ordinal))
				{
					return;
				}

				_settingsService.Settings.DistanceUnits = token; // persists (auto-save)
				OnPropertyChanged();
				OnPropertyChanged(nameof(DistanceUnits));
				OnPropertyChanged(nameof(DistanceSample));
				if (_isMapReady)
				{
					_ = _mapService.SetDistanceUnitsAsync(token);
				}
			}
		}

		// ===== Settings -> Units (the rest: clock, zone, speed, height, hail) ==============================
		// Each picker writes its TOKEN to AppSettings; the whole set then goes to UnitFormat (which every C# readout
		// formats through, and whose Changed re-raises the shown texts) and to the page (js/units.js). Presets set
		// several at once through the same setters.

		public IReadOnlyList<string> ClockFormatLabels => UnitChoices.Clock.Labels;
		public IReadOnlyList<string> TimeZoneLabels => UnitChoices.Zone.Labels;
		public IReadOnlyList<string> SpeedUnitLabels => UnitChoices.Speed.Labels;
		public IReadOnlyList<string> HeightUnitLabels => UnitChoices.Height.Labels;
		public IReadOnlyList<string> HailUnitLabels => UnitChoices.Hail.Labels;
		public IReadOnlyList<string> DateFormatLabels => UnitChoices.Date.Labels;
		public IReadOnlyList<string> CoordinateFormatLabels => UnitChoices.Coords.Labels;
		public IReadOnlyList<string> UnitSetLabels => UnitChoices.Set.Labels;

		private UnitSet UnitsFromSettings()
		{
			var s = _settingsService.Settings;
			return new UnitSet(s.ClockFormat, s.TimeZoneChoice, s.SpeedUnits, s.HeightUnits, s.HailUnits, s.DateFormat,
				s.CoordinateFormat).Normalized();
		}

		/// <summary>
		/// Settings -> General -> Units -> Unit set (US, Metric, Forecaster, Custom). PERSISTED as a token. A PRESET writes its
		/// whole set through and LOCKS the pickers (<see cref="AreUnitsCustom"/>); Custom frees them and brings back the last
		/// custom picks. Important: Leaving Custom SAVES the custom picks first (AppSettings.Custom...) - that is the only time they are
		/// written, because while Custom is chosen the live unit properties ARE the custom picks.
		/// </summary>
		public int UnitSetIndex
		{
			get => UnitChoices.Set.IndexOf(_settingsService.Settings.UnitSetChoice);
			set
			{
				var s = _settingsService.Settings;
				var token = UnitChoices.Set.FromIndex(value);
				if (token == s.UnitSetChoice) { return; }
				if (s.UnitSetChoice == "custom") { SaveCustomUnits(s); }
				s.UnitSetChoice = token;
				if (UnitChoices.Preset(token) is { } preset) { WriteUnits(preset.Distance, preset.Units); }
				else
				{
					WriteUnits(s.CustomDistanceUnits, new UnitSet(s.CustomClockFormat, s.CustomTimeZoneChoice, s.CustomSpeedUnits,
						s.CustomHeightUnits, s.CustomHailUnits, s.CustomDateFormat, s.CustomCoordinateFormat));
				}
				OnPropertyChanged();
				OnPropertyChanged(nameof(AreUnitsCustom));
			}
		}

		/// <summary>The six unit pickers are free only while the Unit set is Custom (else greyed, showing the preset).</summary>
		public bool AreUnitsCustom => _settingsService.Settings.UnitSetChoice == "custom";

		private static void SaveCustomUnits(AppSettings s)
		{
			s.CustomClockFormat = s.ClockFormat;
			s.CustomTimeZoneChoice = s.TimeZoneChoice;
			s.CustomDistanceUnits = s.DistanceUnits;
			s.CustomSpeedUnits = s.SpeedUnits;
			s.CustomHeightUnits = s.HeightUnits;
			s.CustomHailUnits = s.HailUnits;
			s.CustomDateFormat = s.DateFormat;
			s.CustomCoordinateFormat = s.CoordinateFormat;
		}

		// Every unit at once (a preset, Custom's return, a reset), then ONE refresh + page push.
		private void WriteUnits(string distance, UnitSet units)
		{
			var s = _settingsService.Settings;
			s.ClockFormat = units.Clock;
			s.TimeZoneChoice = units.Zone;
			s.SpeedUnits = units.Speed;
			s.HeightUnits = units.Height;
			s.HailUnits = units.Hail;
			s.DateFormat = units.Date;
			s.CoordinateFormat = units.Coords;
			DistanceUnitIndex = Models.DistanceUnits.IndexOf(distance);
			OnUnitsChanged();
		}

		/// <summary>12-hour / 24-hour. Reads 24-hour (and the 12-hour segment is greyed) while the zone is UTC.</summary>
		public int ClockFormatIndex
		{
			get => UnitFormat.Current.Is24Hour ? 1 : 0;
			set => SetUnit(UnitChoices.Clock, value, s => s.ClockFormat, (s, t) => s.ClockFormat = t);
		}

		/// <summary>The clock picker's greyed segment: 12-hour while UTC (UTC is always 24-hour Z), else none.</summary>
		public int ClockFormatDisabledIndex => UnitFormat.Current.IsUtc ? 0 : -1;

		public int TimeZoneIndex
		{
			get => UnitChoices.Zone.IndexOf(_settingsService.Settings.TimeZoneChoice);
			set => SetUnit(UnitChoices.Zone, value, s => s.TimeZoneChoice, (s, t) => s.TimeZoneChoice = t);
		}

		public int SpeedUnitIndex
		{
			get => UnitChoices.Speed.IndexOf(_settingsService.Settings.SpeedUnits);
			set => SetUnit(UnitChoices.Speed, value, s => s.SpeedUnits, (s, t) => s.SpeedUnits = t);
		}

		public int HeightUnitIndex
		{
			get => UnitChoices.Height.IndexOf(_settingsService.Settings.HeightUnits);
			set => SetUnit(UnitChoices.Height, value, s => s.HeightUnits, (s, t) => s.HeightUnits = t);
		}

		public int HailUnitIndex
		{
			get => UnitChoices.Hail.IndexOf(_settingsService.Settings.HailUnits);
			set => SetUnit(UnitChoices.Hail, value, s => s.HailUnits, (s, t) => s.HailUnits = t);
		}

		public int DateFormatIndex
		{
			get => UnitChoices.Date.IndexOf(_settingsService.Settings.DateFormat);
			set => SetUnit(UnitChoices.Date, value, s => s.DateFormat, (s, t) => s.DateFormat = t);
		}

		public int CoordinateFormatIndex
		{
			get => UnitChoices.Coords.IndexOf(_settingsService.Settings.CoordinateFormat);
			set => SetUnit(UnitChoices.Coords, value, s => s.CoordinateFormat, (s, t) => s.CoordinateFormat = t);
		}

		/// <summary>The hint beside each picker: what that unit LOOKS like with the current pick - the result only, no words
		/// (the buttons carry the names).</summary>
		public string ClockSample => UnitFormat.Clock(SampleTime);
		public string TimeZoneSample => UnitFormat.Clock(SampleTime) + (UnitFormat.Current.IsUtc ? string.Empty : " " + LocalZoneAbbreviation());
		public string DateSample => UnitFormat.DateWeekday(SampleTime, year: true);
		public string DistanceSample => Models.DistanceUnits.Format(230_000, DistanceUnits);
		public string SpeedSample => UnitFormat.SpeedFromKt(43);
		public string HeightSample => UnitFormat.HeightFromKft(44);
		public string HailSample => UnitFormat.HailFromInches(1.75);
		public string CoordinateSample => UnitFormat.LatLon(35.333, -97.278);

		// A fixed afternoon moment, so the sample reads the same every time you look.
		private static DateTimeOffset SampleTime =>
			new DateTimeOffset(DateTime.Today.AddHours(17).AddMinutes(4), TimeZoneInfo.Local.GetUtcOffset(DateTime.Today.AddHours(17)));

		// "CST" from "Central Standard Time" (Windows has no abbreviations); a name that isn't words -> its initials anyway.
		private static string LocalZoneAbbreviation()
		{
			var zone = TimeZoneInfo.Local;
			var name = zone.IsDaylightSavingTime(SampleTime) ? zone.DaylightName : zone.StandardName;
			var letters = name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => char.IsLetter(w[0])).Select(w => char.ToUpperInvariant(w[0]));
			return string.Concat(letters);
		}

		/// <summary>Units' Restore defaults: Custom, with the shipped units (12-hour local, km, mph, kft, in, written, decimal).
		/// The saved custom picks become those defaults too.</summary>
		public void ResetUnits()
		{
			var s = _settingsService.Settings;
			s.UnitSetChoice = UnitChoices.Set.Default;
			WriteUnits(Models.DistanceUnits.Kilometers, UnitSet.Default);
			SaveCustomUnits(s);
			OnPropertyChanged(nameof(UnitSetIndex));
			OnPropertyChanged(nameof(AreUnitsCustom));
		}

		private void SetUnit(UnitFamily family, int index, Func<AppSettings, string> get, Action<AppSettings, string> set)
		{
			var token = family.FromIndex(index);
			if (string.Equals(token, get(_settingsService.Settings), StringComparison.Ordinal)) { return; }
			set(_settingsService.Settings, token); // persists (auto-save)
			OnUnitsChanged();
		}

		// UnitFormat first (its Changed re-raises every subsystem's shown texts), then the pickers + samples, then the page.
		private void OnUnitsChanged()
		{
			UnitFormat.Apply(UnitsFromSettings());
			foreach (var name in new[] { nameof(ClockFormatIndex), nameof(ClockFormatDisabledIndex), nameof(TimeZoneIndex),
				nameof(SpeedUnitIndex), nameof(HeightUnitIndex), nameof(HailUnitIndex), nameof(DateFormatIndex), nameof(CoordinateFormatIndex),
				nameof(ClockSample), nameof(TimeZoneSample), nameof(DateSample), nameof(DistanceSample), nameof(SpeedSample),
				nameof(HeightSample), nameof(HailSample), nameof(CoordinateSample) })
			{
				OnPropertyChanged(name);
			}
			if (_isMapReady) { _ = _mapService.SetDisplayUnitsAsync(UnitFormat.Current); }
		}

		// ===== Settings window tabs =======================================================================
		// The Settings window is one window with a tab strip, not the three windows (App Settings / Map
		// Controls / Dev Tools) it replaced. The SELECTED TAB lives here rather than as view state on the
		// window so it survives the window being closed and reopened, persists across launches, and can be
		// targeted from anywhere via OpenSettings().

		/// <summary>How many page slots there are (retired ones included). The clamp in <see cref="SettingsTabIndex"/>
		/// sends a saved index past the end (the old Dev page's 12, removed 2026-12-14) to the last page.</summary>
		public const int SettingsTabCount = 12;

		private int _settingsTabIndex;

		/// <summary>
		/// Which tab the Settings window shows, as an index into its strip (see <see cref="SettingsTab"/>).
		/// PERSISTED, and CLAMPED on the way in - the stored value can name a tab this build does not have
		/// (quit Debug on the dev tab, run Release), and an out-of-range index would select nothing at all.
		/// </summary>
		public int SettingsTabIndex
		{
			get => _settingsTabIndex;
			set
			{
				// RETIRED PAGES keep their enum slot (the ordinal is the saved index) but are hidden in the rail; a saved or
				// targeted one opens the page that absorbed it (all 2026-11-16): Edges -> Appearance (= the Map slot);
				// Units + Window Mode -> General (= the Startup slot).
				if (value == (int)SettingsTab.Edges) value = (int)SettingsTab.Map;
				if (value is (int)SettingsTab.Units or (int)SettingsTab.WindowMode) value = (int)SettingsTab.Startup;
			if (value == (int)SettingsTab.RadarConsole) value = (int)SettingsTab.Radar; // merged into Radar (2026-11-16)
			if (value == (int)SettingsTab.Basemap) value = (int)SettingsTab.Storage;    // merged into Storage (2026-11-16)
				var clamped = Math.Clamp(value, 0, SettingsTabCount - 1);
				if (SetProperty(ref _settingsTabIndex, clamped))
				{
					_settingsService.Settings.SettingsTabIndex = clamped;
					RefreshForSettingsTab();
				}
			}
		}

		/// <summary>Open the Settings window on a specific tab (opening it if it is closed). The one entry
		/// point for "take me to that setting" from anywhere in the app.</summary>
		public void OpenSettings(SettingsTab tab)
		{
			SettingsTabIndex = (int)tab;
			IsSettingsWindowOpen = true;
		}

		// (The Settings MAP PREVIEW - a second small map page beside the Map and Range Ring tabs - was REMOVED 2026-11-16,
		// the user's call: changes are shown on the main map instead. Its IMapService mirror went with it.)

		// ----- Settings -> Startup: what Anvil opens on (read once, by RestoreTemporalSession at map-ready) -----

		/// <summary>"Pick up where I left off" - the last session's modes + windows. PERSISTED, default on.</summary>
		public bool StartupResume
		{
			get => _settingsService.Settings.StartupResume;
			set
			{
				if (_settingsService.Settings.StartupResume == value) { return; }
				_settingsService.Settings.StartupResume = value;
				OnPropertyChanged();
				OnPropertyChanged(nameof(StartupFixed));
			}
		}

		/// <summary>"Start in..." - the inverse of <see cref="StartupResume"/>, for the second radio button.</summary>
		public bool StartupFixed
		{
			get => !StartupResume;
			set { if (value) { StartupResume = false; } }
		}

		/// <summary>The fixed starts' words (<see cref="StartupModes.Labels"/>).</summary>
		public IReadOnlyList<string> StartupModeLabels => StartupModes.Labels;

		/// <summary>Which fixed start, as the picker's index. PERSISTED as a token (<c>AppSettings.StartupMode</c>).</summary>
		public int StartupModeIndex
		{
			get => StartupModes.IndexOf(_settingsService.Settings.StartupMode);
			set
			{
				var token = StartupModes.At(value);
				if (_settingsService.Settings.StartupMode == token) { return; }
				_settingsService.Settings.StartupMode = token;
				OnPropertyChanged();
			}
		}

		// -- Settings -> General's DEFAULT column. Read from the SAME defaults a fresh AppSettings starts with (and that
		//    ResetUnits writes), so the column can't drift from what a reset - or a first run - actually gives you. --
		private static readonly AppSettings FreshSettings = new();

		/// <summary>Open in full screen (Settings -> General -> Startup). PERSISTED, default off; read ONCE at launch by
		/// MainWindow (full screen itself is never saved).</summary>
		public bool StartInFullScreen
		{
			get => _settingsService.Settings.StartInFullScreen;
			set
			{
				if (_settingsService.Settings.StartInFullScreen == value) { return; }
				_settingsService.Settings.StartInFullScreen = value;
				OnPropertyChanged();
			}
		}

		/// <summary>Startup's Restore defaults: a fresh install's start - and NO home site (the user's call: a reset clears it).</summary>
		public void ResetStartup()
		{
			StartupResume = FreshSettings.StartupResume;
			StartupModeIndex = StartupModes.IndexOf(FreshSettings.StartupMode);
			StartInFullScreen = FreshSettings.StartInFullScreen;
			SiteFavorites.LoadHomeOnLaunch = FreshSettings.LoadHomeOnLaunch;
			SiteFavorites.ClearHome();
			BasemapSetup.ShowAtLaunch = FreshSettings.ShowBasemapSetupAtLaunch;
		}

		/// <summary>Startup's "Show map setup at launch" DEFAULT (moved from the Basemap page, 2026-11-16).</summary>
		public string DefaultShowMapSetupText => FreshSettings.ShowBasemapSetupAtLaunch ? "On" : "Off";

		/// <summary>The Window section's defaults: single monitor (the only mode built) and every window's default spot. Its own
		/// Restore defaults button is greyed until there is a second mode; Reset all General settings runs this.</summary>
		public void ResetWindow()
		{
			MonitorModeIndex = (int)MonitorMode.Single;
			ResetWindowPositions();
		}

		/// <summary>Raised by <see cref="ResetWindowPositions"/>: the host puts the windows that are open back now.</summary>
		public event EventHandler? WindowPositionsReset;

		/// <summary>Forgets where every separate window was left, so each opens in its default spot and size again.</summary>
		public void ResetWindowPositions()
		{
			_settingsService.Settings.WindowPlacements = new();
			WindowPositionsReset?.Invoke(this, EventArgs.Empty);
		}

		/// <summary>"Reset all General settings": every section's Restore defaults at once (asked first, by the page).</summary>
		public void ResetGeneral()
		{
			ResetStartup();
			ResetUnits();
			ResetWindow();
		}

		/// <summary>Window's Restore defaults is live only once a second mode exists to reset FROM.</summary>
		public bool CanResetWindow => IsMultiMonitorModeBuilt;

		public string DefaultStartInFullScreenText => FreshSettings.StartInFullScreen ? "On" : "Off";
		public string DefaultUnitSetText => UnitChoices.Set.Labels[UnitChoices.Set.IndexOf(FreshSettings.UnitSetChoice)];
		public string DefaultDateText => UnitChoices.Date.Labels[UnitChoices.Date.IndexOf(UnitSet.Default.Date)];
		public string DefaultCoordinateText => UnitChoices.Coords.Labels[UnitChoices.Coords.IndexOf(UnitSet.Default.Coords)];

		public string DefaultStartupResumeText => FreshSettings.StartupResume ? "Where I left off" : "A fixed start";
		public string DefaultStartupModeText => StartupModes.Labels[StartupModes.IndexOf(FreshSettings.StartupMode)];
		public string DefaultHomeSiteText => "None";
		public string DefaultLoadHomeOnLaunchText => FreshSettings.LoadHomeOnLaunch ? "On" : "Off";
		public string DefaultClockText => UnitChoices.Clock.Labels[UnitChoices.Clock.IndexOf(UnitSet.Default.Clock)];
		public string DefaultTimeZoneText => UnitChoices.Zone.Labels[UnitChoices.Zone.IndexOf(UnitSet.Default.Zone)];
		public string DefaultDistanceText => Models.DistanceUnits.Labels[Models.DistanceUnits.IndexOf(FreshSettings.DistanceUnits)];
		public string DefaultSpeedText => UnitChoices.Speed.Labels[UnitChoices.Speed.IndexOf(UnitSet.Default.Speed)];
		public string DefaultHeightText => UnitChoices.Height.Labels[UnitChoices.Height.IndexOf(UnitSet.Default.Height)];
		public string DefaultHailText => UnitChoices.Hail.Labels[UnitChoices.Hail.IndexOf(UnitSet.Default.Hail)];
		public string DefaultMonitorModeText => MonitorModeLabels[0];
		public string DefaultWindowPositionsText => "Default spots";

		// -- Settings -> Radar (Radar + Radar Console merged, 2026-11-16): each section's Restore defaults + the DEFAULT column.
		//    Important: Lives HERE, not on RadarViewModel: the live-polling members there are the sealed engine's live-poll code, so
		//    this only CALLS their public setters. Defaults = a fresh AppSettings (the same values a first run gets). --

		/// <summary>Live polling's Restore defaults: regime-aware, 30 s fixed interval.</summary>
		public void ResetLivePolling()
		{
			Radar.LivePollingModeIndex = FreshSettings.RegimeAwarePolling ? 0 : 1;
			Radar.RefreshIntervalIndex = Array.IndexOf(Radar.LivePollIntervalLabels.ToArray(), $"{FreshSettings.LivePollSeconds} s");
		}

		/// <summary>Memory's Restore defaults: the recommended quarter of RAM (was "Use recommended").</summary>
		public void ResetRadarMemory() => Radar.Memory.UseRecommended();

		/// <summary>Site keys' Restore defaults.</summary>
		public void ResetSiteKeys()
		{
			Radar.HideOtherSitesWhileLoaded = FreshSettings.HideOtherSitesWhileLoaded;
			SiteFavorites.ShowOnlyFavoritesOnMap = FreshSettings.ShowOnlyFavoriteSites;
			SiteReturns.IsShown = FreshSettings.ShowSiteReturns;
			Radar.RevealSitesNearCursor = FreshSettings.RevealSitesNearCursor;
		}

		/// <summary>Scrubber's Restore defaults: the style a first run draws.</summary>
		public void ResetScrubber() => Radar.ScrubberStyleIndex = ScrubberStyles.IndexOf(FreshSettings.ScrubberStyle);

		/// <summary>"Reset all Radar settings": every Radar section's Restore defaults (asked first, by the page).</summary>
		public void ResetRadarPage()
		{
			ResetLivePolling();
			ResetRadarMemory();
			ResetSiteKeys();
			ResetScrubber();
			Radar.HatchLook.RestoreDefaults();
		}

		// -- Settings -> Rings & Ruler (was Radar Range Ring, 2026-11-16). The ring cards reset through RangeRings; the ruler's
		//    anchor lives on RadarViewModel's overlays (not engine), so its card's reset is here. --

		/// <summary>Ruler card's Restore defaults: from the radar site, the shipped knob size.</summary>
		public void ResetRuler()
		{
			Radar.RulerAnchorIndex = RulerAnchors.IndexOf(FreshSettings.RulerAnchor);
			Radar.RangeRings.KnobSize = RingKnobSize.Default;
		}

		/// <summary>"Reset all Rings &amp; Ruler settings": every card's Restore defaults (asked first, by the page).</summary>
		public void ResetRingsPage()
		{
			var rings = Radar.RangeRings;
			rings.ResetWhichRings();
			rings.Outline.RestoreDefaults();
			rings.Velocity.RestoreDefaults();
			rings.Distance.RestoreDefaults();
			rings.ResetLabels();
			ResetRuler();
		}

		public string DefaultRulerAnchorText => Radar.RulerAnchorLabels[RulerAnchors.IndexOf(FreshSettings.RulerAnchor)];

		public string DefaultLivePollingModeText => Radar.LivePollingModeLabels[FreshSettings.RegimeAwarePolling ? 0 : 1];
		public string DefaultLivePollIntervalText => $"{FreshSettings.LivePollSeconds} s";
		public string DefaultRadarMemoryText => $"{Radar.Memory.RecommendedGb:0.#} GB (¼ of RAM)";
		public string DefaultHideOtherSitesText => FreshSettings.HideOtherSitesWhileLoaded ? "On" : "Off";
		public string DefaultFavoritesOnlyText => FreshSettings.ShowOnlyFavoriteSites ? "On" : "Off";
		public string DefaultSiteReturnsText => FreshSettings.ShowSiteReturns ? "On" : "Off";
		public string DefaultRevealSitesText => FreshSettings.RevealSitesNearCursor ? "On" : "Off";
		public string DefaultScrubberStyleText => ScrubberStyles.Labels[ScrubberStyles.IndexOf(FreshSettings.ScrubberStyle)];
		public string DefaultHatchColorText => "Accent";
		public string DefaultHatchSpacingText => $"{HatchScrubberLook.DefaultSpacing:0} px";
		public string DefaultHatchWeightText => $"{HatchScrubberLook.DefaultWeight:0.0} px";
		public string DefaultHatchOpacityText => $"{HatchScrubberLook.DefaultOpacity:0}%";

		/// <summary>Refresh whatever the current tab shows live. Called when the window opens AND when the tab
		/// changes, because either one can be the moment a live readout first becomes visible. Important: Keep this
		/// cheap and tab-scoped - it runs on every tab click.</summary>
		private void RefreshForSettingsTab()
		{
			if (!_isSettingsWindowOpen) return;
			if (_settingsTabIndex == (int)SettingsTab.Storage)
			{
				_ = Storage.RefreshAsync();
			}
		}

		/// <summary>The five bundled basemaps, in picker order.</summary>
		public IReadOnlyList<MapStyle> AvailableStyles { get; }

		/// <summary>
		/// The app's look (Services/Theme): the theme CHOICE, the DRAWN theme, Windows' light or dark and the backdrop.
		/// Settings -> Appearance binds its Theme and Backdrop pickers here; the view feeds Windows' mode into it.
		/// </summary>
		public IThemeService Theme { get; }

		/// <summary>Settings -> Appearance's DEFAULT column: a fresh install follows Windows.</summary>
		public string DefaultThemeName => "System";

		/// <summary>Settings -> Appearance's DEFAULT column for Basemap: no fixed map - it follows the theme.</summary>
		public string DefaultBasemapText => "The theme's";

		/// <summary>Settings -> Appearance's DEFAULT column for Backdrop.</summary>
		public string DefaultBackdropName => BackdropChoice.None.DisplayName;

		/// <summary>Settings -> Appearance's DEFAULT column for Water tint.</summary>
		public string DefaultWaterTintText => $"{ThemeService.DefaultWaterTint}%";

		/// <summary>Theme's Restore defaults: System, the basemap back to following the theme, no backdrop and the default
		/// water tint.</summary>
		public void ResetTheme()
		{
			var wasSystem = Theme.SelectedChoice?.FollowsSystem == true;
			Theme.RestoreDefaults();   // a NEW choice brings the drawn theme's own basemap (OnDrawnThemeChanged)
			if (wasSystem)
			{
				// Already System, so no new choice: only a Basemap override can differ - put it back to the theme's own.
				SelectedStyle = AvailableStyles.FirstOrDefault(s => s.Id == SelectedTheme?.MapStyleId) ?? _selectedStyle;
			}
		}

		/// <summary>"Reset all Appearance settings": every Appearance section's Restore defaults (asked first, by the page).</summary>
		public void ResetAppearance()
		{
			ResetTheme();
		}

		/// <summary>
		/// The DRAWN visual identity - the chrome palette and the basemap under it (<see cref="IThemeService.DrawnTheme"/>).
		/// The view watches this to set the WinUI palette everything else derives from (see MainWindow).
		/// </summary>
		/// <remarks>
		/// Setting it means "choose this fixed theme" (<see cref="IThemeService.ChooseFixed"/>), which is what gets saved.
		/// Important: <see cref="OnDrawnThemeChanged"/> DELIBERATELY BYPASSES <see cref="SelectedStyle"/>'s SETTER. A theme owns its
		/// basemap, so the field is assigned directly and the style is pushed as part of ONE
		/// <c>ApplyThemeAsync</c> call rather than a second, independent style push.
		/// Important: Pre-ready changes are not pushed; <see cref="OnMapsReadyAsync"/> replays the current pair.
		/// </remarks>
		public AppTheme SelectedTheme
		{
			get => Theme.DrawnTheme!;
			set
			{
				if (value is not null) { Theme.ChooseFixed(value); }
			}
		}

		// The drawn theme changed. A new CHOICE ends any Basemap override (the theme brings its own map); a Windows flip
		// keeps a basemap the user picked and otherwise moves to the new theme's own.
		private void OnDrawnThemeChanged(object? sender, DrawnThemeChangedEventArgs e)
		{
			var theme = e.Theme;
			if (theme is null) { return; }
			if (e.ByChoice) { _settingsService.Settings.BasemapStyleId = ""; }
			var pinned = !string.IsNullOrEmpty(_settingsService.Settings.BasemapStyleId);

			// The theme's basemap, resolved the same way the constructor does. A theme naming a style that isn't in the
			// list keeps the current one rather than blanking the map.
			var style = pinned ? _selectedStyle : AvailableStyles.FirstOrDefault(s => s.Id == theme.MapStyleId) ?? _selectedStyle;
			var themeChanged = !ReferenceEquals(e.Previous, theme);
			var styleChanged = !ReferenceEquals(_selectedStyle, style);
			if (styleChanged)
			{
				_selectedStyle = style;         // Important: field, not the property - see SelectedTheme's remarks
				OnPropertyChanged(nameof(SelectedStyle));
			}
			if (themeChanged) { OnPropertyChanged(nameof(SelectedTheme)); }

			if (_isMapReady && style is not null && (themeChanged || styleChanged))
			{
				_ = _mapService.ApplyThemeAsync(theme, style);
			}
		}

		/// <summary>The region the main, full-window map is framed on.</summary>
		public MapRegion? MainRegion => _mainRegion;

		// NOTE: the old left/right tool-window docks (and the abandoned drag-dock direction) are gone;
		// the UI is now the bottom OverlayBar (Controls/OverlayBar) + section controls. The bar's
		// show/hide state is pure view state on the control, not here.



		/// <summary>"Fit to view": frames the current region of interest (the isolated state, else CONUS)
		/// into view. Invoked by the Map Controls window's Fit-to-view button. No-op until the map is ready.</summary>
		public Task FitToViewAsync()
		{
			FitToViewRequested?.Invoke(this, EventArgs.Empty); // NATIVE-MAP (bolt-on): the native map frames too
			return _isMapReady ? _mapService.FitMapToViewAsync() : Task.CompletedTask;
		}

		/// <summary>NATIVE-MAP (bolt-on): raised by <see cref="FitToViewAsync"/>, so the native map frames the same region
		/// (Map/MapOverlays/MapOverlayStates.cs).</summary>
		public event EventHandler? FitToViewRequested;

		/// <summary>"Reset north": animates the map's bearing and pitch back to 0 (north up, flat), undoing a
		/// right-click-drag rotate/tilt. Invoked by the Map Controls window's Reset-north button. No-op until
		/// the map is ready.</summary>
		public Task ResetOrientationAsync()
		{
			ResetOrientationRequested?.Invoke(this, EventArgs.Empty); // NATIVE-MAP (bolt-on): the map service's command is empty since the page went
			return _isMapReady ? _mapService.ResetMapOrientationAsync() : Task.CompletedTask;
		}

		/// <summary>NATIVE-MAP (bolt-on): raised by <see cref="ResetOrientationAsync"/>, so the native map turns back to north
		/// up and flat (Map/MapOverlays/MapOverlayStates.cs).</summary>
		public event EventHandler? ResetOrientationRequested;

		public MapStyle? SelectedStyle
		{
			get => _selectedStyle;
			set
			{
				if (ReferenceEquals(_selectedStyle, value))
				{
					return;
				}

				_selectedStyle = value;
				OnPropertyChanged();

				// PERSISTED: the theme's own basemap is stored as "" (= follow the theme), any other as its id.
				if (value is not null)
				{
					_settingsService.Settings.BasemapStyleId = value.Id == SelectedTheme?.MapStyleId ? "" : value.Id;
				}

				// Only push a style change once the map can receive it. Pre-ready
				// selections are stored and applied later by OnMapsReadyAsync.
				if (_isMapReady && value is not null)
				{
					_ = _mapService.ApplyStyleAsync(value);
				}
			}
		}

		// -- Basemap TILE SOURCE (offline PMTiles vs online tiles) ----------------------------------
		// Orthogonal to SelectedStyle, and deliberately so: the bundled styles are Protomaps-SCHEMA
		// styles whose only tie to the offline file is one source url, so every style renders identically
		// against either source. That is why this is a source switch rather than a second set of styles.
		// Offline is the DEFAULT and the fallback: an online config that can't work (no API key) is
		// ignored rather than obeyed, so the map is never left blank.

		// -- The OFFLINE half of the source pair: which folder holds the ~29 GB PMTiles archive. ------
		// Important: Changing it needs a RESTART and that is not a papercut we can design away: the mapdata host is
		// mapped once, in MainWindow's WebView bootstrap, before any page loads. So this pair is
		// "folder + status + a line telling you to restart", not a live switch like the online URL beside it.
		// Important: This replaced Dialogs/SettingsDialog, a ContentDialog that did the same job and that NOTHING
		// opened - its caller was lost in a UI rewrite, which left Desktop placement the only way to load a
		// basemap and made a missing file look like a broken build. Keep the control HERE, in one place:
		// the dialog was deleted rather than kept alongside, so the two can never drift.

		/// <summary>The EFFECTIVE basemap folder (the persisted one, else the resolved Desktop default).</summary>
		public string MapDataFolder => _settingsService.MapDataFolder;

		/// <summary>Whether the basemap archive is actually in <see cref="MapDataFolder"/> - the difference
		/// between "configured" and "working". A missing file draws a dark map with no error, so this line
		/// is the only place the app admits it.</summary>
		public string MapDataStatus => _settingsService.MapDataFilePresent()
			? $"Found {_settingsService.MapDataFileName}."
			: $"No {_settingsService.MapDataFileName} in this folder — the basemap will be blank.";

		/// <summary>Whether the persisted folder is unset, i.e. the effective one came from the Desktop
		/// walk. Worth saying out loud: it is a GUESS, and the reason a fresh install can look broken.</summary>
		public bool IsMapDataFolderDefault =>
			string.IsNullOrWhiteSpace(_settingsService.Settings.MapDataFolder);

		/// <summary>Points the basemap at <paramref name="folder"/> (persisted immediately; drawn at once - MainWindow
		/// re-points the map). Ignores a blank path - the picker returns null when the user cancels.</summary>
		public void SetMapDataFolder(string? folder)
		{
			if (string.IsNullOrWhiteSpace(folder) || _settingsService.Settings.MapDataFolder == folder)
			{
				return;
			}

			// Picking a folder here is the older usa_full.pmtiles route - it replaces a map setup choice, never fights it.
			_settingsService.Settings.BasemapFilePath = "";
			_settingsService.Settings.MapDataFolder = folder; // auto-persists; OnBasemapSettingChanged raises the rest
		}

		// The settings behind the basemap moved (from anywhere): raise what reads them, and push a tile source change.
		private void OnBasemapSettingChanged(object? sender, PropertyChangedEventArgs e)
		{
			switch (e.PropertyName)
			{
				case nameof(AppSettings.MapDataFolder):
				case nameof(AppSettings.BasemapFilePath):
					OnPropertyChanged(nameof(MapDataFolder));
					OnPropertyChanged(nameof(MapDataStatus));
					OnPropertyChanged(nameof(IsMapDataFolderDefault));
					break;
				case nameof(AppSettings.UseOnlineTiles):
				case nameof(AppSettings.OnlineTilesUrl):
					OnPropertyChanged(nameof(UseOnlineTiles));
					OnPropertyChanged(nameof(OnlineTilesUrl));
					OnPropertyChanged(nameof(CanUseOnlineTiles));
					OnPropertyChanged(nameof(IsOnlineTilesActive));
					OnPropertyChanged(nameof(TileSourceStatus));
					// A new URL only matters to a map that's ONLINE; the switch itself always re-points.
					if (e.PropertyName == nameof(AppSettings.UseOnlineTiles) || UseOnlineTiles) PushTileSource();
					break;
			}
		}

		/// <summary>
		/// Stream basemap tiles from <see cref="OnlineTilesUrl"/> instead of the bundled offline PMTiles
		/// file. Persisted; default off. Has no effect while <see cref="CanUseOnlineTiles"/> is false.
		/// </summary>
		public bool UseOnlineTiles
		{
			get => _settingsService.Settings.UseOnlineTiles;
			set => _settingsService.Settings.UseOnlineTiles = value; // auto-persists; OnBasemapSettingChanged raises + pushes
		}

		/// <summary>
		/// Where online tiles come from - a Protomaps-schema TileJSON endpoint, a <c>{z}/{x}/{y}</c>
		/// template, or a remote <c>pmtiles://</c> archive. Persisted; defaults to the Protomaps API URL,
		/// which needs an API key appended before it can be used.
		/// </summary>
		public string OnlineTilesUrl
		{
			get => _settingsService.Settings.OnlineTilesUrl;
			set
			{
				// auto-persists; OnBasemapSettingChanged raises + re-points a live map (a no-op change raises nothing)
				_settingsService.Settings.OnlineTilesUrl = (value ?? "").Trim();
			}
		}

		/// <summary>
		/// Whether <see cref="OnlineTilesUrl"/> is usable. The Protomaps default ships WITHOUT a key (we
		/// can't supply one), and a keyless URL renders nothing - so a bare <c>key=</c> reads as
		/// not-yet-configured rather than being pushed to the map and blanking it.
		/// </summary>
		public bool CanUseOnlineTiles => OnlineTileUrls.IsUsable(OnlineTilesUrl);

		/// <summary>The EFFECTIVE tile source: online only when it's both selected and usable. Read by the
		/// view host to frame the launch page on the right source, and by <see cref="PushTileSource"/>.</summary>
		public bool IsOnlineTilesActive => UseOnlineTiles && CanUseOnlineTiles;

		/// <summary>One-line readout under the tile-source controls - which source is actually in use, and
		/// why, when the selection and the effective source disagree.</summary>
		public string TileSourceStatus =>
			!UseOnlineTiles ? "Offline — the bundled PMTiles basemap. No network needed." :
			!CanUseOnlineTiles ? "Add your API key to the URL above; still using the offline basemap." :
			"Online — tiles stream from the URL above. Same styles, same look.";

		// Push the effective source to the page. Pre-ready changes need no push: the page is launched with
		// the source in its URL (MainWindow.BuildMapUrl), so it builds the first map on the right one
		// instead of flipping - and re-applying here would cost a needless setStyle + overlay re-add.
		private void PushTileSource()
		{
			if (_isMapReady)
			{
				_ = _mapService.SetTileSourceAsync(IsOnlineTilesActive, OnlineTilesUrl);
			}
		}



		/// <summary>
		/// Called by the view once the map page has fired its 'load' event. Enables live
		/// style switching and shows the initially-selected outlook.
		/// </summary>
		public async Task OnMapsReadyAsync()
		{
			_isMapReady = true;

			// The page loaded the selected THEME and style via its URL, so the first paint is already
			// right; this replays a change made in the gap before the map was ready (idempotent when
			// unchanged). Important: One call, not a theme push AND a style push - ApplyThemeAsync carries both,
			// in the order the page needs them. See SelectedTheme.
			if (_selectedStyle is not null)
			{
				await _mapService.ApplyThemeAsync(SelectedTheme, _selectedStyle);
			}

			// The page formats its own distance readouts, and defaults to kilometres - push the persisted
			// unit before any subsystem can draw one, or a user who chose miles sees km until they touch it.
			await _mapService.SetDistanceUnitsAsync(DistanceUnits);
			await _mapService.SetDisplayUnitsAsync(UnitFormat.Current);

			// The Outlook Discussion's "are you in the risk area" line: Windows location, asked ONCE per app run.
			_ = LocateForOutlookAsync();

			// Before any overlay is added, so the first one lands in the user's order.
			PushOverlayOrder();

			// Hand off subsystem startup: outlook (startup overlay + progress), watches (source + toggle),
			// and radar (site markers, offline-status loop, radar progress bar). Markers has no startup
			// work - just flip its readiness so user-driven locate/marker pushes are allowed.
			// Important: Every step is AWAITED IN ORDER, and the docked sections + the home radar come only after the last - so a
			// step must never wait on the NETWORK (fire its fetch detached). A storm-report fetch here held launches for up to
			// 22.8 s (2026-10-10). Each step is TIMED, and the slow ones are named in the log ("Map-ready startup").
			Markers.SetMapReady();
			var clock = System.Diagnostics.Stopwatch.StartNew();
			var slow = new List<string>();
			async Task Step(string name, Func<Task> run)
			{
				var at = clock.ElapsedMilliseconds;
				await run();
				var ms = clock.ElapsedMilliseconds - at;
				if (ms >= SlowStartupStepMs) slow.Add($"{name} {ms} ms");
			}
			await Step("outlook", Outlook.OnMapsReadyAsync);
			await Step("watches", Watches.OnMapsReadyAsync);
			await Step("warnings", Warnings.OnMapsReadyAsync);
			await Step("radar", Radar.OnMapsReadyAsync);
			await Step("past outlook", PastOutlook.OnMapsReadyAsync);
			await Step("storm reports", StormReports.OnMapsReadyAsync);
			await Step("damage surveys", DamageSurveys.OnMapsReadyAsync); // no Shutdown: it has no loop
			await Step("storm cells", StormCells.OnMapsReadyAsync);
			await Step("past alerts", PastAlerts.OnMapsReadyAsync); // no Shutdown: it has no loop
			await Step("discussions", Discussions.OnMapsReadyAsync);
			await Step("tropical", Tropical.OnMapsReadyAsync);
			await Step("short range", ShortRange.OnMapsReadyAsync); // no network here: a frame waits for the run check
			await Step("isolation", StateIso.OnMapsReadyAsync);
			await Step("basemap", Basemap.OnMapsReadyAsync); // after isolation, so a hidden map repaints the mask blank
			RadarNws.Start(); // the launch NWS status check - fire-and-forget, it touches no map
			// The modes that were on last run. BEFORE the home-site launch: a restored PastCast means "replay", and
			// SiteFavorites skips starting a live loop in that case. Their PANES are held - ShowLaunchPanesAsync, below
			// (LAUNCH WINDOWS).
			await Step("temporal session", () => { RestoreTemporalSession(deferPanes: true); return Task.CompletedTask; });
			// Important: AFTER the restore: a restored PastCast runs no site check, and started before it, the live pass showed in
			// the bar for a moment before PastCast came back (RadarViewModel.StartSiteChecks).
			Radar.StartSiteChecks();
			_startupLog.LogInformation("Map-ready startup: {Ms} ms to the home site{Slow} (debugger {Debugger})", clock.ElapsedMilliseconds,
				slow.Count == 0 ? "" : " — slow: " + string.Join(", ", slow),
				System.Diagnostics.Debugger.IsAttached ? "attached" : "not attached");
			// LAST: load-home-on-launch flies the camera, and an isolation replay above would override it.
			await SiteFavorites.OnMapsReadyAsync();
			SiteReturns.OnMapsReady(); // after the home site is picked: it waits for that site's first picture
			// After the home site is picked, so it can wait for that loop's first frame. Not awaited: map-ready is done.
			_ = ShowLaunchPanesAsync();
		}

		/// <summary>A map-ready step at least this slow is named in the startup log line.</summary>
		private const int SlowStartupStepMs = 250;

		/// <summary>
		/// Called by the view from the main window's Closed: stops every app-lifetime background loop the
		/// subsystems own. The mirror of <see cref="OnMapsReadyAsync"/> - that one hands out startup, this
		/// one takes it back - and the fan-out list is the same one, so a subsystem added to that method
		/// should be added here too.
		/// </summary>
		/// <remarks>
		/// Important: WHY THIS EXISTS. These loops (SPC refreshes, the two 1 s progress ticks, the 10-min site-status
		/// sweep) were started and never stopped: they were awaited from the UI thread, so their
		/// continuations resume on the window's DispatcherQueue, and every one of them ends in
		/// OnPropertyChanged or a map push. After Closed that is a notification into a XAML tree being torn
		/// down and a script call into a dead WebView. MainWindow already carries a scar from the same
		/// family - see its _isClosed latch, which exists because a teardown layout pass reached the native
		/// window after it was gone.
		/// Important: HOUSEKEEPING, NOT A CRASH FIX - do not cite it as one. It was written while chasing the
		/// debugger-only shutdown dialog, which turned out to be Visual Studio's XAML tooling and nothing of
		/// ours (see the gotcha in CLAUDE.md). The process exits seconds later either way, so what this buys
		/// is a clean teardown, not a fixed symptom.
		/// Important: Cancellation lands at loop BOUNDARIES: a cycle already in flight finishes. It cannot start
		/// another one.
		/// </remarks>
		public void Shutdown()
		{
			_shuttingDown = true; // from here on, nothing that switches off is a user choice - see Temporal SESSION

			Radar.Shutdown();
			Outlook.Shutdown();
			Watches.Shutdown();
			Warnings.Shutdown();
			StormReports.Shutdown();
			StormCells.Shutdown();
			SiteReturns.Shutdown();
			Discussions.Shutdown();
			Tropical.Shutdown();
			ShortRange.Shutdown();
			LiveFeed.Shutdown();
			RadarNws.Shutdown();
			SiteUsage.Shutdown(); // bank the running site-hours stretch
		}
	}
}
