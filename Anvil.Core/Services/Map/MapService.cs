using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Anvil.Models;

namespace Anvil.Services
{
	/// <summary>
	/// Default <see cref="IMapService"/>. Drives the map exclusively through the
	/// <see cref="IMapView"/> seam, so it never touches WebView2 or the UI.
	/// </summary>
	public sealed class MapService : IMapService
	{
		// Set once at startup by the composition root (see Attach), not injected via the ctor: MainWindow
		// IS the IMapView and also (transitively) depends on this service, so a ctor arg would be a
		// container resolution cycle. Non-null before any map command runs (attach happens in MainWindow's
		// ctor, long before mapReady).
		private IMapView _mapView = null!;

		public MapService() { }

		/// <summary>
		/// NATIVE-MAP (bolt-on): what the page has been told about its markers (radar-site keys, location reticle, search
		/// pin), updated by the same calls below, for the native map to draw alike. See <see cref="MapMarkersMirror"/>.
		/// </summary>
		public MapMarkersMirror Markers { get; } = new();

		/// <summary>NATIVE-MAP (bolt-on): what the page has been told about the SPC outlook. See <see cref="MapOutlookMirror"/>.</summary>
		public MapOutlookMirror Outlook { get; } = new();

		/// <summary>NATIVE-MAP (bolt-on): what the page knows about the range rings and ruler. See <see cref="MapScopeMirror"/>.</summary>
		public MapScopeMirror Scope { get; } = new();

		/// <summary>NATIVE-MAP (bolt-on): what the page has been told about the model field. See <see cref="MapModelFieldMirror"/>.</summary>
		public MapModelFieldMirror ModelField { get; } = new();

		/// <summary>NATIVE-MAP (bolt-on), radar engine V2: what the page has been told about the radar loop. See <see cref="MapRadarMirror"/>.</summary>
		public MapRadarMirror Radar { get; } = new();

		/// <summary>Attaches the view that executes the JS commands. Called once at startup by the
		/// composition root (MainWindow, which implements <see cref="IMapView"/>) right after the container
		/// creates both — this breaks the MainWindow↔MapService constructor cycle.</summary>
		public void Attach(IMapView mapView) => _mapView = mapView;

		// ⚠️ style.Url, never an interpolated host — the model is the single place that decides where a
		// style lives (MapStyle.Url), and this was one of three call sites that used to interpolate one.
		public Task ApplyStyleAsync(MapStyle style) =>
			RunLook("applyStyle", style.Url);

		// One command, because the page has to set the palette BEFORE re-adding the style's layers —
		// see the interface remarks.
		public Task ApplyThemeAsync(AppTheme theme, MapStyle style) =>
			RunLook("applyTheme", theme.Id, style.Url);

		// The group ids are ours (BasemapGroups, normalized here), never user text — so the JSON is quote-safe
		// inside Call's single-quoted string, and the shim JSON.parses it.
		public Task SetBasemapAsync(bool hidden, IReadOnlyList<string> offGroups) =>
			RunLook("setBasemap", hidden,
				System.Text.Json.JsonSerializer.Serialize(BasemapGroups.Normalize(offGroups)));

		// Tile source: the style file is unchanged either way — the page patches its ONE basemap source.
		// ⚠️ The URL is the only USER-TYPED string that reaches the page, and FormatArg quotes without
		// escaping, so a stray quote/backslash would break the whole script line. Neither is legal in a URL,
		// so escaping them here (rather than widening FormatArg for every other call site) is enough.
		public Task SetTileSourceAsync(bool online, string tilesUrl) =>
			RunLook("setTileSource", online ? "online" : "offline",
				(tilesUrl ?? "").Replace("\\", "\\\\").Replace("'", "\\'"));

		// A file NAME from disk — escaped like the tile URL (a name may hold an apostrophe).
		public Task SetMapFileAsync(string fileName) =>
			_mapView.RunScriptAsync(Call("setMapFile", (fileName ?? "").Replace("\\", "\\\\").Replace("'", "\\'")));

		public Task SetPaneLayoutAsync(int columns, int rows, int gutterPx) =>
			_mapView.RunScriptAsync(Call("setPaneLayout", columns, rows, gutterPx));

		// SPC outlooks load the GeoJSON from the product's local cache URL.
		// NATIVE-MAP (bolt-on): each outlook call below also tells Outlook (the native map's copy) before the page.
		public Task ShowOutlookAsync(SpcOutlookProduct product)
		{
			Outlook.Show(product.LocalUrl);
			return _mapView.RunScriptAsync(Call("showOutlook", product.LocalUrl));
		}

		public Task ClearOutlookAsync()
		{
			Outlook.Clear();
			return _mapView.RunScriptAsync(Call("clearOutlook"));
		}

		public Task SetOutlookOpacityAsync(double opacity)
		{
			Outlook.SetOpacity(opacity);
			return _mapView.RunScriptAsync(Call("setOutlookOpacity", opacity));
		}

		public Task SetOutlookHatchingAsync(bool visible, double opacity)
		{
			Outlook.SetHatching(visible, opacity);
			return _mapView.RunScriptAsync(Call("setOutlookHatching", visible, opacity));
		}

		// null clears — written out, not passed through Call's params (a null there is the whole array).
		public Task ShowOutlookPreviousAsync(string? url)
		{
			Outlook.ShowPrevious(url);
			return _mapView.RunScriptAsync(url is null ? "window.showOutlookPrevious(null);" : Call("showOutlookPrevious", url));
		}

		// SPC watch boxes: point the page at the cached watch GeoJSON, and toggle the layers.
		public Task SetWatchSourceAsync(string url) =>
			_mapView.RunScriptAsync(Call("setWatchSource", url));

		public Task SetWatchesVisibleAsync(bool visible) =>
			_mapView.RunScriptAsync(Call("setWatchesVisible", visible));

		public Task SetWatchKindsAsync(bool tornado, bool severe, bool flood) =>
			_mapView.RunScriptAsync(Call("setWatchKinds", tornado, severe, flood));

		public Task SetWatchesOpacityAsync(double opacity) =>
			_mapView.RunScriptAsync(Call("setWatchesOpacity", opacity));

		// Storm-based warning polygons: point the page at the cached warning GeoJSON, and toggle the layers.
		public Task SetWarningSourceAsync(string url) =>
			_mapView.RunScriptAsync(Call("setWarningSource", url));

		public Task SetWarningsVisibleAsync(bool visible) =>
			_mapView.RunScriptAsync(Call("setWarningsVisible", visible));

		public Task SetWarningKindsAsync(bool tornado, bool severe, bool flashFlood, bool marine) =>
			_mapView.RunScriptAsync(Call("setWarningKinds", tornado, severe, flashFlood, marine));

		// ⚠️ kind + time are DATA (SPC's CSV) and Call single-quotes without escaping, so they're cut to what a
		// real value can hold (letters / digits) before they reach the page.
		public Task FocusStormReportAsync(string kind, string time, double lon, double lat) =>
			_mapView.RunScriptAsync(Call("focusStormReport",
				new string(kind.Where(char.IsLetter).ToArray()), new string(time.Where(char.IsDigit).ToArray()), lon, lat));

		// ⚠️ The geometry goes over as a JSON OBJECT LITERAL, not through Call's single-quoted string (which
		// doesn't escape). It is our own JsonNode serialization (WarningService.TargetsOf), so it is valid JSON —
		// and valid JSON is a valid JS expression. Re-parsed here so nothing else can ride in on it.
		public Task FocusWarningAsync(string geometryJson, double west, double south, double east, double north)
		{
			string geometry;
			try
			{
				geometry = System.Text.Json.Nodes.JsonNode.Parse(geometryJson)?.ToJsonString() ?? "null";
			}
			catch (System.Text.Json.JsonException)
			{
				geometry = "null"; // still frame the box; just no flash
			}
			return _mapView.RunScriptAsync(
				$"window.focusWarning({geometry},{FormatArg(west)},{FormatArg(south)},{FormatArg(east)},{FormatArg(north)});");
		}

		public Task SetWarningsOpacityAsync(double opacity) =>
			_mapView.RunScriptAsync(Call("setWarningsOpacity", opacity));

		// SPC storm reports (Tornado / Wind / Hail verification dots): point the page at the cached GeoJSON,
		// toggle which types show, and set the overall opacity.
		public Task SetStormReportsSourceAsync(string url) =>
			_mapView.RunScriptAsync(Call("setStormReportsSource", url));

		public Task SetStormReportKindsAsync(bool tornado, bool wind, bool hail) =>
			_mapView.RunScriptAsync(Call("setStormReportKinds", tornado, wind, hail));

		public Task SetStormReportsOpacityAsync(double opacity) =>
			_mapView.RunScriptAsync(Call("setStormReportsOpacity", opacity));

		public Task ClearStormReportsAsync() =>
			_mapView.RunScriptAsync(Call("clearStormReports"));

		// A JSON array LITERAL, not a quoted string: the ids are ours (LayerOrder), never user text.
		public Task SetOverlayOrderAsync(IReadOnlyList<string> topFirst) =>
			_mapView.RunScriptAsync($"window.setOverlayOrder({System.Text.Json.JsonSerializer.Serialize(topFirst)});");

		public Task<string> DescribeStormReportsAsync() =>
			_mapView.RunScriptAsync(Call("describeStormReports"));

		// NWS damage surveys (DAT tornado polygons / tracks / points) for the loaded replay window.
		public Task SetDamageSurveysSourceAsync(string url) =>
			_mapView.RunScriptAsync(Call("setDamageSurveysSource", url));

		public Task SetDamageSurveyKindsAsync(bool areas, bool tracks, bool points) =>
			_mapView.RunScriptAsync(Call("setDamageSurveyKinds", areas, tracks, points));

		public Task SetDamageSurveysOpacityAsync(double opacity) =>
			_mapView.RunScriptAsync(Call("setDamageSurveysOpacity", opacity));

		public Task ClearDamageSurveysAsync() =>
			_mapView.RunScriptAsync(Call("clearDamageSurveys"));

		public Task SetStormCellsSourceAsync(string url) =>
			_mapView.RunScriptAsync(Call("setStormCellsSource", url));

		public Task SetStormCellKindsAsync(bool tracks, bool tvs, bool meso, bool hail) =>
			_mapView.RunScriptAsync(Call("setStormCellKinds", tracks, tvs, meso, hail));

		public Task SetStormCellScanAsync(long? scanMs) =>
			_mapView.RunScriptAsync($"window.setStormCellScan({scanMs?.ToString(CultureInfo.InvariantCulture) ?? "null"});");

		public Task SetStormCellsOpacityAsync(double opacity) =>
			_mapView.RunScriptAsync(Call("setStormCellsOpacity", opacity));

		public Task ClearStormCellsAsync() =>
			_mapView.RunScriptAsync(Call("clearStormCells"));

		public Task SetPastAlertSourceAsync(string kind, string url) =>
			_mapView.RunScriptAsync(Call("setPastAlertSource", kind, url));

		public Task SetPastAlertVisibleAsync(string kind, bool visible) =>
			_mapView.RunScriptAsync(Call("setPastAlertVisible", kind, visible));

		public Task SetPastAlertOpacityAsync(string kind, double opacity) =>
			_mapView.RunScriptAsync(Call("setPastAlertOpacity", kind, opacity));

		public Task SetPastAlertKindsAsync(string kind, bool tornado, bool severe, bool flashFlood, bool marine) =>
			_mapView.RunScriptAsync(Call("setPastAlertKinds", kind, tornado, severe, flashFlood, marine));

		public Task SetDiscussionsSourceAsync(string url) =>
			_mapView.RunScriptAsync(Call("setDiscussionsSource", url));

		public Task SetDiscussionKindsAsync(string kindIds) =>
			_mapView.RunScriptAsync(Call("setDiscussionKinds", kindIds));

		public Task SetDiscussionTimeAsync(long? timeMs) =>
			_mapView.RunScriptAsync($"window.setDiscussionTime({timeMs?.ToString(CultureInfo.InvariantCulture) ?? "null"});");

		public Task SetDiscussionsOpacityAsync(double opacity) =>
			_mapView.RunScriptAsync(Call("setDiscussionsOpacity", opacity));

		public Task SetDiscussionSelectedAsync(string key) =>
			_mapView.RunScriptAsync(Call("setDiscussionSelected", key));

		public Task FocusDiscussionAsync(string key) =>
			_mapView.RunScriptAsync(Call("focusDiscussion", key));

		public Task ClearDiscussionsAsync() =>
			_mapView.RunScriptAsync(Call("clearDiscussions"));

		public Task SetTropicalSourceAsync(string url) =>
			_mapView.RunScriptAsync(Call("setTropicalSource", url));

		public Task SetTropicalKindsAsync(string productIds) =>
			_mapView.RunScriptAsync(Call("setTropicalKinds", productIds));

		public Task SetTropicalTimeAsync(long? timeMs) =>
			_mapView.RunScriptAsync($"window.setTropicalTime({timeMs?.ToString(CultureInfo.InvariantCulture) ?? "null"});");

		public Task SetTropicalOpacityAsync(double opacity) =>
			_mapView.RunScriptAsync(Call("setTropicalOpacity", opacity));

		public Task ClearTropicalAsync() =>
			_mapView.RunScriptAsync(Call("clearTropical"));

		// NATIVE-MAP (bolt-on): each model field call below also tells ModelField (the native map's copy) before the page.
		public Task SetModelFieldAsync(string descriptorJson)
		{
			ModelField.SetField(descriptorJson);
			return _mapView.RunScriptAsync(Call("setModelField", descriptorJson));
		}

		public Task SetModelFieldOpacityAsync(double opacity)
		{
			ModelField.SetOpacity(opacity);
			return _mapView.RunScriptAsync(Call("setModelFieldOpacity", opacity));
		}

		public Task ClearModelFieldAsync()
		{
			ModelField.Clear();
			return _mapView.RunScriptAsync(Call("clearModelField"));
		}

		public Task SetModelFieldPanesAsync(IReadOnlyList<int>? panes)
		{
			ModelField.SetPanes(panes);
			return _mapView.RunScriptAsync(Call("setModelFieldPanes",
				panes is null ? "null" : "[" + string.Join(",", panes.Select(p => p.ToString(CultureInfo.InvariantCulture))) + "]"));
		}

		public Task SetPastAlertTimeAsync(long? timeMs) =>
			_mapView.RunScriptAsync($"window.setPastAlertTime({timeMs?.ToString(CultureInfo.InvariantCulture) ?? "null"});");

		// The loop is driven frame-by-frame: begin (with the site's antenna coords, needed to
		// project the gates), then add each cached volume URL as a frame, then show by index.
		// NATIVE-MAP (bolt-on), radar engine V2: each loop call below also tells Radar (the native map's copy) first, and
		// reaches the page only while the page is the radar engine (RadarOnPage, cutover phase 5).
		public Task BeginRadarLoopAsync(RadarSite site, int expectedFrames)
		{
			Radar.BeginLoop(site.Latitude, site.Longitude, expectedFrames);
			return RadarScript(Call("radarBeginLoop", site.Latitude, site.Longitude, expectedFrames));
		}

		public Task AddRadarFrameAsync(string localUrl, int index)
		{
			Radar.AddFrame(localUrl, index);
			return RadarScript(Call("radarAddFrame", localUrl, index));
		}

		public Task ShowRadarFrameAsync(int index)
		{
			Radar.ShowFrame(index);
			return RadarScript(Call("radarShowFrame", index));
		}

		// mappingJson is a JSON array of [from,to] index pairs; Call single-quotes it and the JS
		// shim JSON.parses it (same pattern as the radar-sites payload).
		public Task RemapRadarFramesAsync(int newCount, string mappingJson)
		{
			Radar.Remap(newCount, mappingJson);
			return RadarScript(Call("radarRemap", newCount, mappingJson));
		}

		public Task RetileRadarLoopAsync(int count)
		{
			Radar.Retile(count);
			return RadarScript(Call("radarRetile", count));
		}

		public Task ClearRadarAsync()
		{
			Radar.Clear();
			return RadarScript(Call("clearLevel2Radar"));
		}

		// The page's revisit cache. Engine V2 keeps no decode past its loop, so it has nothing to forget.
		public Task ForgetRadarDecodesAsync() =>
			RadarScript(Call("forgetRadarDecodes"));

		public Task SetRadarOpacityAsync(double opacity)
		{
			Radar.SetOpacity(opacity);
			return RadarScript(Call("setRadarOpacity", opacity));
		}

		public Task SetRadarProductAsync(int paneIndex, string product)
		{
			Radar.SetProduct(paneIndex, product);
			return RadarScript(Call("setRadarProduct", paneIndex, product));
		}

		public Task PrefetchRadarVelocityAsync()
		{
			// NATIVE-MAP (bolt-on), radar engine V2: V2 stages velocity the same way (cutover phase 3).
			Radar.PrefetchVelocity();
			return RadarScript(Call("prefetchRadarVelocity"));
		}

		public Task PrewarmRadarAsync() =>
			RadarScript(Call("prewarmRadarWorkers"));

		// tiltUrls → a JSON array the shim JSON.parses (same single-quoted-payload pattern as radarRemap /
		// radarValidate). The WebView computes the VAD → Bunkers motion off-thread and posts it back.
		public Task ComputeStormMotionAsync(IReadOnlyList<string> tiltUrls)
		{
			// NATIVE-MAP (bolt-on), radar engine V2: V2 computes the same motion from the same files (cutover phases 1 and 5).
			Radar.ComputeStormMotion(tiltUrls);
			return RadarScript(Call("computeStormMotion", System.Text.Json.JsonSerializer.Serialize(tiltUrls)));
		}

		// ⚠️ `source` is passed RAW: Call's FormatArg already wraps a string in quotes. Serializing it first
		// double-encoded it and the readout literally showed "NVW" with the quotes in it.
		public Task SetStormMotionAsync(
			double speedMs, double directionDeg, string source, int levels, double topM, string tier)
		{
			// NATIVE-MAP (bolt-on), radar engine V2: V2 takes and echoes it the same way (cutover phase 5).
			Radar.SetExternalStormMotion(new RadarExternalMotion(speedMs, directionDeg, source, levels, topM, tier));
			return RadarScript(Call("setStormMotion", speedMs, directionDeg, source, levels, topM, tier));
		}

		public Task SetRadarInspectAsync(bool enabled)
		{
			Radar.SetInspecting(enabled);
			return RadarScript(Call("setRadarInspect", enabled));
		}

		/// <summary>
		/// NATIVE-MAP (bolt-on), radar engine V2 (docs/radar-cutover-plan.md phase 5): whether the PAGE is the radar engine.
		/// True with MapLibre picked. While the native map shows, V2 decodes, draws and reports instead, and the radar calls
		/// above only update <see cref="Radar"/>: the page decodes nothing, so the two engines never run at once.
		/// </summary>
		public bool RadarOnPage { get; private set; } = true;

		// A radar command for the page, sent only while the page is the radar engine.
		private Task RadarScript(string script) => RadarOnPage ? _mapView.RunScriptAsync(script) : Task.CompletedTask;

		/// <summary>
		/// NATIVE-MAP (bolt-on), radar engine V2: hands the radar to the page (MapLibre picked) or takes it away (NativeMaps
		/// picked). Taking it away empties the page's loop, so its decodes stop. Handing it back tells the page the whole loop
		/// again from <see cref="Radar"/>, in the order V1 tells it: begin, the panes' products, the opacity, every frame, the
		/// shown frame, the velocity prefetch, the storm motion and Inspect, then the paint watch V2 still had armed
		/// (<paramref name="paintWatch"/>). The page then decodes and reports each frame as on any load; V1 takes a repeat
		/// frame-ready as it takes the page's upgrades, which post one per decode too.
		/// </summary>
		public async Task SetRadarOnPageAsync(bool onPage, int? paintWatch = null)
		{
			if (onPage == RadarOnPage) return;
			RadarOnPage = onPage;
			if (!onPage)
			{
				await _mapView.RunScriptAsync(Call("setRadarInspect", false));
				await _mapView.RunScriptAsync(Call("clearLevel2Radar"));
				return;
			}
			if (Radar.Site is not { } site)
			{
				await _mapView.RunScriptAsync(Call("clearLevel2Radar"));
				return;
			}
			await _mapView.RunScriptAsync(Call("radarBeginLoop", site.Latitude, site.Longitude, Radar.ExpectedFrames));
			for (var pane = 0; pane < Radar.PaneProducts.Count; pane++)
				await _mapView.RunScriptAsync(Call("setRadarProduct", pane, Radar.PaneProducts[pane]));
			await _mapView.RunScriptAsync(Call("setRadarOpacity", Radar.Opacity));
			for (var index = 0; index < Radar.Frames.Count; index++)
			{
				if (Radar.Frames[index] is { } url)
					await _mapView.RunScriptAsync(Call("radarAddFrame", url, index));
			}
			if (Radar.ShownIndex >= 0)
				await _mapView.RunScriptAsync(Call("radarShowFrame", Radar.ShownIndex));
			if (Radar.VelocityPrefetch)
				await _mapView.RunScriptAsync(Call("prefetchRadarVelocity"));
			// The motion the loop last asked for: an external one as it was handed over, else the radar's own, worked out again.
			if (Radar.ExternalStormMotion is { } m)
				await _mapView.RunScriptAsync(Call("setStormMotion", m.SpeedMs, m.DirectionDeg, m.Source, m.Levels, m.TopM, m.Tier));
			else if (Radar.StormMotionTilts.Count > 0)
				await _mapView.RunScriptAsync(Call("computeStormMotion", System.Text.Json.JsonSerializer.Serialize(Radar.StormMotionTilts)));
			if (Radar.Inspecting)
				await _mapView.RunScriptAsync(Call("setRadarInspect", true));
			if (paintWatch is { } watch)
				await _mapView.RunScriptAsync(Call("watchRadarPaint", watch));
		}

		// NATIVE-MAP (bolt-on): each ring / ruler call below also tells Scope (the native map's copy) before the page.
		public Task SetRangeRulerAsync(bool enabled)
		{
			Scope.SetRuler(enabled);
			return _mapView.RunScriptAsync(Call("setRangeRuler", enabled));
		}

		public Task SetDistanceUnitsAsync(string unit)
		{
			Scope.SetUnits(unit);
			return RunLook("setDistanceUnits", Models.DistanceUnits.Normalize(unit));
		}

		// Tokens only (normalized again here — the JSON is built by interpolation and goes into the page).
		public Task SetDisplayUnitsAsync(Models.UnitSet units) =>
			_mapView.RunScriptAsync("window.setDisplayUnits && window.setDisplayUnits("
				+ Models.UnitFormat.PageJson(units.Normalized()) + ");");

		public Task SetRangeRulerAnchorAsync(bool fromLocation, bool hasLocation, double lng, double lat)
		{
			Scope.SetRulerAnchor(fromLocation, hasLocation, lng, lat);
			return _mapView.RunScriptAsync(Call("setRangeRulerAnchor", fromLocation, hasLocation, lng, lat));
		}

		// ⚠️ Normalized HERE too, not only in AppSettings: the value is interpolated into page CSS, so this seam
		// refuses anything that is not a bare #RRGGBB whoever calls it.
		public Task SetScopeColorAsync(string hex)
		{
			Scope.SetScopeColor(Models.ScopeColors.Normalize(hex));
			return RunLook("setScopeColor", Models.ScopeColors.Normalize(hex));
		}

		public Task SetRangeRingsAsync(bool visible, bool reflectivity, bool velocity, bool distance, int distanceSpacing, bool siteRing)
		{
			Scope.SetRings(visible, reflectivity, velocity, distance, Models.RangeRingSpacings.Normalize(distanceSpacing), siteRing);
			return RunLook("setRangeRings", visible, reflectivity, velocity, distance,
				Models.RangeRingSpacings.Normalize(distanceSpacing), siteRing);
		}

		// Single-quoted + JSON.parsed in the shim (the radarValidate pattern). The JSON is built from normalized
		// values only (hex colours, numbers, pattern tokens), so it never carries an apostrophe.
		public Task SetRangeRingStyleAsync(string styleJson)
		{
			Scope.SetStyle(styleJson);
			return RunLook("setRangeRingStyle", styleJson);
		}

		// NATIVE-MAP (bolt-on): each marker call below also tells Markers (the native map's copy) before the page.
		public Task ShowRadarSitesAsync(string sitesJson)
		{
			Markers.ShowSites(sitesJson);
			return _mapView.RunScriptAsync(Call("showRadarSites", sitesJson));
		}

		public Task SetSelectedRadarSiteAsync(string? siteId)
		{
			Markers.SetSelected(siteId);
			var script = Call("setSelectedRadarSite", siteId ?? string.Empty);
			if (RadarOnPage) return _mapView.RunScriptAsync(script);
			// NATIVE-MAP (bolt-on), radar engine V2: the native markers above already show the selection. The page still
			// hears it (it keeps the selection for a switch back to MapLibre) but is not waited for: hidden, it is a
			// throttled background page, and V1 awaits this before a site click starts its load (0.1 to 0.4 s a click,
			// measured 2026-12-02). Page scripts still run in the order they are sent.
			_ = _mapView.RunScriptAsync(script).ContinueWith(static t => _ = t.Exception,
				CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
			return Task.CompletedTask;
		}

		public Task WatchRadarPaintAsync(int index)
		{
			// NATIVE-MAP (bolt-on), radar engine V2: V2 reports the same paint (shadow, cutover phase 2).
			Radar.WatchPaint(index);
			return RadarScript(Call("watchRadarPaint", index));
		}

		public Task SetMapBlurAsync(double px) =>
			_mapView.RunScriptAsync(Call("setMapBlur", px));

		public Task SetNexradSitesVisibleAsync(bool visible)
		{
			Markers.SetNexradVisible(visible);
			return _mapView.RunScriptAsync(Call("setNexradSitesVisible", visible));
		}

		public Task SetResearchRadarsVisibleAsync(bool visible)
		{
			Markers.SetResearchVisible(visible);
			return _mapView.RunScriptAsync(Call("setResearchRadarsVisible", visible));
		}

		public Task SetTdwrsVisibleAsync(bool visible)
		{
			Markers.SetTdwrVisible(visible);
			return _mapView.RunScriptAsync(Call("setTdwrsVisible", visible));
		}

		public Task SetSiteFocusAsync(bool on)
		{
			Markers.SetFocus(on);
			return _mapView.RunScriptAsync(Call("setSiteFocus", on));
		}

		public Task SetFavoriteSitesOnlyAsync(bool on, string idsJson)
		{
			Markers.SetFavoritesOnly(on, idsJson);
			return _mapView.RunScriptAsync(Call("setFavoriteSitesOnly", on, idsJson));
		}

		// SITE-REVEAL (experimental bolt-on).
		public Task SetSiteRevealAsync(bool on) =>
			_mapView.RunScriptAsync(Call("setSiteReveal", on));

		public Task SetRadarSitesOutOfEraAsync(string idsJson)
		{
			Markers.SetOutOfEra(idsJson);
			return _mapView.RunScriptAsync(Call("setRadarSitesOutOfEra", idsJson));
		}

		public Task SetRadarSitesStatusAsync(string statusJson)
		{
			Markers.SetStatus(statusJson);
			return _mapView.RunScriptAsync(Call("setRadarSitesStatus", statusJson));
		}

		public Task SetRadarSiteStatusAsync(string siteId, string state)
		{
			Markers.SetOneStatus(siteId, state);
			return _mapView.RunScriptAsync(Call("setRadarSiteStatus", siteId, state));
		}

		public Task SetRadarSiteAccentAsync(string borderColor, string glowColor) =>
			_mapView.RunScriptAsync(Call("setRadarSiteAccent", borderColor, glowColor));

		// State Isolation: arm/disarm the mode, or drive it programmatically. The hover/click + masking are
		// in states.js; these delegate to its window.stateIso* shims.
		public Task SetStateIsolationAsync(bool armed) =>
			_mapView.RunScriptAsync(Call(armed ? "stateIsoArm" : "stateIsoDisarm"));

		public Task SelectIsolatedStateAsync(string name) =>
			_mapView.RunScriptAsync(Call("stateIsoSelect", name));

		public Task ClearStateIsolationAsync() =>
			_mapView.RunScriptAsync(Call("stateIsoClear"));

		public Task SetConusIsolationAsync(bool on) =>
			_mapView.RunScriptAsync(Call("setConusIsolation", on));

		public Task FitMapToViewAsync() =>
			_mapView.RunScriptAsync(Call("fitMapToView"));

		public Task ResetMapOrientationAsync() =>
			_mapView.RunScriptAsync(Call("resetMapNorth"));

		public Task FlyToAsync(double longitude, double latitude, double zoom) =>
			_mapView.RunScriptAsync(Call("flyTo", longitude, latitude, zoom));

		// NATIVE-MAP (bolt-on): the camera handed across when the map engine switches (MainWindow.NativeMap.cs).
		public async Task<MapCameraState?> GetCameraAsync() =>
			MapCameraState.Parse(await _mapView.RunScriptAsync("(window.getCamera?window.getCamera():null)"));

		public Task JumpToAsync(MapCameraState camera) =>
			_mapView.RunScriptAsync(Call("jumpCamera", camera.Longitude, camera.Latitude, camera.Zoom, camera.Bearing, camera.Pitch));

		public Task ShowUserLocationAsync(double longitude, double latitude, string label)
		{
			Markers.ShowUserLocation(longitude, latitude, label);
			return _mapView.RunScriptAsync(Call("showUserLocation", longitude, latitude, label));
		}

		public Task ClearUserLocationAsync()
		{
			Markers.ClearUserLocation();
			return _mapView.RunScriptAsync(Call("clearUserLocation"));
		}

		// ⚠️ The label is a place NAME, and names carry apostrophes ("Coeur d'Alene") — FormatArg quotes without
		// escaping, so escape here (same local fix as SetTileSourceAsync) rather than stripping them.
		public Task ShowPlaceMarkerAsync(double longitude, double latitude, string label)
		{
			Markers.ShowPlace(longitude, latitude, label ?? "");
			return _mapView.RunScriptAsync(Call("showPlaceMarker", longitude, latitude,
				(label ?? "").Replace("\\", "\\\\").Replace("'", "\\'")));
		}

		public Task ClearPlaceMarkerAsync()
		{
			Markers.ClearPlace();
			return _mapView.RunScriptAsync(Call("clearPlaceMarker"));
		}

		// Dev-only velocity-dealias validation harness. entriesJson is single-quoted and JSON.parsed in
		// the shim (same pattern as the remap payload). The poll returns the progress global's JSON
		// directly (ExecuteScriptAsync serializes the object) so the VM parses it without double-decoding.
		public Task StartRadarValidationAsync(string entriesJson) =>
			_mapView.RunScriptAsync(Call("radarValidate", entriesJson));

		public Task<string> PollRadarValidationAsync() =>
			_mapView.RunScriptAsync("(window.__anvilValidation||null)");

		public Task CancelRadarValidationAsync() =>
			_mapView.RunScriptAsync("if(window.__anvilValidation){window.__anvilValidation.cancel=true;}");

		// PIPELINE CONSOLE (dev/diagnostic — safe to remove as a unit). Returns the snapshot object's JSON
		// directly (ExecuteScriptAsync serializes it) so the VM parses it without double-decoding, or "null".
		public Task<string> GetPipelineSnapshotAsync() =>
			_mapView.RunScriptAsync("(window.radarPipelineSnapshot?window.radarPipelineSnapshot():null)");

		// Builds a "window.fn(a,b,c);" call string, formatting each argument for JS:
		// doubles in invariant culture, bools lowercased, strings single-quoted. This
		// centralizes the JS string-building (and culture handling) for every command.
		// (The look commands used to go through RunMirrored, which also copied them to the Settings map preview.
		// The preview is gone (2026-11-16); RunLook is that call without the copy.)
		private Task RunLook(string function, params object[] args) => _mapView.RunScriptAsync(Call(function, args));

		private static string Call(string function, params object[] args)
		{
			var rendered = string.Join(",", args.Select(FormatArg));
			return $"window.{function}({rendered});";
		}

		private static string FormatArg(object arg) => arg switch
		{
			double d => d.ToString(CultureInfo.InvariantCulture),
			bool b => b ? "true" : "false",
			string s => $"'{s}'",
			_ => arg?.ToString() ?? "null"
		};
	}
}
