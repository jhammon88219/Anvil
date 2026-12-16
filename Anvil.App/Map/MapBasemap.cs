// ===== THE BASEMAP: ITS THEME AND ITS SOURCE =====
//
// THEME: Anvil's five style ids map one to one onto NativeMaps' five Protomaps themes, live. An imported style has no
// native twin, so it gets Data Viz Black, Anvil's default look. With a BACKDROP picked (Settings, Appearance) the water is
// see-through, so the backdrop behind the map shows in the ocean and lakes, tinted by the theme's water colour as much as
// the Water tint says (0 percent clear, 100 percent solid). With Windows' transparency effects off the water is solid, as
// with no backdrop (IThemeService.ShowsBackdrop).
//
// SOURCE: online tiles when they are on (a TileJSON URL or a {z}/{x}/{y} template, as UrlTileSource), otherwise the
// offline map file (a PMTiles archive). Re-opened live when Settings changes either. A remote PMTiles URL isn't readable
// yet, so then the offline file is drawn and the status says so (Settings, Dev, Map). Status lines never show the online
// URL: it carries the API key.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using Anvil.Controls.Composites;
using Anvil.Models;
using Anvil.Services;
using Anvil.ViewModels;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using NativeMaps.Core.Meshes;
using NativeMaps.Core.Pmtiles;
using NativeMaps.Core.Sources;
using NativeMaps.Core.Themes.Protomaps;
using NativeMapStyle = NativeMaps.Core.Styles.MapStyle;
using NativeMapView = NativeMaps.WinUI.MapView;

namespace Anvil.Map
{
	/// <summary>The native map's basemap: its theme and its tile source. See the file header.</summary>
	public sealed class MapBasemap
	{
		// One HTTP client for every online source the view opens, so connections are shared across re-opens.
		private static readonly HttpClient TileHttp = UrlTileSource.CreateHttpClient();

		private readonly MapViewModel _viewModel;
		private readonly ISettingsService _settings;
		private readonly NativeMapHost _host;
		private readonly ILogger _logger;
		private readonly DispatcherQueue _dispatcher;

		// The source the view is drawing (an offline archive or online tiles) and which open is the newest.
		private ITileSource? _source;
		private int _sourceVersion;
		private bool _tileFailureReported;

		// See-through water (a backdrop is on): one style per palette at the current Water tint. A new tint empties the
		// cache, so a slider drag builds only the palette on screen.
		private readonly Dictionary<ProtomapsPalette, NativeMapStyle> _seeThroughWaterStyles = new();
		private double _seeThroughWaterTint = -1;

		public MapBasemap(MapViewModel viewModel, ISettingsService settings, NativeMapHost host, ILogger logger, DispatcherQueue dispatcher)
		{
			_viewModel = viewModel;
			_settings = settings;
			_host = host;
			_logger = logger;
			_dispatcher = dispatcher;
			_settings.Settings.PropertyChanged += OnSourceSettingChanged;
		}

		// From MainWindow's view Loaded / Unloaded.
		public async Task StartAsync(NativeMapView view)
		{
			_tileFailureReported = false;
			view.TileFailed += OnTileFailed;
			await OpenSourceAsync(view);
		}

		public void Stop(NativeMapView view)
		{
			view.TileFailed -= OnTileFailed;
			view.RemoveSource(ProtomapsTheme.SourceName);
			(_source as IDisposable)?.Dispose();
			_source = null;
			_sourceVersion++; // an open still in flight disposes what it opens
		}

		/// <summary>
		/// The Debug-only Map Tuner's palette hook: given the picked palette, returns it with the tuner's edits (or the
		/// same instance when there are none). Null outside Debug builds.
		/// </summary>
		public Func<ProtomapsPalette, ProtomapsPalette>? PaletteTuning { get; set; }

		// The theme built from the last tuned palette, kept while the tuned palette instance and water opacity hold.
		private ProtomapsPalette? _tunedPalette;
		private float _tunedWaterOpacity = -1;
		private NativeMapStyle? _tunedTheme;

		/// <summary>The theme for the picked style (see the file header).</summary>
		public NativeMapStyle Theme()
		{
			var (solid, palette) = _viewModel.SelectedStyle?.Id switch
			{
				"regular" => (ProtomapsTheme.Light, ProtomapsPalette.Light),
				"dark" => (ProtomapsTheme.Dark, ProtomapsPalette.Dark),
				"dataVizlight" => (ProtomapsTheme.DataVizLight, ProtomapsPalette.DataVizLight),
				"dataVizGrayscale" => (ProtomapsTheme.Grayscale, ProtomapsPalette.Grayscale),
				_ => (ProtomapsTheme.DataVizBlack, ProtomapsPalette.DataVizBlack),
			};
			var seeThroughWater = _viewModel.Theme.ShowsBackdrop;

			// Map Tuner (Debug): an edited palette gets its own theme, rebuilt only when the edits or the tint change.
			if (PaletteTuning?.Invoke(palette) is { } tuned && !ReferenceEquals(tuned, palette))
			{
				var opacity = seeThroughWater ? (float)(_viewModel.Theme.WaterTint / 100) : 1f;
				if (!ReferenceEquals(tuned, _tunedPalette) || opacity != _tunedWaterOpacity || _tunedTheme is null)
				{
					_tunedTheme = ProtomapsTheme.Create(tuned, waterOpacity: opacity);
					_tunedPalette = tuned;
					_tunedWaterOpacity = opacity;
				}
				return _tunedTheme;
			}

			if (!seeThroughWater)
				return solid;
			// Built once per palette and tint: the style is rebuilt on every overlay change.
			var tint = _viewModel.Theme.WaterTint;
			if (tint != _seeThroughWaterTint)
			{
				_seeThroughWaterStyles.Clear();
				_seeThroughWaterTint = tint;
			}
			if (!_seeThroughWaterStyles.TryGetValue(palette, out var seeThrough))
			{
				seeThrough = ProtomapsTheme.Create(palette, waterOpacity: (float)(tint / 100));
				_seeThroughWaterStyles[palette] = seeThrough;
			}
			return seeThrough;
		}

		// Raised on a background thread. Logged every time; shown on the Dev page once per switch so it can't flood.
		private void OnTileFailed(object? sender, TileLoadFailedEventArgs e)
		{
			_logger.LogWarning(e.Exception, "NativeMaps tile {Tile} failed", e.Tile);
			if (_tileFailureReported) return;
			_tileFailureReported = true;
			_dispatcher.TryEnqueue(() => _viewModel.MapEngine.Status += " A tile failed to load (see the log).");
		}

		// The basemap source changed (Settings, Storage's map in use, or the online tiles switch or URL): re-open it.
		private void OnSourceSettingChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is not (nameof(AppSettings.BasemapFilePath) or nameof(AppSettings.MapDataFolder)
				or nameof(AppSettings.UseOnlineTiles) or nameof(AppSettings.OnlineTilesUrl))) return;
			_dispatcher.TryEnqueue(async () =>
			{
				if (_host.View is { } view) await OpenSourceAsync(view);
			});
		}

		// Online when MapLibre is online (the same IsOnlineTilesActive rule), otherwise the offline file.
		private async Task OpenSourceAsync(NativeMapView view)
		{
			var version = ++_sourceVersion;
			ITileSource source;
			string drawing;
			try
			{
				if (_viewModel.IsOnlineTilesActive && OpenOnlineSourceAsync(_viewModel.OnlineTilesUrl) is { } online)
				{
					source = await online;
					drawing = "online tiles";
				}
				else
				{
					var file = _settings.MapDataFileName;
					var path = Path.Combine(_settings.MapDataFolder, file);
					if (!File.Exists(path))
					{
						if (version != _sourceVersion) return;
						view.RemoveSource(ProtomapsTheme.SourceName);
						_viewModel.MapEngine.Status = $"NativeMaps has no map to draw: {path} is missing.";
						return;
					}
					source = await PmtilesArchive.OpenFileAsync(path);
					drawing = _viewModel.IsOnlineTilesActive
						? $"{file}. MapLibre is on remote PMTiles, which NativeMaps can't read yet"
						: file;
				}
			}
			catch (Exception ex)
			{
				_logger.LogError(ex, "NativeMaps could not open its basemap source");
				if (version == _sourceVersion)
					_viewModel.MapEngine.Status = $"NativeMaps could not open its map: {ex.Message}";
				return;
			}

			// The view was switched away, or a newer open started, while this one opened: don't leak the source.
			if (!ReferenceEquals(_host.View, view) || version != _sourceVersion)
			{
				(source as IDisposable)?.Dispose();
				return;
			}

			var previous = _source;
			view.AddSource(ProtomapsTheme.SourceName, source); // replaces the previous source under the same name
			_source = source;
			(previous as IDisposable)?.Dispose();

			_viewModel.MapEngine.Status = $"NativeMaps is drawing {drawing}.";
			_logger.LogInformation("NativeMaps basemap source: {Kind}", source.GetType().Name);
		}

		// Anvil's one online URL setting has three forms, told apart the way map.js's tileSourceFor does: a remote PMTiles
		// archive (not readable by NativeMaps yet: null, so the offline file is drawn), a TileJSON document (the Protomaps
		// API default), or a raw {z}/{x}/{y} template (the Protomaps basemap tops out at z15, as in map.js).
		private static Task<UrlTileSource>? OpenOnlineSourceAsync(string url)
		{
			if (url.StartsWith("pmtiles://", StringComparison.OrdinalIgnoreCase)) return null;
			var path = url.Split('?')[0];
			if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
				return UrlTileSource.FromTileJsonAsync(url, TileHttp);
			return Task.FromResult(new UrlTileSource(url, 0, 15, TileHttp));
		}
	}
}
