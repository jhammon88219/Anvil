using System;
using System.Collections.Generic;
using System.Linq;

namespace Anvil.Diagnostics
{
	/// <summary>One tunable part of Anvil: its plain name, the brush behind it, and what that brush paints.</summary>
	/// <param name="Name">The name the tuner shows ("Page", "Frame").</param>
	/// <param name="Source">Where the brush is declared: <see cref="ThemeTunerCatalogue.App"/> (Controls/Styles.xaml), a
	/// control type that declares it in its own resources, or <see cref="ThemeTunerCatalogue.WinUi"/>.</param>
	/// <param name="Key">The brush's resource key.</param>
	/// <param name="Paints">What it paints, by Anvil control name.</param>
	/// <param name="Themeless">One brush for every theme (declared outside the ThemeDictionaries).</param>
	internal sealed record ThemeTunerPart(string Name, string Source, string Key, string Paints, bool Themeless = false)
	{
		/// <summary>The saved-overrides id.</summary>
		public string Id => Source + "|" + Key;
	}

	/// <summary>One entry of the tuner's side list: a window, pane or family of controls, and its parts.</summary>
	internal sealed record ThemeTunerPlaceInfo(string Title, string Note, params ThemeTunerPart[] Parts);

	// THE TUNER'S LIST: every colour of Anvil's that can be changed live, by ANVIL's names (the user's call, 2026-12-19:
	// never WinUI's names). What is not here is not listed; Pick says so when a click lands on one.
	//
	// ADDING A PART: give it its OWN brush (Styles.xaml, all three theme dictionaries, never an alias of another), use it
	// in the control, then add a line here. ThemeTunerCatalogueTests checks that each key exists where its line says.
	//
	// Important: plain data with no WinUI types, because Anvil.Tests compiles this file too.
	internal static class ThemeTunerCatalogue
	{
		public const string App = "App";
		public const string WinUi = "WinUI";
		private const string TopBar = "OverlayBar"; // only the top bar (MainWindow's TopChrome) declares its own copies
		private const string MapHost = "NativeMapHost";
		private const string Dots = "DotMatrixScrubber";
		private const string Networks = "MapControlsStripNetworkPicker";

		public static IReadOnlyList<ThemeTunerPlaceInfo> Places { get; } = new ThemeTunerPlaceInfo[]
		{
			new("Settings window", "",
				new("Page", App, "SettingsWindowPageBrush", "SettingsWindowRoot: the ground every page sits on"),
				new("Frame", App, "SettingsWindowFrameBrush", "SettingsBand and SettingsRailFace: title band and rail, one shape"),
				new("Outline", App, "SettingsWindowOutlineBrush", "SettingsBodyOutline: the line round the page"),
				new("Plate", App, "SettingsConsolePlateBrush", "SettingsConsolePlate: the card behind each set of settings"),
				new("Plate edge", App, "SettingsConsolePlateEdgeBrush", "SettingsConsolePlate: its border"),
				new("Row, hover", App, "SettingsRowHoverBrush", "SettingsConsoleRow under the pointer"),
				new("Row, selected", App, "SettingsRowSelectedBrush", "SettingsConsoleRow when selected"),
				new("Default column", App, "SettingsDefaultWellBrush", "SettingsConsolePlateDefaultWell"),
				new("Default column text", App, "SettingsDefaultValueForegroundBrush", "The values in the DEFAULT column")),

			new("Atlas window", "",
				new("Page", App, "AtlasWindowPageBrush", "AtlasWindowRoot: the ground every page sits on"),
				new("Frame", App, "AtlasWindowFrameBrush", "AtlasBand and AtlasRailFace: title band and rail, one shape"),
				new("Outline", App, "AtlasWindowOutlineBrush", "AtlasBodyOutline: the line round the page"),
				new("Site row, hover", App, "AtlasWindowRowHoverBrush", "A row in the site and event lists under the pointer"),
				new("Site row, pressed", App, "AtlasWindowRowPressedBrush", "A row while it is pressed"),
				new("Site row, selected", App, "AtlasWindowRowSelectedBrush", "The row whose details are showing"),
				new("Card", App, "AtlasWindowCardBrush", "The cards and pills on Radar sites and Past events"),
				new("Card edge", App, "AtlasWindowCardEdgeBrush", "The lines round and between cards"),
				new("Photo card", App, "AtlasWindowPhotoCardBrush", "The site photo's place"),
				new("Selected leg", App, "AtlasWindowLegSelectedBrush", "PastEventsAtlasTab: the radar leg being shown")),

			new("Top bar", "The main window's menu bar.",
				new("Face", TopBar, "OverlayBarSurfaceBrush", "TopChrome: the bar itself"),
				new("Face, hover", TopBar, "OverlayBarSurfaceHoverBrush", "The window keys under the pointer")),

			new("Overlay bars", "The bottom bar, the map tools and the pane selectors.",
				new("Face", App, "OverlayBarSurfaceBrush", "OverlayBar: the bar itself"),
				new("Face, hover", App, "OverlayBarSurfaceHoverBrush", "OverlayBar keys under the pointer"),
				new("Raised", App, "OverlayBarSurfaceRaisedBrush", "The map tools and the tabs on them"),
				new("Raised, hover", App, "OverlayBarSurfaceRaisedHoverBrush", "Raised parts under the pointer"),
				new("Picked key", App, "OverlayBarSurfaceElevatedBrush", "MapControlsStrip and SegmentedPicker: the picked key"),
				new("Picked key, hover", App, "OverlayBarSurfaceElevatedHoverBrush", "The picked key under the pointer"),
				new("Locked key", App, "SegmentLockedSelectedBrush", "SegmentedPicker: the picked key when the choice is locked"),
				new("Floating outline", App, "FloatingHairlineBrush", "PlateOutline: the line round the floating boxes"),
				new("Divider lines", "MapControlsStripSeparator", "MapControlsStripSeparatorBrush", "MapControlsStripSeparator: the lines between tools")),

			new("Sections", "PastCast, NowCast and ForeCast.",
				new("Section", App, "TemporalPaneSurfaceBrush", "DockHost: behind every section"),
				new("Pane name tag", "PaneNameTag", "PaneNameTagSurfaceBrush", "PaneNameTag: the small name on each map pane"),
				new("Section frames", App, "SectionFrameBrush", "The frame around each docked section"),
				new("Selected Details, empty", App, "SelectedDetailsEmptyOutlineBrush", "TemporalPaneSelectedDetailsContent: its dotted outline"),
				new("Chrome hairlines", App, "TemporalPaneGripLineBrush", "The lines along the top bar and around the tabs"),
				new("Layer header", App, "SectionHeaderBackground", "DragMoveLayerExpander: its header"),
				new("Layer header, hover", App, "SectionHeaderPointerOverBackground", "The header under the pointer"),
				new("Layer header, dragged", App, "SectionHeaderLiftedBackground", "The header while you drag it"),
				new("Layer body", App, "SectionBodyBackground", "DragMoveLayerExpander: the open part"),
				new("Layer row, hover", App, "SectionRowHoverBrush", "A layer's row under the pointer"),
				new("Layer edge", App, "SectionBorderBrush", "DragMoveLayerExpander: the line round it"),
				new("Layer key", App, "TemporalPaneLayerKeyFaceBrush", "TemporalPaneLayerKey: a layer in a small Layers section"),
				new("Layer key, hover", App, "TemporalPaneLayerKeyHoverBrush", "The key under the pointer"),
				new("Layer key, hidden", App, "TemporalPaneLayerKeyHiddenBrush", "A hidden layer's key when it has only its mark"),
				new("Layer key, line", App, "TemporalPaneLayerKeyLineBrush", "The unlit part of the key's opacity line"),
				new("Activity row, hover", App, "ActivityRowHoverBrush", "An activity row under the pointer")),

			new("Discussion windows", "Outlook and mesoscale discussions.",
				new("Page", App, "DiscussionWindowPageBrush", "The ground the text sits on"),
				new("Band", App, "DiscussionWindowBandBrush", "The title band"),
				new("Card", App, "DiscussionWindowCardBrush", "OutlookDiscussionWindow: the cards in the text")),

			new("Basemap setup", "The map setup window shown before Anvil.",
				new("Page", App, "BasemapSetupWindowPageBrush", "The ground"),
				new("Card", App, "BasemapSetupWindowCardBrush", "The Online and Offline cards")),

			new("Map", "Drawn over the map.",
				new("Readout", MapHost, "MapReadoutBrush", "The ruler's reading"),
				new("Readout text", MapHost, "MapReadoutTextBrush", "The ruler's reading"),
				new("Readout edge", MapHost, "MapReadoutEdgeBrush", "The ruler's reading"),
				new("Place name", MapHost, "MapPlaceChipBrush", "The pin's name"),
				new("Place name text", MapHost, "MapPlaceChipTextBrush", "The pin's name"),
				new("Place name edge", MapHost, "MapPlaceChipEdgeBrush", "The pin's name"),
				new("Marker", MapHost, "MapMarkerInkBrush", "Your location and the pin"),
				new("Marker ring", MapHost, "MapMarkerRingBrush", "The ring round a marker"),
				new("Inspect cross", MapHost, "MapInspectCrossBrush", "Inspect's mirrored cross"),
				new("Inspect cross halo", MapHost, "MapInspectCrossHaloBrush", "Behind the cross"),
				new("Inspect tag", MapHost, "MapInspectTagBrush", "Inspect's product name"),
				new("Inspect swatch edge", MapHost, "MapInspectSwatchEdgeBrush", "Round Inspect's colour swatch"),
				new("Outlook note", MapHost, "MapOutlookNoteBrush", "The no risk areas sentence"),
				new("Outlook note halo", MapHost, "MapOutlookNoteHaloBrush", "Behind that sentence"),
				new("Groove edge", MapHost, "MapGrooveEdgeBrush", "Between map panes")),

			new("Loop dots", "DotMatrixScrubber.",
				new("Empty", Dots, "DotMatrixEmptyBrush", "A frame not loaded"),
				new("Filling", Dots, "DotMatrixFillingBrush", "A frame loading"),
				new("Ready", Dots, "DotMatrixReadyBrush", "A frame ready to play"),
				new("Current", Dots, "DotMatrixCurrentBrush", "The frame on the map")),

			new("Radar networks", "The network picker's icons. The same colour in every theme.",
				new("NEXRAD", Networks, "NexradHueBrush", "MapControlsStripNetworkPicker: its NEXRAD mark", Themeless: true),
				new("TDWR", Networks, "TdwrHueBrush", "MapControlsStripNetworkPicker: its TDWR mark", Themeless: true),
				new("Research", Networks, "ResearchHueBrush", "MapControlsStripNetworkPicker: its research mark", Themeless: true)),

			new("Storage bar", "Settings, Storage. The same colour in every theme.",
				new("Maps", App, "StorageMapsBrush", "The usage bar, its key and the table", Themeless: true),
				new("Radar volumes", App, "StorageRadarVolumesBrush", "The usage bar, its key and the table", Themeless: true),
				new("Radar diagnostics", App, "StorageRadarDiagnosticsBrush", "The usage bar, its key and the table", Themeless: true),
				new("Weather data", App, "StorageWeatherDataBrush", "The usage bar, its key and the table", Themeless: true),
				new("Logs", App, "StorageLogsBrush", "The usage bar, its key and the table", Themeless: true),
				new("Usage history", App, "StorageUsageHistoryBrush", "The usage bar, its key and the table", Themeless: true)),

			new("Reset keys", "CautionResetButton, wherever one appears.",
				new("Face", App, "SettingsCautionBackgroundBrush", "CautionResetButton"),
				new("Edge", App, "SettingsCautionBorderBrush", "CautionResetButton"),
				new("Text", App, "SettingsCautionForegroundBrush", "CautionResetButton, and the edited dots here"),
				new("Face, hover", App, "SettingsCautionBackgroundPointerOverBrush", "Under the pointer"),
				new("Edge, hover", App, "SettingsCautionBorderPointerOverBrush", "Under the pointer"),
				new("Text, hover", App, "SettingsCautionForegroundPointerOverBrush", "Under the pointer"),
				new("Face, pressed", App, "SettingsCautionBackgroundPressedBrush", "While pressed"),
				new("Edge, pressed", App, "SettingsCautionBorderPressedBrush", "While pressed"),
				new("Text, pressed", App, "SettingsCautionForegroundPressedBrush", "While pressed")),

			new("Anvil text", "Shared: every label in Anvil uses one of these.",
				new("Primary", WinUi, "TextFillColorPrimaryBrush", "Titles and main text"),
				new("Secondary", WinUi, "TextFillColorSecondaryBrush", "Labels and details"),
				new("Tertiary", WinUi, "TextFillColorTertiaryBrush", "Hints and captions"),
				new("Disabled", WinUi, "TextFillColorDisabledBrush", "Text you can't use right now")),

			new("Lines and status", "Shared: used by many parts of Anvil at once.",
				new("Thin lines", WinUi, "CardStrokeColorDefaultSolidBrush", "Dividers, and the edges of tabs and swatches"),
				new("Warning", WinUi, "SystemFillColorCautionBrush", "Anything marked as a caution"),
				new("Error", WinUi, "SystemFillColorCriticalBrush", "Anything that failed"),
				new("Good", WinUi, "SystemFillColorSuccessBrush", "Anything done or live")),

			new("Dev tools windows", "Theme Tuner, Map Tuner and Dev Tools.",
				new("Page", App, "DevToolsWindowPageBrush", "The ground"),
				new("Band", App, "DevToolsWindowBandBrush", "The title band, and the editor below here")),
		};

		private static readonly Dictionary<string, (ThemeTunerPart Part, ThemeTunerPlaceInfo Place)> ById =
			Places.SelectMany(place => place.Parts.Select(part => (part, place)))
				.ToDictionary(x => x.part.Id, x => (x.part, x.place), StringComparer.Ordinal);

		/// <summary>The part a brush id (Source|Key) belongs to, or null when Anvil has no name for it.</summary>
		public static (ThemeTunerPart Part, ThemeTunerPlaceInfo Place)? Find(string id) =>
			ById.TryGetValue(id, out var found) ? found : null;

		/// <summary>The theme-less parts one source declares.</summary>
		public static IEnumerable<ThemeTunerPart> ThemelessOf(string source) =>
			ById.Values.Select(x => x.Part).Where(p => p.Themeless && p.Source == source);

		// ----- Saved edits from before parts had their own brushes -----

		private const string FormatKey = "Format", PartsKey = "Parts", PartsVersion = "2";

		private static readonly (string Shared, string[] Parts)[] SplitBrushes =
		{
			("App|OverlayBarSurfaceBrush", new[]
			{
				"App|SettingsWindowPageBrush", "App|AtlasWindowPageBrush", "App|TemporalPaneSurfaceBrush",
				"App|DiscussionWindowPageBrush", "App|BasemapSetupWindowPageBrush", "App|DevToolsWindowPageBrush",
			}),
			("App|OverlayBarSurfaceRaisedBrush", new[]
			{
				"App|SettingsWindowFrameBrush", "App|AtlasWindowFrameBrush", "App|AtlasWindowRowHoverBrush",
				"App|DiscussionWindowBandBrush",
				"App|DiscussionWindowCardBrush", "App|BasemapSetupWindowCardBrush", "App|DevToolsWindowBandBrush",
			}),
		};

		/// <summary>
		/// Brings a saved-edits file (theme, then Source|Key, then hex) up to the per-part brushes, ONCE (a marker entry
		/// records it): an edit to a brush the parts used to share is copied to each part, so nothing changes on screen.
		/// Edits to a brush the tuner no longer lists are taken out, since nothing could reset them.
		/// </summary>
		/// <returns>False when the file was already up to date. <paramref name="dropped"/> = the ids taken out.</returns>
		public static bool Migrate(Dictionary<string, Dictionary<string, string>> overrides, out List<string> dropped)
		{
			dropped = new List<string>();
			if (overrides.TryGetValue(FormatKey, out var format) && format.TryGetValue(PartsKey, out var v) && v == PartsVersion) return false;

			foreach (var (theme, map) in overrides)
			{
				if (!IsTheme(theme)) continue;
				foreach (var (shared, parts) in SplitBrushes)
				{
					if (!map.TryGetValue(shared, out var hex)) continue;
					foreach (var part in parts) map.TryAdd(part, hex);
				}
				foreach (var id in map.Keys.Where(id => Find(id) is null).ToList())
				{
					map.Remove(id);
					dropped.Add(theme + " " + id);
				}
			}
			overrides[FormatKey] = new Dictionary<string, string> { [PartsKey] = PartsVersion };
			return true;
		}

		/// <summary>True for an entry of the saved-edits file that holds a theme's edits (not the format marker).</summary>
		public static bool IsTheme(string key) => key is "Dark" or "Light";
	}
}
