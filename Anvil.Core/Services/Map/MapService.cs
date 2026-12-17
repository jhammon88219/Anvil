using System.Collections.Generic;
using System.Threading.Tasks;
using Anvil.Models;

namespace Anvil.Services
{
	/// <summary>
	/// Default <see cref="IMapService"/>: the view models' map commands, kept as the MIRRORS the native map draws from
	/// (<see cref="Markers"/>, <see cref="Outlook"/>, <see cref="Scope"/>, <see cref="ModelField"/>, <see cref="Radar"/>).
	/// </summary>
	/// <remarks>
	/// Every command used to also run a script in the MapLibre page. That page was archived with radar engine V1
	/// (2026-12-04, Archive/RadarEngineV1) and its script calls were removed here. A command that ONLY ran a script is now
	/// an empty <c>Task.CompletedTask</c>, kept so its callers (many in the sealed radar fence) still compile; dropping
	/// those methods and their call sites is a later pass, listed in Archive/RadarEngineV1/README.md.
	/// </remarks>
	public sealed class MapService : IMapService
	{
		private static readonly Task Done = Task.CompletedTask;

		public MapService() { }

		/// <summary>The radar-site keys, location reticle and search pin the native map draws. See <see cref="MapMarkersMirror"/>.</summary>
		public MapMarkersMirror Markers { get; } = new();

		/// <summary>The SPC outlook the native map draws. See <see cref="MapOutlookMirror"/>.</summary>
		public MapOutlookMirror Outlook { get; } = new();

		/// <summary>The range rings and ruler the native map draws. See <see cref="MapScopeMirror"/>.</summary>
		public MapScopeMirror Scope { get; } = new();

		/// <summary>The model field the native map draws. See <see cref="MapModelFieldMirror"/>.</summary>
		public MapModelFieldMirror ModelField { get; } = new();

		/// <summary>Radar engine V2's view of the radar loop. See <see cref="MapRadarMirror"/>.</summary>
		public MapRadarMirror Radar { get; } = new();

		// -- Commands the native map reads another way (or not at all): empty since the page went --

		public Task ApplyStyleAsync(MapStyle style) => Done;
		public Task ApplyThemeAsync(AppTheme theme, MapStyle style) => Done;
		public Task SetBasemapAsync(bool hidden, IReadOnlyList<string> offGroups) => Done;
		public Task SetTileSourceAsync(bool online, string tilesUrl) => Done;
		public Task SetMapFileAsync(string fileName) => Done;
		public Task SetPaneLayoutAsync(int columns, int rows, int gutterPx) => Done;

		public Task SetWatchSourceAsync(string url) => Done;
		public Task SetWatchesVisibleAsync(bool visible) => Done;
		public Task SetWatchKindsAsync(bool tornado, bool severe, bool flood) => Done;
		public Task SetWatchesOpacityAsync(double opacity) => Done;

		public Task SetWarningSourceAsync(string url) => Done;
		public Task SetWarningsVisibleAsync(bool visible) => Done;
		public Task SetWarningKindsAsync(bool tornado, bool severe, bool flashFlood, bool marine) => Done;
		public Task FocusStormReportAsync(string kind, string time, double lon, double lat) => Done;
		public Task SetWarningsOpacityAsync(double opacity) => Done;

		public Task SetStormReportsSourceAsync(string url) => Done;
		public Task SetStormReportKindsAsync(bool tornado, bool wind, bool hail) => Done;
		public Task SetStormReportsOpacityAsync(double opacity) => Done;
		public Task ClearStormReportsAsync() => Done;
		public Task SetOverlayOrderAsync(IReadOnlyList<string> topFirst) => Done;

		public Task SetDamageSurveysSourceAsync(string url) => Done;
		public Task SetDamageSurveyKindsAsync(bool areas, bool tracks, bool points) => Done;
		public Task SetDamageSurveysOpacityAsync(double opacity) => Done;
		public Task ClearDamageSurveysAsync() => Done;

		public Task SetStormCellsSourceAsync(string url) => Done;
		public Task SetStormCellKindsAsync(bool tracks, bool tvs, bool meso, bool hail) => Done;
		public Task SetStormCellScanAsync(long? scanMs) => Done;
		public Task SetStormCellsOpacityAsync(double opacity) => Done;
		public Task ClearStormCellsAsync() => Done;

		public Task SetPastAlertSourceAsync(string kind, string url) => Done;
		public Task SetPastAlertVisibleAsync(string kind, bool visible) => Done;
		public Task SetPastAlertOpacityAsync(string kind, double opacity) => Done;
		public Task SetPastAlertKindsAsync(string kind, bool tornado, bool severe, bool flashFlood, bool marine) => Done;
		public Task SetPastAlertTimeAsync(long? timeMs) => Done;

		public Task SetDiscussionsSourceAsync(string url) => Done;
		public Task SetDiscussionKindsAsync(string kindIds) => Done;
		public Task SetDiscussionTimeAsync(long? timeMs) => Done;
		public Task SetDiscussionsOpacityAsync(double opacity) => Done;
		public Task SetDiscussionSelectedAsync(string key) => Done;
		public Task FocusDiscussionAsync(string key) => Done;
		public Task ClearDiscussionsAsync() => Done;

		public Task SetTropicalSourceAsync(string url) => Done;
		public Task SetTropicalKindsAsync(string productIds) => Done;
		public Task SetTropicalTimeAsync(long? timeMs) => Done;
		public Task SetTropicalOpacityAsync(double opacity) => Done;
		public Task ClearTropicalAsync() => Done;

		public Task ForgetRadarDecodesAsync() => Done; // engine V2 keeps no decode past its loop
		public Task PrewarmRadarAsync() => Done;
		public Task SetDisplayUnitsAsync(Models.UnitSet units) => Done;
		public Task SetMapBlurAsync(double px) => Done; // the page's blur; the loop gate's acrylic (LoopHoldingGate.xaml) does it now
		public Task SetSiteRevealAsync(bool on) => Done;
		public Task SetRadarSiteAccentAsync(string borderColor, string glowColor) => Done; // page-only halo, a follow-up

		public Task SetStateIsolationAsync(bool armed) => Done;
		public Task SelectIsolatedStateAsync(string name) => Done;
		public Task ClearStateIsolationAsync() => Done;
		public Task SetConusIsolationAsync(bool on) => Done;
		public Task FitMapToViewAsync() => Done;
		public Task ResetMapOrientationAsync() => Done;
		public Task FlyToAsync(double longitude, double latitude, double zoom) => Done;

		// -- SPC outlook -> Outlook --

		public Task ShowOutlookAsync(SpcOutlookProduct product) { Outlook.Show(product.LocalUrl); return Done; }
		public Task ClearOutlookAsync() { Outlook.Clear(); return Done; }
		public Task SetOutlookOpacityAsync(double opacity) { Outlook.SetOpacity(opacity); return Done; }
		public Task SetOutlookHatchingAsync(bool visible, double opacity) { Outlook.SetHatching(visible, opacity); return Done; }

		// -- Model field -> ModelField --

		public Task SetModelFieldAsync(string descriptorJson) { ModelField.SetField(descriptorJson); return Done; }
		public Task SetModelFieldOpacityAsync(double opacity) { ModelField.SetOpacity(opacity); return Done; }
		public Task ClearModelFieldAsync() { ModelField.Clear(); return Done; }
		public Task SetModelFieldPanesAsync(IReadOnlyList<int>? panes) { ModelField.SetPanes(panes); return Done; }

		// -- Radar loop -> Radar (engine V2 draws and reports from it) --

		public Task BeginRadarLoopAsync(RadarSite site, int expectedFrames) { Radar.BeginLoop(site.Latitude, site.Longitude, expectedFrames); return Done; }
		public Task AddRadarFrameAsync(string localUrl, int index) { Radar.AddFrame(localUrl, index); return Done; }
		public Task ShowRadarFrameAsync(int index) { Radar.ShowFrame(index); return Done; }
		public Task RemapRadarFramesAsync(int newCount, string mappingJson) { Radar.Remap(newCount, mappingJson); return Done; }
		public Task RetileRadarLoopAsync(int count) { Radar.Retile(count); return Done; }
		public Task ClearRadarAsync() { Radar.Clear(); return Done; }
		public Task SetRadarOpacityAsync(double opacity) { Radar.SetOpacity(opacity); return Done; }
		public Task SetRadarProductAsync(int paneIndex, string product) { Radar.SetProduct(paneIndex, product); return Done; }
		public Task SetRadarPaneTiltAsync(int paneIndex, float? tilt) { Radar.SetPaneTilt(paneIndex, tilt); return Done; }
		public Task SetRadarTiltFramesAsync(float tilt, IReadOnlyList<string?> urls) { Radar.SetTiltFrames(tilt, urls); return Done; }
		public Task PrefetchRadarVelocityAsync() { Radar.PrefetchVelocity(); return Done; }
		public Task ComputeStormMotionAsync(IReadOnlyList<string> tiltUrls) { Radar.ComputeStormMotion(tiltUrls); return Done; }
		public Task WatchRadarPaintAsync(int index) { Radar.WatchPaint(index); return Done; }
		public Task SetRadarInspectAsync(bool enabled) { Radar.SetInspecting(enabled); return Done; }

		public Task SetStormMotionAsync(double speedMs, double directionDeg, string source, int levels, double topM, string tier)
		{
			Radar.SetExternalStormMotion(new RadarExternalMotion(speedMs, directionDeg, source, levels, topM, tier));
			return Done;
		}

		// -- Range rings and ruler -> Scope --

		public Task SetRangeRulerAsync(bool enabled) { Scope.SetRuler(enabled); return Done; }
		public Task SetDistanceUnitsAsync(string unit) { Scope.SetUnits(unit); return Done; }
		public Task SetScopeColorAsync(string hex) { Scope.SetScopeColor(Models.ScopeColors.Normalize(hex)); return Done; }
		public Task SetRangeRingStyleAsync(string styleJson) { Scope.SetStyle(styleJson); return Done; }

		public Task SetRangeRulerAnchorAsync(bool fromLocation, bool hasLocation, double lng, double lat)
		{
			Scope.SetRulerAnchor(fromLocation, hasLocation, lng, lat);
			return Done;
		}

		public Task SetRangeRingsAsync(bool visible, bool reflectivity, bool velocity, bool distance, int distanceSpacing, bool siteRing)
		{
			Scope.SetRings(visible, reflectivity, velocity, distance, Models.RangeRingSpacings.Normalize(distanceSpacing), siteRing);
			return Done;
		}

		// -- Markers -> Markers --

		public Task ShowRadarSitesAsync(string sitesJson) { Markers.ShowSites(sitesJson); return Done; }
		public Task SetSelectedRadarSiteAsync(string? siteId) { Markers.SetSelected(siteId); return Done; }
		public Task SetNexradSitesVisibleAsync(bool visible) { Markers.SetNexradVisible(visible); return Done; }
		public Task SetResearchRadarsVisibleAsync(bool visible) { Markers.SetResearchVisible(visible); return Done; }
		public Task SetTdwrsVisibleAsync(bool visible) { Markers.SetTdwrVisible(visible); return Done; }
		public Task SetSiteFocusAsync(bool on) { Markers.SetFocus(on); return Done; }
		public Task SetFavoriteSitesOnlyAsync(bool on, string idsJson) { Markers.SetFavoritesOnly(on, idsJson); return Done; }
		public Task SetRadarSitesOutOfEraAsync(string idsJson) { Markers.SetOutOfEra(idsJson); return Done; }
		public Task SetRadarSitesStatusAsync(string statusJson) { Markers.SetStatus(statusJson); return Done; }
		public Task SetRadarSiteStatusAsync(string siteId, string state) { Markers.SetOneStatus(siteId, state); return Done; }
		public Task SetRadarSiteReturnsAsync(System.Collections.Generic.IReadOnlyDictionary<string, SiteReturns>? returns) { Markers.SetReturns(returns); return Done; }

		public Task ShowUserLocationAsync(double longitude, double latitude, string label)
		{
			Markers.ShowUserLocation(longitude, latitude, label);
			return Done;
		}

		public Task ClearUserLocationAsync() { Markers.ClearUserLocation(); return Done; }

		public Task ShowPlaceMarkerAsync(double longitude, double latitude, string label)
		{
			Markers.ShowPlace(longitude, latitude, label ?? "");
			return Done;
		}

		public Task ClearPlaceMarkerAsync() { Markers.ClearPlace(); return Done; }
	}
}
