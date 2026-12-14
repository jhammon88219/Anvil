using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using NativeMaps.Core.Features;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Styles.StyleLayers;
using NativeMaps.Core.Themes.Protomaps;
using Windows.ApplicationModel.DataTransfer;
using NativeMapStyle = NativeMaps.Core.Styles.MapStyle;

namespace Anvil.Diagnostics
{
	// MAP TUNER (Debug builds only; removable: this folder, Controls/Windows/MapTunerWindow, the Dev menu item in
	// MainWindow.xaml, MainWindow.MapTuner.cs, MapViewModel.IsMapTunerOpen, and the two Debug hooks it uses: MapBasemap's
	// PaletteTuning and MapOverlayStack's LayerOwners / ClicksPaused).
	//
	// Tunes the native map LIVE: every value of the basemap's palette, and every tunable property of every layer in the
	// map's style (the theme's and every overlay's), so the map's look can be set by eye instead of by edit-build-run.
	//
	// TWO MODES:
	// - Palette: the ProtomapsPalette values (colours, the two optional colours, the boundary and halo widths). An edit
	//   rebuilds the theme from the edited palette, so it reaches every layer that value feeds.
	// - Layers: every layer in the composed style, bottom to top, grouped by theme part and by overlay. An edit replaces
	//   one property of one layer (a copy of the layer record; the theme and overlays are untouched).
	// A layer edit wins over a palette edit for that property. The layer's ORIGINAL is the composed value, palette edits
	// included, so "from palette Highway" stays true while the palette is tuned.
	//
	// HOW AN EDIT GOES LIVE: the map's style is composed as always (MainWindow.NativeMap.cs, ComposeNativeStyle), with two
	// hooks: MapBasemap asks TunePalette for the palette to build from, and the composed style goes through TuneLayers.
	// StyleChanged asks MainWindow to compose again. A colour or opacity edit reloads no tiles (NativeMaps keeps its meshes
	// when only colours change); a width, zoom range or hidden layer rebuilds the tiles.
	//
	// LINKS: which palette value feeds which layer property is found by building the theme once per palette value with
	// that value changed and seeing which layer properties change (about 60 small theme builds, once per palette).
	//
	// PICK: while on, a click on the map lists every layer drawn there (NativeMaps' FeatureQuery, topmost first) and
	// selects the top one; overlay cards don't open. Labels are not hit by the query, so they can't be picked.
	//
	// SAVING: edits go to MapTunerOverrides.json in LocalState, per palette (Dark, Light...), and are applied at launch.
	// "Copy changes" puts them on the clipboard; the tuner never writes source files.
	public sealed partial class MapTuner : ObservableObject
	{
		private const string PickedGroupTitle = "Picked";

		// The colour a layer flashes for Show me and after a pick.
		private static readonly ColorRgba Flash = ColorRgba.FromHex("#FF00FF");

		// A value no palette uses, for finding links (see LINKS).
		private const string SentinelColor = "#03FA7581";

		private readonly Func<double> _zoom;
		private readonly DispatcherQueue _dispatcher;
		private readonly ILogger _logger;
		private readonly DispatcherQueueTimer _saveTimer;
		private readonly DispatcherQueueTimer _flashTimer;
		private readonly string _overridesPath;

		private Saved _saved = new();

		// The palette as picked (never edited) and the edited copy built from it, kept until the next edit.
		private ProtomapsPalette? _palette;
		private ProtomapsPalette? _tuned;

		// The last composed style BEFORE layer edits, and which overlay added each overlay layer.
		private NativeMapStyle? _composed;
		private IReadOnlyDictionary<string, string> _owners = new Dictionary<string, string>();

		// Palette rows for the palette they were built for, and the links found for it.
		private string? _paletteRowsFor;
		private readonly List<MapTunerPaletteValue> _paletteRows = new();
		private readonly Dictionary<(string Layer, string Property), string> _linkOf = new();

		// Layer rows by id (they outlive rebuilds), and the composed order.
		private readonly Dictionary<string, MapTunerLayer> _layerRows = new(StringComparer.Ordinal);
		private List<MapTunerLayer> _layerOrder = new();

		private readonly Dictionary<string, bool> _expanded = new();
		private List<MapTunerLayer> _picked = new();
		private string _pickedTitle = PickedGroupTitle;
		private string _groupsSignature = "";
		private bool _refreshQueued;
		private double _lastZoom = double.NaN;

		private string? _flashId;
		private bool _flashOn;
		private int _flashTicks;

		public MapTuner(Func<double> zoom, DispatcherQueue dispatcher, ILogger logger)
		{
			_zoom = zoom;
			_dispatcher = dispatcher;
			_logger = logger;
			_overridesPath = Path.Combine(Windows.Storage.ApplicationData.Current.LocalFolder.Path, "MapTunerOverrides.json");

			_saveTimer = dispatcher.CreateTimer();
			_saveTimer.Interval = TimeSpan.FromMilliseconds(400); // dragging the colour field writes once it settles
			_saveTimer.IsRepeating = false;
			_saveTimer.Tick += (_, _) => Save();

			_flashTimer = dispatcher.CreateTimer();
			_flashTimer.Interval = TimeSpan.FromMilliseconds(220);
			_flashTimer.IsRepeating = true;
			_flashTimer.Tick += (_, _) => OnFlashTick();

			Load();
		}

		/// <summary>Raised when the map's style must be composed again (an edit, a flash).</summary>
		public event EventHandler? StyleChanged;

		/// <summary>Raised after a pick on the map has filled the Picked group.</summary>
		public event EventHandler? Picked;

		// ===== What the window binds to =================================================================

		/// <summary>The list's groups. Important: a NEW collection for each opening of the window (see ForgetRows); the
		/// window binds it once, when it loads.</summary>
		public ObservableCollection<MapTunerGroup> Groups { get; private set; } = new();

		/// <summary>The mode switch's labels: 0 Palette, 1 Layers.</summary>
		public IReadOnlyList<string> ModeLabels { get; } = new[] { "Palette", "Layers" };

		private int _modeIndex;

		public int ModeIndex
		{
			get => _modeIndex;
			set
			{
				if (!SetProperty(ref _modeIndex, value)) return;
				OnPropertyChanged(nameof(IsLayersMode));
				Rebuild();
			}
		}

		public bool IsLayersMode => ModeIndex == 1;

		private string _filter = "";

		public string Filter
		{
			get => _filter;
			set { if (SetProperty(ref _filter, value ?? "")) Rebuild(); }
		}

		private bool _editedOnly;

		public bool EditedOnly
		{
			get => _editedOnly;
			set { if (SetProperty(ref _editedOnly, value)) Rebuild(); }
		}

		private string _editingText = "";

		public string EditingText
		{
			get => _editingText;
			private set => SetProperty(ref _editingText, value);
		}

		private string _statusText = "";

		public string StatusText
		{
			get => _statusText;
			private set => SetProperty(ref _statusText, value);
		}

		private string _footerText = "No edits";

		public string FooterText
		{
			get => _footerText;
			private set => SetProperty(ref _footerText, value);
		}

		private bool _hasEdits;

		public bool HasEdits
		{
			get => _hasEdits;
			private set => SetProperty(ref _hasEdits, value);
		}

		private bool _isPicking;

		/// <summary>While true, MainWindow sends map clicks to <see cref="PickAt"/> instead of the overlays.</summary>
		public bool IsPicking
		{
			get => _isPicking;
			private set => SetProperty(ref _isPicking, value);
		}

		private bool _isOpen;

		/// <summary>The window is showing: rows are kept current only then. Closing saves at once.</summary>
		public bool IsOpen
		{
			get => _isOpen;
			set
			{
				if (!SetProperty(ref _isOpen, value)) return;
				if (value)
				{
					_groupsSignature = "";
					RefreshRows();
				}
				else
				{
					StopPick();
					_saveTimer.Stop();
					Save();
					ForgetRows();
				}
			}
		}

		// The closed window's list stays subscribed to the collection, groups and rows it was showing; changing them
		// after it closed calls into a dead window ("Unspecified error" from Groups.Clear on reopening). So on close
		// the tuner lets go of all of them and the next window gets new ones. Edits live in the overrides, not the rows.
		private void ForgetRows()
		{
			// The fields, not the setters: a setter would tell the old row (and the closing window) it was deselected.
			_selectedValue = null;
			_selectedLayer = null;
			foreach (var group in Groups) group.PropertyChanged -= OnGroupChanged;
			Groups = new ObservableCollection<MapTunerGroup>();
			_groupsSignature = "";
			_picked = new List<MapTunerLayer>();
			_pickedTitle = PickedGroupTitle;
			_layerRows.Clear();
			_paletteRows.Clear();
			_paletteRowsFor = null;
		}

		private MapTunerPaletteValue? _selectedValue;

		/// <summary>The palette value whose editor is open, or null.</summary>
		public MapTunerPaletteValue? SelectedValue
		{
			get => _selectedValue;
			set
			{
				var old = _selectedValue;
				if (!SetProperty(ref _selectedValue, value)) return;
				if (old is not null) old.IsSelected = false;
				if (value is not null) value.IsSelected = true;
			}
		}

		private MapTunerLayer? _selectedLayer;

		/// <summary>The layer whose editor is open, or null.</summary>
		public MapTunerLayer? SelectedLayer
		{
			get => _selectedLayer;
			set
			{
				var old = _selectedLayer;
				if (!SetProperty(ref _selectedLayer, value)) return;
				if (old is not null) old.IsSelected = false;
				if (value is not null)
				{
					value.IsSelected = true;
					UpdateCurves(value);
				}
			}
		}

		private string Key => _palette?.Name ?? "";

		private Dictionary<string, string> PaletteEdits => GetOrAdd(_saved.Palettes, Key);

		private Dictionary<string, Dictionary<string, string>> LayerEdits => GetOrAdd(_saved.Layers, Key);

		private List<string> Hidden => GetOrAdd(_saved.Hidden, Key);

		private static TValue GetOrAdd<TValue>(Dictionary<string, TValue> map, string key) where TValue : new()
		{
			if (!map.TryGetValue(key, out var value)) map[key] = value = new TValue();
			return value;
		}

		// ===== The map's hooks ==========================================================================

		/// <summary>MapBasemap's palette hook: the picked palette with this palette's edits, or the same instance.</summary>
		public ProtomapsPalette TunePalette(ProtomapsPalette palette)
		{
			if (!ReferenceEquals(palette, _palette))
			{
				_palette = palette;
				_tuned = null;
				_picked.Clear();
				ScheduleRefresh();
			}
			return _tuned ??= WithEdits(palette, PaletteEdits);
		}

		/// <summary>The composed style with this palette's layer edits, hidden layers and any flash applied.</summary>
		public NativeMapStyle TuneLayers(NativeMapStyle composed, IReadOnlyDictionary<string, string> owners)
		{
			_composed = composed;
			_owners = owners;
			ScheduleRefresh();

			var edits = LayerEdits;
			var hidden = Hidden;
			if (edits.Count == 0 && hidden.Count == 0 && !_flashOn) return composed;

			var layers = new List<StyleLayer>(composed.Layers.Count);
			foreach (var layer in composed.Layers)
			{
				if (hidden.Contains(layer.Id)) continue;
				var flash = _flashOn && layer.Id == _flashId;
				if (!edits.TryGetValue(layer.Id, out var props) && !flash)
				{
					layers.Add(layer);
					continue;
				}
				var copy = MapTunerReflect.Clone(layer);
				var seeThrough = IsSeeThroughWater(layer);
				foreach (var (name, text) in props ?? new Dictionary<string, string>())
				{
					var p = MapTunerReflect.PropertiesOf(copy.GetType()).FirstOrDefault(x => x.Property.Name == name).Property;
					if (p is null || (seeThrough && IsColor(p))) continue;
					if (MapTunerReflect.TryParse(p, text, out var value)) MapTunerReflect.Write(copy, p, value);
				}
				if (flash && MapTunerReflect.MainColor(copy) is { } main) MapTunerReflect.Write(copy, main, Flash);
				layers.Add(copy);
			}
			try
			{
				return new NativeMapStyle(composed.Name, layers);
			}
			catch (ArgumentException ex)
			{
				_logger.LogWarning(ex, "Map Tuner: the tuned style was refused; drawing it untuned");
				return composed;
			}
		}

		// BACKDROP WATER (the user's call, 2026-12-14: "The color selections should only apply to non-backdrop modes").
		// While a backdrop is on, the theme draws the water see-through (MapBasemap.Theme, ProtomapsTheme waterOpacity):
		// the water fills KNOCK OUT what is under them and the background (the ocean) is drawn below full alpha. A saved
		// layer colour there is a solid colour from a no-backdrop session, and put on last it painted the ocean opaque
		// over the backdrop. So on those layers a colour edit is skipped: it stays saved and comes back with Backdrop
		// None. Other edits on them (widths, opacity) and every other layer's edits still apply. Palette edits are safe
		// already: the theme scales the palette's water alpha by the tint itself.
		private static bool IsSeeThroughWater(StyleLayer layer) =>
			layer is FillStyleLayer { Knockout: true } || layer is BackgroundStyleLayer { Color.A: < 1f };

		private static bool IsColor(System.Reflection.PropertyInfo p) =>
			p.PropertyType == typeof(ColorRgba) || p.PropertyType == typeof(ColorRgba?);

		/// <summary>Called on every camera change; keeps the faded rows and curves current while the zoom moves.</summary>
		public void OnZoomChanged()
		{
			if (!IsOpen) return;
			var zoom = _zoom();
			if (Math.Abs(zoom - _lastZoom) < 0.05) return;
			UpdateDrawn();
		}

		// ===== Rows ======================================================================================

		// Coalesced: a burst of style rebuilds refreshes the rows once.
		private void ScheduleRefresh()
		{
			if (!IsOpen || _refreshQueued) return;
			_refreshQueued = true;
			_dispatcher.TryEnqueue(DispatcherQueuePriority.Low, () =>
			{
				_refreshQueued = false;
				RefreshRows();
			});
		}

		private void RefreshRows()
		{
			if (_palette is { } palette)
			{
				if (_paletteRowsFor != palette.Name) BuildPaletteRows(palette);
				foreach (var row in _paletteRows)
					row.NowText = PaletteEdits.TryGetValue(row.Path, out var text) ? text : row.OriginalText;
				EditingText = $"Editing: the {palette.Name} map palette. Edits are kept per palette.";
			}

			if (_composed is { } composed)
			{
				var edits = LayerEdits;
				var hidden = Hidden;
				var order = new List<MapTunerLayer>(composed.Layers.Count);
				foreach (var layer in composed.Layers)
				{
					var isBasemap = !_owners.ContainsKey(layer.Id);
					var group = GroupFor(layer, isBasemap);
					if (!_layerRows.TryGetValue(layer.Id, out var row) || row.Layer.GetType() != layer.GetType())
						_layerRows[layer.Id] = row = new MapTunerLayer(layer, isBasemap, group);
					row.Layer = layer;
					row.Group = group;
					edits.TryGetValue(layer.Id, out var props);
					foreach (var p in row.Properties)
					{
						p.OriginalText = MapTunerReflect.Read(layer, p.Property);
						p.NowText = props is not null && props.TryGetValue(p.Name, out var text) ? text : p.OriginalText;
						p.PaletteLink = isBasemap && _linkOf.TryGetValue((layer.Id, p.Name), out var link) ? link : "";
					}
					row.IsHidden = hidden.Contains(layer.Id);
					row.Refresh();
					order.Add(row);
				}
				_layerOrder = order;
				if (_selectedLayer is not null && !order.Contains(_selectedLayer)) SelectedLayer = null;
			}
			UpdateDrawn();
			Rebuild();
		}

		private void BuildPaletteRows(ProtomapsPalette palette)
		{
			SelectedValue = null;
			_paletteRows.Clear();
			var group = "Land";
			foreach (var p in OrderedProperties(typeof(ProtomapsPalette)))
			{
				if (p.Name == nameof(ProtomapsPalette.Name)) continue;
				group = p.Name switch
				{
					nameof(ProtomapsPalette.Earth) => "Land",
					nameof(ProtomapsPalette.Water) => "Water",
					nameof(ProtomapsPalette.Highway) => "Roads",
					nameof(ProtomapsPalette.CountryBoundary) => "Boundaries",
					nameof(ProtomapsPalette.WaterLabel) => "Labels",
					_ => group,
				};
				if (p.Name == nameof(ProtomapsPalette.Landcover))
				{
					if (palette.Landcover is not { } landcover) continue; // this palette draws no land cover
					foreach (var lp in OrderedProperties(typeof(ProtomapsPaletteLandcover)))
					{
						if (MapTunerReflect.KindOf(lp) is { } lk)
							_paletteRows.Add(new MapTunerPaletteValue("Landcover." + lp.Name, "Landcover", lk, lp, MapTunerReflect.Read(landcover, lp)));
					}
					continue;
				}
				if (MapTunerReflect.KindOf(p) is { } kind)
					_paletteRows.Add(new MapTunerPaletteValue(p.Name, group, kind, p, MapTunerReflect.Read(palette, p)));
			}
			FindLinks(palette);
			_paletteRowsFor = palette.Name;
		}

		private static IEnumerable<PropertyInfo> OrderedProperties(Type type) =>
			type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
				.Where(p => p.CanWrite && p.Name != "EqualityContract")
				.OrderBy(p => p.MetadataToken);

		// See LINKS in the header.
		private void FindLinks(ProtomapsPalette palette)
		{
			_linkOf.Clear();
			var baseLayers = ProtomapsTheme.Create(palette).Layers.ToDictionary(l => l.Id);
			foreach (var row in _paletteRows)
			{
				var probe = row.IsNumber
					? MapTunerText.Number((MapTunerText.TryNumber(row.OriginalText, out var n) ? n : 0) + 1.37)
					: SentinelColor;
				var changed = WithEdits(palette, new Dictionary<string, string> { [row.Path] = probe });
				var used = new List<string>();
				foreach (var layer in ProtomapsTheme.Create(changed).Layers)
				{
					if (!baseLayers.TryGetValue(layer.Id, out var before))
					{
						used.Add(layer.Id); // an optional colour switched on adds layers
						continue;
					}
					var props = MapTunerReflect.DifferingProperties(before, layer).ToList();
					if (props.Count == 0) continue;
					used.Add(layer.Id);
					foreach (var prop in props) _linkOf.TryAdd((layer.Id, prop), row.Path);
				}
				row.UsedByText = used.Count == 0 ? "no layer at this palette's settings" : string.Join(", ", used);
				row.UsedByCount = used.Count == 1 ? "1 layer" : $"{used.Count} layers";
			}
		}

		// Basemap layers by theme part; overlay layers by overlay.
		private string GroupFor(StyleLayer layer, bool isBasemap)
		{
			if (!isBasemap) return "Overlay: " + _owners[layer.Id];
			var id = layer.Id;
			if (layer is SymbolStyleLayer) return "Labels";
			if (id.StartsWith("water", StringComparison.Ordinal)) return "Water";
			if (id.StartsWith("roads_tunnels", StringComparison.Ordinal)) return "Tunnels";
			if (id.StartsWith("roads_bridges", StringComparison.Ordinal)) return "Bridges";
			if (id.StartsWith("buildings", StringComparison.Ordinal)) return "Buildings";
			if (id.StartsWith("boundaries", StringComparison.Ordinal)) return "Boundaries";
			if (id.StartsWith("roads", StringComparison.Ordinal)) return "Roads";
			return "Background and land";
		}

		private void UpdateDrawn()
		{
			var zoom = _zoom();
			_lastZoom = zoom;
			foreach (var row in _layerOrder) row.IsDrawn = !row.IsHidden && row.Layer.IsVisibleAt(zoom);
			foreach (var group in Groups) group.RefreshSummary();
			if (_selectedLayer is { } selected) UpdateCurves(selected);

			int overlays = _layerOrder.Count(r => !r.IsBasemap);
			StatusText = IsPicking
				? "Picking: each click on the map lists the layers drawn there. Overlay cards don't open meanwhile."
				: IsLayersMode
					? $"{_layerOrder.Count - overlays} theme and {overlays} overlay layers, bottom to top. Faded: not drawn at zoom {zoom:0.0}."
					: $"{_paletteRows.Count} palette values. Map at zoom {zoom:0.0}.";
			UpdateFooter();
		}

		private void UpdateCurves(MapTunerLayer row)
		{
			var zoom = _zoom();
			foreach (var p in row.Properties) p.UpdateCurve(zoom);
		}

		// Rebuilds the group list only when what it holds changed, so an edit (which recomposes the style and refreshes
		// the rows) never tears down the editor being typed in.
		private void Rebuild()
		{
			bool filtering = Filter.Length > 0;
			var groups = new List<(string Title, string Note, List<MapTunerPaletteValue> Values, List<MapTunerLayer> Layers, bool ForceOpen)>();

			if (IsLayersMode)
			{
				bool Keep(MapTunerLayer r) =>
					(!filtering || r.Id.Contains(Filter, StringComparison.OrdinalIgnoreCase) || r.FromText.Contains(Filter, StringComparison.OrdinalIgnoreCase))
					&& (!EditedOnly || r.IsEdited);
				if (_picked.Count > 0)
				{
					groups.Add((_pickedTitle, "First: the layer drawn on top at the click. Then everything else drawn there, top-most first. Labels can't be picked.",
						new(), _picked.Where(Keep).ToList(), true));
				}
				foreach (var g in _layerOrder.Where(Keep).GroupBy(r => r.Group))
				{
					var note = g.Key.StartsWith("Overlay: ", StringComparison.Ordinal)
						? "Added by the overlay; its layers come and go with its data."
						: "";
					groups.Add((g.Key, note, new(), g.ToList(), filtering || EditedOnly));
				}
			}
			else
			{
				bool Keep(MapTunerPaletteValue v) =>
					(!filtering || v.Path.Contains(Filter, StringComparison.OrdinalIgnoreCase) || v.UsedByText.Contains(Filter, StringComparison.OrdinalIgnoreCase))
					&& (!EditedOnly || v.IsEdited);
				foreach (var g in _paletteRows.Where(Keep).GroupBy(v => v.Group))
				{
					var note = g.Key == "Landcover" ? "Low-zoom land cover; it fades out by zoom 7." : "";
					groups.Add((g.Key, note, g.ToList(), new(), filtering || EditedOnly));
				}
			}

			var signature = ModeIndex + "|" + string.Join(";", groups.Select(g =>
				g.Title + ":" + string.Join(",", g.Values.Select(v => v.Path)) + string.Join(",", g.Layers.Select(l => l.Id))));
			if (signature == _groupsSignature)
			{
				foreach (var group in Groups) group.RefreshSummary();
				return;
			}
			_groupsSignature = signature;

			foreach (var group in Groups) group.PropertyChanged -= OnGroupChanged;
			Groups.Clear();
			foreach (var (title, note, values, layers, forceOpen) in groups)
			{
				var stateKey = ModeIndex + "|" + title;
				var open = forceOpen || (_expanded.TryGetValue(stateKey, out var saved) ? saved : !title.StartsWith("Overlay: ", StringComparison.Ordinal));
				var group = new MapTunerGroup(title, note, values, layers, open);
				group.PropertyChanged += OnGroupChanged;
				Groups.Add(group);
			}
		}

		private void OnGroupChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
		{
			if (sender is MapTunerGroup group && e.PropertyName == nameof(MapTunerGroup.IsExpanded))
				_expanded[ModeIndex + "|" + group.Title] = group.IsExpanded;
		}

		// ===== Palette edits =============================================================================

		/// <summary>The palette with <paramref name="edits"/> (path to text) applied to a copy; the same instance when none apply.</summary>
		private ProtomapsPalette WithEdits(ProtomapsPalette palette, IReadOnlyDictionary<string, string> edits)
		{
			if (edits.Count == 0) return palette;
			var copy = MapTunerReflect.Clone(palette);
			var landcover = copy.Landcover is { } lc ? MapTunerReflect.Clone(lc) : null;
			foreach (var (path, text) in edits)
			{
				object target = copy;
				var name = path;
				if (path.StartsWith("Landcover.", StringComparison.Ordinal))
				{
					if (landcover is null) continue;
					target = landcover;
					name = path["Landcover.".Length..];
				}
				var p = target.GetType().GetProperty(name);
				if (p is null || MapTunerReflect.KindOf(p) is null || !MapTunerReflect.TryParse(p, text, out var value)) continue;
				MapTunerReflect.Write(target, p, value);
			}
			if (landcover is not null) MapTunerReflect.Write(copy, typeof(ProtomapsPalette).GetProperty(nameof(ProtomapsPalette.Landcover))!, landcover);
			return copy;
		}

		/// <summary>Sets a palette value from text; false (and nothing changes) when it doesn't parse.</summary>
		public bool SetPaletteText(MapTunerPaletteValue row, string text)
		{
			if (!MapTunerReflect.TryParse(row.Property, text, out var value)) return false;
			var normal = Normalize(row.Property, value);
			// Controls echo their bound value back when they load (a slider, a switch, the colour field): not an edit.
			if (normal == row.NowText) return true;
			if (normal == row.OriginalText) PaletteEdits.Remove(row.Path);
			else PaletteEdits[row.Path] = normal;
			row.NowText = normal;
			_tuned = null;
			AfterEdit();
			return true;
		}

		public void SetPaletteColor(MapTunerPaletteValue row, Windows.UI.Color color)
		{
			var text = MapTunerPaletteValue.ToText(color);
			if (text != row.NowText) SetPaletteText(row, text);
		}

		/// <summary>Switches an optional colour on (starting from the colour it stands in for) or off.</summary>
		public void SetPaletteOn(MapTunerPaletteValue row, bool on)
		{
			if (!row.IsOptional || on == row.IsOn) return;
			if (!on)
			{
				SetPaletteText(row, MapTunerText.None);
				return;
			}
			var standIn = row.Path switch
			{
				nameof(ProtomapsPalette.Interstate) => nameof(ProtomapsPalette.Highway),
				nameof(ProtomapsPalette.CountyBoundary) => nameof(ProtomapsPalette.Boundary),
				_ => "",
			};
			var start = row.OriginalText != MapTunerText.None ? row.OriginalText
				: _paletteRows.FirstOrDefault(r => r.Path == standIn)?.NowText ?? "#808080FF";
			SetPaletteText(row, start);
		}

		public void StepPalette(MapTunerPaletteValue row, double amount)
		{
			if (!MapTunerText.TryColor(row.NowText, out var c)) return;
			float Step(float v) => Math.Clamp(v + (float)amount, 0f, 1f);
			SetPaletteText(row, MapTunerText.Color(new ColorRgba(Step(c.R), Step(c.G), Step(c.B), c.A)));
		}

		public void ResetPalette(MapTunerPaletteValue row) => SetPaletteText(row, row.OriginalText);

		// ===== Layer edits ===============================================================================

		/// <summary>Sets one layer property from text; false (and nothing changes) when it doesn't parse.</summary>
		public bool SetLayerText(MapTunerLayerProperty prop, string text)
		{
			if (!MapTunerReflect.TryParse(prop.Property, text, out var value)) return false;
			var normal = Normalize(prop.Property, value);
			if (normal == prop.NowText) return true; // a control echoing its bound value: not an edit
			var edits = LayerEdits;
			var id = prop.Owner.Id;
			if (normal == prop.OriginalText)
			{
				if (edits.TryGetValue(id, out var props))
				{
					props.Remove(prop.Name);
					if (props.Count == 0) edits.Remove(id);
				}
			}
			else
			{
				GetOrAdd(edits, id)[prop.Name] = normal;
			}
			prop.NowText = normal;
			prop.Owner.Refresh();
			if (prop.Owner.IsSelected) prop.UpdateCurve(_zoom());
			AfterEdit();
			return true;
		}

		public void SetLayerColor(MapTunerLayerProperty prop, Windows.UI.Color color)
		{
			var text = MapTunerPaletteValue.ToText(color);
			if (text != prop.NowText) SetLayerText(prop, text);
		}

		/// <summary>Applies the stops editor (its rows and base); false when a row doesn't parse or zooms don't increase.</summary>
		public bool CommitStops(MapTunerLayerProperty prop) => prop.StopsText() is { } text && SetLayerText(prop, text);

		/// <summary>Adds a stop two zooms past the last, with the last value.</summary>
		public void AddStop(MapTunerLayerProperty prop)
		{
			if (!MapTunerText.TryZoom(prop.NowText, out var value) || value.IsConstant) return;
			var (z, v) = value.Stops[^1];
			SetLayerText(prop, prop.NowText + "," + MapTunerText.Number(z + 2) + ":" + MapTunerText.Number(v));
		}

		public void RemoveStop(MapTunerStop stop)
		{
			var prop = stop.Owner;
			if (prop.Stops.Count <= 1) return;
			prop.Stops.Remove(stop);
			if (!CommitStops(prop)) prop.SyncStops(); // refused: show what is drawn again
		}

		/// <summary>A constant becomes stops (the same value at zoom 0 and 22), ready to shape.</summary>
		public void MakeVarying(MapTunerLayerProperty prop)
		{
			if (!prop.IsConstant) return;
			SetLayerText(prop, $"1|0:{prop.NowText},22:{prop.NowText}");
		}

		/// <summary>Stops become one constant: the value at the map's zoom now.</summary>
		public void MakeConstant(MapTunerLayerProperty prop)
		{
			if (!prop.IsVarying) return;
			SetLayerText(prop, prop.ValueAt(_zoom()));
		}

		public void ResetLayerProperty(MapTunerLayerProperty prop) => SetLayerText(prop, prop.OriginalText);

		public void ResetLayer(MapTunerLayer row)
		{
			LayerEdits.Remove(row.Id);
			Hidden.Remove(row.Id);
			foreach (var p in row.Properties) p.NowText = p.OriginalText;
			row.IsHidden = false;
			row.Refresh();
			if (row.IsSelected) UpdateCurves(row);
			AfterEdit();
		}

		public void ToggleHidden(MapTunerLayer row)
		{
			if (row.IsHidden) Hidden.Remove(row.Id);
			else Hidden.Add(row.Id);
			row.IsHidden = !row.IsHidden;
			row.Refresh();
			AfterEdit();
		}

		// The text a value reads as once set, so "1.50" and "1.5" (or "#fff" and "#FFFFFFFF") count as the same.
		private static string Normalize(PropertyInfo p, object? value) => MapTunerReflect.Format(p, value);

		// ===== Reset, footer, saving =====================================================================

		public void ResetAll()
		{
			PaletteEdits.Clear();
			LayerEdits.Clear();
			Hidden.Clear();
			_tuned = null;
			foreach (var row in _paletteRows) row.NowText = row.OriginalText;
			foreach (var row in _layerOrder)
			{
				foreach (var p in row.Properties) p.NowText = p.OriginalText;
				row.IsHidden = false;
				row.Refresh();
			}
			AfterEdit();
		}

		private void AfterEdit()
		{
			StyleChanged?.Invoke(this, EventArgs.Empty);
			foreach (var group in Groups) group.RefreshSummary();
			UpdateFooter();
			_saveTimer.Stop();
			_saveTimer.Start();
		}

		private void UpdateFooter()
		{
			int values = PaletteEdits.Count;
			int layers = LayerEdits.Keys.Union(Hidden).Count();
			HasEdits = values + layers > 0;
			FooterText = !HasEdits ? "No edits"
				: $"{values} palette {(values == 1 ? "value" : "values")}, {layers} {(layers == 1 ? "layer" : "layers")} edited, saved";
		}

		private sealed class Saved
		{
			// Palette name, then palette path, then the value's text.
			public Dictionary<string, Dictionary<string, string>> Palettes { get; set; } = new();

			// Palette name, then layer id, then property name, then the value's text.
			public Dictionary<string, Dictionary<string, Dictionary<string, string>>> Layers { get; set; } = new();

			// Palette name, then the hidden layer ids.
			public Dictionary<string, List<string>> Hidden { get; set; } = new();
		}

		private void Load()
		{
			try
			{
				if (File.Exists(_overridesPath))
					_saved = JsonSerializer.Deserialize<Saved>(File.ReadAllText(_overridesPath)) ?? new();
			}
			catch (Exception ex)
			{
				_logger.LogWarning(ex, "Map Tuner: could not read {Path}", _overridesPath);
				_saved = new();
			}
		}

		private void Save()
		{
			try
			{
				File.WriteAllText(_overridesPath, JsonSerializer.Serialize(_saved, new JsonSerializerOptions { WriteIndented = true }));
			}
			catch (Exception ex)
			{
				_logger.LogWarning(ex, "Map Tuner: could not write {Path}", _overridesPath);
			}
		}

		/// <summary>Puts this palette's edits on the clipboard: palette values as C# for a "with", layer edits as a list.</summary>
		public void CopyChanges()
		{
			var text = new StringBuilder();
			text.AppendLine($"// Map Tuner edits for the {Key} palette");
			if (PaletteEdits.Count > 0)
			{
				text.AppendLine("// Palette values (ProtomapsPalette." + Key.Replace(" ", "") + ".cs):");
				foreach (var (path, value) in PaletteEdits.OrderBy(e => e.Key))
				{
					var was = _paletteRows.FirstOrDefault(r => r.Path == path)?.OriginalText ?? "?";
					text.AppendLine($"{path} = {AsCode(value)}, // was {AsCode(was)}");
				}
			}
			if (LayerEdits.Count > 0)
			{
				text.AppendLine("// Layer properties (zoom values: base|zoom:value,...):");
				foreach (var (id, props) in LayerEdits.OrderBy(e => e.Key))
				{
					foreach (var (name, value) in props.OrderBy(e => e.Key))
					{
						var was = _layerRows.TryGetValue(id, out var row)
							? row.Properties.FirstOrDefault(p => p.Name == name)?.OriginalText ?? "?"
							: "?";
						text.AppendLine($"{id}.{name} = {value} // was {was}");
					}
				}
			}
			foreach (var id in Hidden) text.AppendLine($"{id}: hidden");
			var package = new DataPackage();
			package.SetText(text.ToString());
			Clipboard.SetContent(package);
		}

		// A colour as the palettes write it: Hex("#rrggbb"), with alpha only when it isn't solid.
		private static string AsCode(string text)
		{
			if (text == MapTunerText.None) return "null";
			if (!text.StartsWith('#') || text.Length != 9) return text;
			var rgb = text[1..7].ToLowerInvariant();
			return text.EndsWith("FF", StringComparison.OrdinalIgnoreCase) ? $"Hex(\"#{rgb}\")" : $"Hex(\"#{rgb}{text[7..].ToLowerInvariant()}\")";
		}

		// ===== Show me and Pick ==========================================================================

		/// <summary>Flashes a layer magenta a few times on the map (a colour change only, so no tiles reload).</summary>
		public void ShowMe(MapTunerLayer row)
		{
			if (row.IsHidden || MapTunerReflect.MainColor(row.Layer) is null) return;
			_flashId = row.Id;
			_flashTicks = 0;
			_flashOn = false;
			_flashTimer.Stop();
			_flashTimer.Start();
		}

		private void OnFlashTick()
		{
			_flashTicks++;
			_flashOn = _flashTicks % 2 == 1 && _flashTicks < 7;
			if (_flashTicks >= 7)
			{
				_flashTimer.Stop();
				_flashId = null;
			}
			StyleChanged?.Invoke(this, EventArgs.Empty);
		}

		public void StartPick()
		{
			IsPicking = true;
			UpdateDrawn();
		}

		public void StopPick()
		{
			if (!IsPicking) return;
			IsPicking = false;
			UpdateDrawn();
		}

		/// <summary>A click on the map while picking: lists the layers drawn there, top first, and selects the top one.</summary>
		public void PickAt(IReadOnlyList<FeatureHit> hits, double longitude, double latitude)
		{
			_picked = hits.Select(h => h.Layer.Id).Distinct()
				.Select(id => _layerRows.TryGetValue(id, out var row) ? row : null)
				.OfType<MapTunerLayer>().ToList();
			_pickedTitle = $"Picked: {Math.Abs(latitude):0.00} {(latitude >= 0 ? "N" : "S")}, {Math.Abs(longitude):0.00} {(longitude >= 0 ? "E" : "W")}";
			if (_picked.Count == 0) _pickedTitle += ", nothing drawn there";
			_groupsSignature = "";
			if (ModeIndex != 1) ModeIndex = 1;
			else Rebuild();
			SelectedLayer = _picked.FirstOrDefault();
			if (_picked.Count > 0) ShowMe(_picked[0]);
			Picked?.Invoke(this, EventArgs.Empty);
		}

		public void ClearPick()
		{
			_picked.Clear();
			Rebuild();
		}
	}
}
