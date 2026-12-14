using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI;

namespace Anvil.Diagnostics
{
	// THEME TUNER (Debug builds only; removable: this folder, Controls/Windows/ThemeTunerWindow, the Dev menu in
	// MainWindow.xaml, the #if DEBUG blocks in MainWindow.xaml.cs, and MapViewModel.IsThemeTunerOpen).
	//
	// Recolours Anvil's theme LIVE, brush by brush, so a palette can be tuned by eye instead of by edit-build-run.
	//
	// HOW AN EDIT GOES LIVE (docs/theming.md, "brush mutation"): the tuner never swaps dictionaries. It finds the
	// SolidColorBrush instances that the theme dictionaries hand out and sets their Color in place; every element
	// already drawing with that instance repaints. Swapping or re-adding dictionaries would NOT reach loaded elements.
	//
	// Important: WHICH DICTIONARY. The theme is pinned on the main window's root (RequestedTheme), not on the
	// Application, so the brushes are read straight out of ThemeDictionaries by the DRAWN theme ("Default" or "Dark"
	// for dark, "Light"). Never resolve a theme brush through Application.Resources.TryGetValue: it answers for
	// Application.RequestedTheme, which Anvil does not use.
	//
	// WHERE BRUSHES LIVE (each a "source"):
	// - App: Controls/Styles.xaml's ThemeDictionaries (merged into App.Resources).
	// - WinUI: XamlControlsResources. SHARED: an edit recolours every control of that kind, everywhere.
	// - A control type: its own UserControl.Resources ThemeDictionaries. One COPY PER INSTANCE, so an edit is written
	//   to every copy the last scan found. A control loaded after the scan keeps the XAML value until the next scan
	//   (Rescan, a panel window opening, or a theme change all scan and re-apply).
	// - Unnamed: a brush on screen that no theme dictionary owns (a hard-coded colour). Listed, never tuned.
	//
	// Important: ALIASES. A key declared as {StaticResource OtherKey} IS the other key's instance: editing either edits
	// both (the row says "alias of"). Saving keeps only the row that was edited, so the two never fight.
	// Important: a Color resource (not a brush) cannot be changed live; the tuner lists brushes only.
	//
	// THE SCAN walks the visual tree of the main window and every open panel window (template parts included) and
	// counts which brush instances elements draw with (Background, BorderBrush, Fill, Stroke, and the Foreground of
	// whatever draws text or icons). It sees only what is loaded and in its current visual state: a hover brush counts
	// only while hovered.
	//
	// SAVING: edits go to ThemeTunerOverrides.json in LocalState, per theme, and are re-applied at launch (Debug only).
	// "Copy changes" puts the edits on the clipboard as XAML; the tuner never writes source files.
	//
	// SHADOWS: the temporal panes' activity shadow (strength, depth, falloff) has its own section, in
	// ThemeTuner.Shadows.cs.
	public sealed partial class ThemeTuner : ObservableObject
	{
		private const string AppSource = "App";
		private const string WinUiSource = "WinUI";
		private const string UnnamedSource = "Unnamed";
		private const string PickedGroupTitle = "Picked";

		private readonly Func<FrameworkElement?> _mainRoot;
		private readonly Func<IEnumerable<FrameworkElement>> _panelRoots;
		private readonly Func<string> _themeName;
		private readonly ILogger _logger;
		private readonly DispatcherQueueTimer _saveTimer;
		private readonly DispatcherQueueTimer _flashTimer;
		private readonly string _overridesPath;

		// Rows per theme key ("Dark" / "Light"), by Id. Rows outlive scans so selection and originals survive.
		private readonly Dictionary<string, Dictionary<string, ThemeTunerBrush>> _rowsByTheme = new();
		// Saved edits per theme key: Id -> #AARRGGBB.
		private Dictionary<string, Dictionary<string, string>> _overrides = new();
		// The colour each brush instance had the first time any scan saw it: a row's ORIGINAL. Never pruned (a Debug
		// tool can afford a few dead brushes) so an instance mutated by an earlier scan never reports its edit as XAML.
		private readonly Dictionary<SolidColorBrush, Color> _pristine = new(ReferenceEqualityComparer.Instance);
		// Instance -> every row that hands it out (more than one = an alias).
		private readonly Dictionary<SolidColorBrush, List<ThemeTunerBrush>> _rowsByInstance = new(ReferenceEqualityComparer.Instance);
		// Group open/closed, by mode + title, so a rebuild keeps what the user opened.
		private readonly Dictionary<string, bool> _expanded = new();

		private List<ThemeTunerBrush> _picked = new();
		private string _pickedTitle = PickedGroupTitle;
		private string _pickedNote = "";
		private readonly List<FrameworkElement> _pickRoots = new();
		private readonly PointerEventHandler _pickHandler;

		private ThemeTunerBrush? _flashRow;
		private int _flashTicks;

		public ThemeTuner(Func<FrameworkElement?> mainRoot, Func<IEnumerable<FrameworkElement>> panelRoots,
			Func<string> themeName, DispatcherQueue dispatcher, ILogger logger)
		{
			_mainRoot = mainRoot;
			_panelRoots = panelRoots;
			_themeName = themeName;
			_logger = logger;
			_overridesPath = System.IO.Path.Combine(Windows.Storage.ApplicationData.Current.LocalFolder.Path, "ThemeTunerOverrides.json");

			_saveTimer = dispatcher.CreateTimer();
			_saveTimer.Interval = TimeSpan.FromMilliseconds(400); // dragging the colour field writes once it settles
			_saveTimer.IsRepeating = false;
			_saveTimer.Tick += (_, _) => { SaveOverrides(); SaveShadows(); };

			_flashTimer = dispatcher.CreateTimer();
			_flashTimer.Interval = TimeSpan.FromMilliseconds(160);
			_flashTimer.IsRepeating = true;
			_flashTimer.Tick += (_, _) => OnFlashTick();

			_pickHandler = OnPickPressed;
			LoadOverrides();
			LoadShadows();
		}

		// ===== What the window binds to =================================================================

		/// <summary>The list as shown: groups for the current mode, filter and Edited-only toggle.</summary>
		public ObservableCollection<ThemeTunerGroup> Groups { get; } = new();

		/// <summary>The segment labels for the mode switch; index 0 = Used by Anvil, 1 = Everything.</summary>
		public IReadOnlyList<string> ModeLabels { get; } = new[] { "Used by Anvil", "Everything" };

		private int _modeIndex;

		public int ModeIndex
		{
			get => _modeIndex;
			set { if (SetProperty(ref _modeIndex, value)) Rebuild(); }
		}

		private bool IsEverything => ModeIndex == 1;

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

		/// <summary>"Editing: Anvil Dark, dark brushes".</summary>
		public string EditingText
		{
			get => _editingText;
			private set => SetProperty(ref _editingText, value);
		}

		private string _scanText = "Not scanned yet";

		public string ScanText
		{
			get => _scanText;
			private set => SetProperty(ref _scanText, value);
		}

		private string _footerText = "";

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

		/// <summary>Pick is on: every click in Anvil selects the brush under it, until Pick is pressed again.</summary>
		public bool IsPicking
		{
			get => _isPicking;
			private set => SetProperty(ref _isPicking, value);
		}

		private ThemeTunerBrush? _selected;

		/// <summary>The row the editor works on.</summary>
		public ThemeTunerBrush? Selected
		{
			get => _selected;
			set
			{
				var old = _selected;
				if (!SetProperty(ref _selected, value)) return;
				if (old is not null) old.IsSelected = false;
				if (value is not null) value.IsSelected = true;
				OnPropertyChanged(nameof(HasSelection));
				OnPropertyChanged(nameof(SelectedIsTunable));
			}
		}

		public bool HasSelection => Selected is not null;

		public bool SelectedIsTunable => Selected?.IsTunable == true;

		/// <summary>Raised when a pick lands, so the window can come back to the front.</summary>
		public event EventHandler? Picked;

		// ===== Scan ======================================================================================

		private string ThemeKey => (_mainRoot()?.ActualTheme ?? ElementTheme.Dark) == ElementTheme.Light ? "Light" : "Dark";

		private Dictionary<string, ThemeTunerBrush> Rows
		{
			get
			{
				if (!_rowsByTheme.TryGetValue(ThemeKey, out var rows)) _rowsByTheme[ThemeKey] = rows = new();
				return rows;
			}
		}

		private Dictionary<string, string> Overrides
		{
			get
			{
				if (!_overrides.TryGetValue(ThemeKey, out var map)) _overrides[ThemeKey] = map = new();
				return map;
			}
		}

		/// <summary>True when the drawn theme has saved edits (MainWindow scans at launch only then).</summary>
		public bool HasSavedEdits => Overrides.Count > 0 || HasShadowEdits;

		/// <summary>
		/// Finds every theme brush, re-applies saved edits to every copy, and counts what is on screen. Called by the
		/// Rescan key, when the tuner or any panel window opens, on a theme change, and at launch when edits exist.
		/// </summary>
		public void Rescan()
		{
			var clock = System.Diagnostics.Stopwatch.StartNew();
			var rows = Rows;
			foreach (var row in rows.Values)
			{
				row.Instances.Clear();
				row.UsedBySamples.Clear();
				row.OnScreen = 0;
			}
			_rowsByInstance.Clear();

			// 1. The app's dictionaries: XamlControlsResources = WinUI, everything else = App.
			foreach (var merged in Application.Current.Resources.MergedDictionaries)
			{
				WalkDictionary(merged, merged is XamlControlsResources ? WinUiSource : AppSource, 0);
			}
			WalkDictionary(Application.Current.Resources, AppSource, 0, includeMerged: false);

			// 2. Every open window's tree: control-own dictionaries, and what each element draws with.
			var usage = new Dictionary<SolidColorBrush, (int Count, List<string> Samples)>(ReferenceEqualityComparer.Instance);
			foreach (var root in Roots())
			{
				WalkTree(root, "", usage, countUsage: root is not Controls.Windows.ThemeTunerWindow);
			}

			// 3. Saved edits onto every copy found (after discovery, so no row reads an edit as its original).
			foreach (var row in rows.Values)
			{
				if (Overrides.TryGetValue(row.Id, out var hex) && TryParseHex(hex, out var color))
				{
					foreach (var brush in row.Instances) brush.Color = color;
				}
			}

			// 4. Usage onto rows; brushes no dictionary owns become Unnamed rows.
			foreach (var (brush, use) in usage)
			{
				if (!_rowsByInstance.TryGetValue(brush, out var owners))
				{
					owners = new List<ThemeTunerBrush> { Register(UnnamedSource, ThemeTunerBrush.ToHex(brush.Color), brush, false) };
				}
				foreach (var row in owners)
				{
					row.OnScreen += use.Count;
					foreach (var sample in use.Samples)
					{
						if (row.UsedBySamples.Count < 3 && !row.UsedBySamples.Contains(sample)) row.UsedBySamples.Add(sample);
					}
				}
			}

			foreach (var row in rows.Values)
			{
				RefreshRow(row);
				row.UsedByText = row.UsedBySamples.Count == 0 ? "Nothing on screen draws with it right now"
					: string.Join(", ", row.UsedBySamples) + (row.OnScreen > row.UsedBySamples.Count ? ", ..." : "");
				var sharers = row.Instances.Count > 0 && _rowsByInstance.TryGetValue(row.Instances[0], out var list)
					? list.Where(r => r != row).Select(r => r.Source == AppSource || r.Source == WinUiSource ? r.Key : $"{r.Source} {r.Key}").ToList()
					: new List<string>();
				row.AliasOf = sharers.Count > 0 ? "Same brush as " + string.Join(", ", sharers) : "";
			}

			EditingText = $"Editing: {_themeName()}, {ThemeKey.ToLowerInvariant()} brushes";
			int onScreen = rows.Values.Count(r => r.IsTunable && r.IsOnScreen);
			ScanText = $"{onScreen} on screen, scanned {DateTime.Now:h:mm:ss}";
			_logger.LogInformation("ThemeTuner: scanned {Rows} brushes ({OnScreen} on screen) for {Theme} in {Ms} ms",
				rows.Count, onScreen, ThemeKey, clock.ElapsedMilliseconds);

			if (Selected is not null && !rows.ContainsValue(Selected)) Selected = null;
			Rebuild();
			ScanShadows(); // the Shadows section (ThemeTuner.Shadows.cs)
			UpdateFooter();
		}

		private IEnumerable<FrameworkElement> Roots()
		{
			if (_mainRoot() is { } main) yield return main;
			foreach (var root in _panelRoots()) yield return root;
		}

		private void WalkDictionary(ResourceDictionary dict, string source, int depth, bool includeMerged = true)
		{
			if (depth > 6) return;
			try
			{
				foreach (var themeKey in DictionaryKeysFor(ThemeKey))
				{
					if (dict.ThemeDictionaries.TryGetValue(themeKey, out var value) && value is ResourceDictionary theme)
					{
						RegisterAll(theme, source);
						foreach (var merged in theme.MergedDictionaries) RegisterAll(merged, source);
						break;
					}
				}
				if (includeMerged)
				{
					foreach (var merged in dict.MergedDictionaries) WalkDictionary(merged, source, depth + 1);
				}
			}
			catch (Exception ex)
			{
				// A dictionary that throws while enumerated (a lazy entry that fails) just isn't listed.
				_logger.LogWarning(ex, "ThemeTuner: could not read a {Source} dictionary", source);
			}
		}

		// "Default" is the dark dictionary in Styles.xaml and in WinUI's; "Dark" is accepted too.
		private static string[] DictionaryKeysFor(string themeKey) =>
			themeKey == "Light" ? new[] { "Light" } : new[] { "Default", "Dark" };

		private void RegisterAll(ResourceDictionary theme, string source)
		{
			foreach (var entry in theme)
			{
				if (entry.Key is string key && entry.Value is SolidColorBrush brush)
				{
					Register(source, key, brush, true);
				}
			}
		}

		private ThemeTunerBrush Register(string source, string key, SolidColorBrush brush, bool tunable)
		{
			_pristine.TryAdd(brush, brush.Color);
			var id = source + "|" + key;
			if (!Rows.TryGetValue(id, out var row))
			{
				row = new ThemeTunerBrush(source, key, source == WinUiSource, tunable, _pristine[brush]);
				row.Group = GroupFor(row);
				Rows[id] = row;
			}
			if (!row.Instances.Contains(brush)) row.Instances.Add(brush);
			if (!_rowsByInstance.TryGetValue(brush, out var owners)) _rowsByInstance[brush] = owners = new();
			if (!owners.Contains(row)) owners.Add(row);
			return row;
		}

		private void WalkTree(DependencyObject node, string owner, Dictionary<SolidColorBrush, (int, List<string>)> usage, bool countUsage)
		{
			if (PickLayer is not null && ReferenceEquals(node, PickLayer)) return; // the pick layer is the tuner's, not Anvil's

			if (node is UserControl control)
			{
				owner = control.GetType().Name;
				WalkElementDictionary(control, owner);
			}
			else if (node is FrameworkElement { Name.Length: > 0 } named && named.Resources.ThemeDictionaries.Count > 0)
			{
				WalkElementDictionary(named, named.Name);
			}

			if (countUsage)
			{
				foreach (var brush in BrushesOf(node))
				{
					var sample = owner.Length > 0 ? $"{owner} {node.GetType().Name}" : node.GetType().Name;
					usage.TryGetValue(brush, out var use);
					use.Item1++;
					use.Item2 ??= new List<string>();
					if (use.Item2.Count < 3 && !use.Item2.Contains(sample)) use.Item2.Add(sample);
					usage[brush] = use;
				}
			}

			int count = VisualTreeHelper.GetChildrenCount(node);
			for (int i = 0; i < count; i++)
			{
				WalkTree(VisualTreeHelper.GetChild(node, i), owner, usage, countUsage);
			}
		}

		private void WalkElementDictionary(FrameworkElement element, string source)
		{
			var dict = element.Resources;
			if (dict.ThemeDictionaries.Count == 0 && dict.MergedDictionaries.Count == 0) return;
			WalkDictionary(dict, source, 0);
		}

		/// <summary>The brushes an element paints with. Control.Foreground is left out on purpose: a control only
		/// passes it down, and the TextBlock / ContentPresenter / icon that really draws the text is counted instead.</summary>
		private static IEnumerable<SolidColorBrush> BrushesOf(DependencyObject node)
		{
			Brush? a = null, b = null, c = null;
			switch (node)
			{
				case Control control: a = control.Background; b = control.BorderBrush; break;
				case Border border: a = border.Background; b = border.BorderBrush; break;
				case Grid grid: a = grid.Background; b = grid.BorderBrush; break;
				case StackPanel stack: a = stack.Background; b = stack.BorderBrush; break;
				case RelativePanel relative: a = relative.Background; b = relative.BorderBrush; break;
				case Panel panel: a = panel.Background; break;
				case Shape shape: a = shape.Fill; b = shape.Stroke; break;
				case TextBlock text: a = text.Foreground; break;
				case RichTextBlock rich: a = rich.Foreground; break;
				case ContentPresenter presenter: a = presenter.Background; b = presenter.BorderBrush; c = presenter.Foreground; break;
				case IconElement icon: a = icon.Foreground; break;
			}
			if (a is SolidColorBrush sa) yield return sa;
			if (b is SolidColorBrush sb) yield return sb;
			if (c is SolidColorBrush sc) yield return sc;
		}

		// ===== Groups ====================================================================================

		private static readonly string[] ControlFamilies = new[]
		{
			"AppBarButton", "AppBarToggleButton", "AppBarSeparator", "AppBar", "AutoSuggestBox", "Breadcrumb", "Button",
			"CalendarDatePicker", "CalendarView", "CheckBox", "ColorPicker", "ComboBox", "CommandBarFlyout", "CommandBar",
			"ContentDialog", "DatePicker", "DropDownButton", "Expander", "FlipView", "Flyout", "GridViewItem", "GridView",
			"HyperlinkButton", "Hyperlink", "InfoBadge", "InfoBar", "ListBox", "ListViewItem", "ListView", "MenuBarItem",
			"MenuBar", "MenuFlyoutItem", "MenuFlyoutSubItem", "MenuFlyout", "NavigationView", "NumberBox", "PersonPicture",
			"PipsPager", "Pivot", "ProgressBar", "ProgressRing", "RadioButtons", "RadioButton", "RatingControl", "RepeatButton",
			"RichEditBox", "ScrollBar", "ScrollViewer", "Slider", "SplitButton", "SplitView", "SwipeItem", "TabView",
			"TeachingTip", "TextBox", "TextControl", "TimePicker", "ToggleButton", "ToggleSplitButton", "ToggleSwitch",
			"ToolTip", "TreeViewItem", "TreeView",
		};

		private static readonly string[] ControlFamiliesLongestFirst = ControlFamilies.OrderByDescending(f => f.Length).ToArray();

		/// <summary>The row's group: a control family or design-token group for WinUI, a feature for Anvil's own.</summary>
		private static string GroupFor(ThemeTunerBrush row)
		{
			var key = row.Key;
			if (row.Source == UnnamedSource) return "Unnamed colours";
			if (row.Source == AppSource)
			{
				if (key.StartsWith("OverlayBar", StringComparison.Ordinal)) return "Overlay bar";
				if (key.StartsWith("Section", StringComparison.Ordinal) || key.StartsWith("FloatingHairline", StringComparison.Ordinal)) return "Sections";
				if (key.StartsWith("Settings", StringComparison.Ordinal) || key.StartsWith("SegmentLocked", StringComparison.Ordinal)) return "Settings";
				if (key.StartsWith("TemporalPane", StringComparison.Ordinal)) return "Temporal panes";
				return "Anvil, other";
			}
			if (row.Source != WinUiSource) return row.Source + " (its own brushes)";

			foreach (var family in ControlFamiliesLongestFirst)
			{
				if (key.StartsWith(family, StringComparison.Ordinal)) return family;
			}
			if (key.StartsWith("TextFillColor", StringComparison.Ordinal) || key.StartsWith("TextOnAccent", StringComparison.Ordinal)) return "Text";
			if (key.StartsWith("Accent", StringComparison.Ordinal)) return "Accent";
			if (key.StartsWith("SystemFillColor", StringComparison.Ordinal)) return "Status";
			if (key.Contains("Stroke", StringComparison.Ordinal)) return "Strokes";
			if (key.Contains("Fill", StringComparison.Ordinal)) return "Fills";
			if (key.StartsWith("System", StringComparison.Ordinal)) return "System";
			return "Common";
		}

		private static bool IsTokenGroup(string group) =>
			group is "Text" or "Accent" or "Status" or "Strokes" or "Fills" or "System" or "Common";

		// The title a row is listed under in the current mode. Used mode folds every WinUI control family into one
		// "inside controls" group; Everything lists each family on its own.
		private string TitleFor(ThemeTunerBrush row)
		{
			if (row.Source == AppSource || row.Source == UnnamedSource || !row.IsWinUi) return row.Group;
			if (IsTokenGroup(row.Group)) return "WinUI " + row.Group.ToLowerInvariant();
			return IsEverything ? row.Group : "WinUI, inside controls";
		}

		private string NoteFor(string title, ThemeTunerBrush first)
		{
			if (first.Source == UnnamedSource) return "Hard-coded colours on screen. Not tunable here: change them in the XAML.";
			if (!first.IsWinUi && first.Source != AppSource) return $"One copy per {first.Source}: an edit goes to every copy loaded.";
			if (first.IsWinUi && IsTokenGroup(first.Group)) return "WinUI's own: shared by every control that uses it.";
			if (first.IsWinUi) return IsEverything ? $"WinUI's own: shared by every {first.Group}." : "WinUI's own: shared by every control of that kind.";
			return "";
		}

		// Anvil's own groups first (in this order), then WinUI's, then the unnamed colours.
		private static int GroupRank(ThemeTunerBrush row) => row.Source switch
		{
			AppSource => 0,
			UnnamedSource => 3,
			WinUiSource => 2,
			_ => 1,
		};

		/// <summary>Re-lists <see cref="Groups"/> from the rows (mode, filter, Edited only). Keeps open/closed state.</summary>
		private void Rebuild()
		{
			foreach (var group in Groups) group.PropertyChanged -= OnGroupChanged;
			Groups.Clear();

			bool filtering = Filter.Length > 0;
			bool Keep(ThemeTunerBrush r) =>
				(!filtering || r.Key.Contains(Filter, StringComparison.OrdinalIgnoreCase) || r.Source.Contains(Filter, StringComparison.OrdinalIgnoreCase))
				&& (!EditedOnly || r.IsEdited);

			if (_picked.Count > 0)
			{
				AddGroup(_pickedTitle, _pickedNote, _picked.Where(Keep).ToList(), forceOpen: true);
			}

			// Used by Anvil: Anvil's own always; WinUI's only when on screen. Everything: all of both.
			var rows = Rows.Values.Where(r => r.Source switch
			{
				UnnamedSource => r.IsOnScreen,
				WinUiSource => IsEverything || r.IsOnScreen,
				_ => true,
			}).Where(Keep);

			var groups = rows
				.GroupBy(TitleFor)
				.OrderBy(g => GroupRank(g.First()))
				.ThenBy(g => g.Key == "Anvil, other" ? 1 : 0)
				.ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase);

			foreach (var g in groups)
			{
				var list = g.OrderByDescending(r => r.IsOnScreen).ThenBy(r => r.Key, StringComparer.OrdinalIgnoreCase).ToList();
				AddGroup(g.Key, NoteFor(g.Key, list[0]), list, forceOpen: filtering || EditedOnly);
			}
			UpdateFooter();
		}

		private void AddGroup(string title, string note, List<ThemeTunerBrush> rows, bool forceOpen)
		{
			if (rows.Count == 0) return;
			var stateKey = ModeIndex + "|" + title;
			if (!_expanded.TryGetValue(stateKey, out var open))
			{
				// Used mode opens everything but the unnamed colours; Everything opens only Anvil's own groups.
				open = title != "Unnamed colours" && (!IsEverything || !rows[0].IsWinUi);
			}
			var group = new ThemeTunerGroup(title, note, rows, forceOpen || open);
			group.PropertyChanged += OnGroupChanged;
			Groups.Add(group);
		}

		private void OnGroupChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
		{
			if (sender is ThemeTunerGroup group && e.PropertyName == nameof(ThemeTunerGroup.IsExpanded))
			{
				_expanded[ModeIndex + "|" + group.Title] = group.IsExpanded;
			}
		}

		// ===== Editing ===================================================================================

		/// <summary>Sets the selected brush's colour live and saves it (the colour field, Hex box, steps).</summary>
		public void SetSelectedColor(Color color)
		{
			if (Selected is not { IsTunable: true } row || row.NowColor == color) return;
			SetColor(row, color);
		}

		/// <summary>Lightens (amount &gt; 0) or darkens the selected brush by a step, alpha kept.</summary>
		public void StepSelected(double amount)
		{
			if (Selected is not { IsTunable: true } row) return;
			var c = row.NowColor;
			byte Step(byte v) => (byte)Math.Clamp(Math.Round(v + 255 * amount), 0, 255);
			SetColor(row, Color.FromArgb(c.A, Step(c.R), Step(c.G), Step(c.B)));
		}

		public void ResetSelected()
		{
			if (Selected is { IsTunable: true } row) SetColor(row, row.OriginalColor);
		}

		public void ResetAll()
		{
			foreach (var row in Rows.Values.Where(r => r.IsTunable && (r.IsEdited || Overrides.ContainsKey(r.Id))).ToList())
			{
				foreach (var brush in row.Instances) brush.Color = row.OriginalColor;
			}
			Overrides.Clear();
			AfterEdit();
			ResetShadows();
		}

		private void SetColor(ThemeTunerBrush row, Color color)
		{
			foreach (var brush in row.Instances) brush.Color = color;

			// Only the edited row is saved; a row sharing its brush (an alias) drops its own saved edit so the two
			// never fight at the next launch.
			foreach (var brush in row.Instances)
			{
				if (!_rowsByInstance.TryGetValue(brush, out var owners)) continue;
				foreach (var other in owners) if (other != row) Overrides.Remove(other.Id);
			}
			if (color == row.OriginalColor) Overrides.Remove(row.Id);
			else Overrides[row.Id] = ThemeTunerBrush.ToHex(color);

			if (row.Instances.Count == 0) row.NowColor = color; // not loaded right now: show the edit anyway
			AfterEdit();
		}

		private void AfterEdit()
		{
			foreach (var row in Rows.Values) RefreshRow(row);
			foreach (var group in Groups) group.RefreshSummary();
			UpdateFooter();
			_saveTimer.Stop();
			_saveTimer.Start();
		}

		private void RefreshRow(ThemeTunerBrush row)
		{
			if (row.Instances.Count > 0) row.NowColor = row.Instances[0].Color;
			else row.NowColor = Overrides.TryGetValue(row.Id, out var hex) && TryParseHex(hex, out var c) ? c : row.OriginalColor;
		}

		private void UpdateFooter()
		{
			int edited = Overrides.Count + ShadowEditCount;
			HasEdits = edited > 0;
			FooterText = edited == 0 ? "No edits" : $"{edited} edited, saved to the overrides files";
		}

		/// <summary>Flashes a brush magenta a few times so you can see where it is drawn.</summary>
		public void ShowMe(ThemeTunerBrush row)
		{
			StopFlash();
			if (row.Instances.Count == 0) return;
			_flashRow = row;
			_flashTicks = 0;
			_flashTimer.Start();
		}

		private void OnFlashTick()
		{
			if (_flashRow is not { } row) { _flashTimer.Stop(); return; }
			_flashTicks++;
			var color = _flashTicks % 2 == 1 ? Color.FromArgb(255, 255, 0, 255) : row.NowColor;
			foreach (var brush in row.Instances) brush.Color = color;
			if (_flashTicks >= 6) StopFlash();
		}

		private void StopFlash()
		{
			_flashTimer.Stop();
			if (_flashRow is { } row)
			{
				foreach (var brush in row.Instances) brush.Color = row.NowColor;
			}
			_flashRow = null;
		}

		// ===== Pick ======================================================================================

		// PICK (exact, sticky; 2026-12-11). While on, every click in Anvil selects THE brush painting the pixel under it
		// (see Probe for the rule) and lists everything else under the click below it. It stays on until Pick is pressed
		// again or the tuner closes.
		// - Main window: MainWindow shows a click-catching layer (PickLayer) that hands clicks and moves to PickAt and
		//   HoverBounds, so the click never reaches Anvil (no menu opens) and an outline follows the pointer. While it is
		//   up, MainWindow also drops the caption band, so the empty menu bar picks instead of dragging the window.
		// - Panel windows: a handler on each root (handledEventsToo). The click still goes through there, and no outline.

		/// <summary>The main window's click-catching layer while picking (set by MainWindow). Left out of scans and hit
		/// tests, so it never shows up as what was clicked.</summary>
		public UIElement? PickLayer { get; set; }

		/// <summary>Turns Pick on: it stays on until <see cref="StopPick"/>.</summary>
		public void StartPick()
		{
			StopPick();
			var main = _mainRoot();
			foreach (var root in Roots())
			{
				// The tuner's own window is never picked from; the main window picks through PickLayer instead.
				if (root is Controls.Windows.ThemeTunerWindow || (PickLayer is not null && ReferenceEquals(root, main))) continue;
				root.AddHandler(UIElement.PointerPressedEvent, _pickHandler, handledEventsToo: true);
				_pickRoots.Add(root);
			}
			IsPicking = true;
		}

		public void StopPick()
		{
			foreach (var root in _pickRoots) root.RemoveHandler(UIElement.PointerPressedEvent, _pickHandler);
			_pickRoots.Clear();
			IsPicking = false;
		}

		public void ClearPick()
		{
			_picked = new();
			Rebuild();
		}

		private void OnPickPressed(object sender, PointerRoutedEventArgs e)
		{
			if (sender is UIElement root) PickAt(e.GetCurrentPoint(root).Position, root);
		}

		/// <summary>Picks at a point in <paramref name="root"/>'s coordinates (a window's content): selects the brush
		/// painting there, and lists it first, then every other brush under the point, top-most first.</summary>
		public void PickAt(Windows.Foundation.Point point, UIElement root)
		{
			if (!IsPicking) return;
			Rescan(); // fresh instances and counts first, so the picked rows are current

			var probe = Probe(point, root);
			var picked = new List<ThemeTunerBrush>();
			void Add(SolidColorBrush brush)
			{
				foreach (var row in OwnersOf(brush)) if (!picked.Contains(row)) picked.Add(row);
			}

			if (probe.Brush is not null) Add(probe.Brush);
			int winners = picked.Count;
			foreach (var element in probe.Hits)
			{
				foreach (var brush in BrushesOf(element)) Add(brush);
			}

			var at = probe.Element ?? probe.Hits.FirstOrDefault();
			_picked = picked;
			_pickedTitle = at is null ? PickedGroupTitle : $"{PickedGroupTitle}: {Describe(at)}";
			_pickedNote = probe.Brush is not null
				? $"First: the colour under the click ({probe.Part} of {Describe(probe.Element!)}). Then everything else under it, top-most first."
				: "Nothing under the click paints with a plain colour brush (an image, the map, a gradient or acrylic). Everything under it, top-most first.";

			// The most specific owner of the winning instance: the control's own copy, then App, then WinUI. (An alias
			// edits the same instance whichever row is picked; this only chooses which key the edit is saved under.)
			Selected = picked.Take(winners).OrderBy(r => r.IsWinUi ? 2 : r.Source == AppSource ? 1 : 0).FirstOrDefault();
			Rebuild();
			Picked?.Invoke(this, EventArgs.Empty);
		}

		/// <summary>The bounds, in <paramref name="root"/>'s coordinates, of the element a click at this point would pick
		/// (for the hover outline), or null over nothing.</summary>
		public Windows.Foundation.Rect? HoverBounds(Windows.Foundation.Point point, UIElement root)
		{
			var probe = Probe(point, root);
			if ((probe.Element ?? probe.Hits.FirstOrDefault()) is not FrameworkElement fe || fe.ActualWidth <= 0) return null;
			return fe.TransformToVisual(root).TransformBounds(new Windows.Foundation.Rect(0, 0, fe.ActualWidth, fe.ActualHeight));
		}

		private List<ThemeTunerBrush> OwnersOf(SolidColorBrush brush) =>
			_rowsByInstance.TryGetValue(brush, out var list) ? list
				: new List<ThemeTunerBrush> { Register(UnnamedSource, ThemeTunerBrush.ToHex(brush.Color), brush, false) };

		private static string Describe(UIElement element) =>
			element is FrameworkElement { Name.Length: > 0 } fe ? $"{element.GetType().Name} {fe.Name}" : element.GetType().Name;

		/// <summary>
		/// THE RULE: what paints the pixel under a point. Walks the elements under it top-most first (at most 12) and
		/// stops at the first one VISIBLY painting there:
		/// - its text or icon colour, only when it is the very top element and draws text or an icon;
		/// - its border, only when the point is inside the border's band;
		/// - its background or fill, when not fully transparent;
		/// - a shape's stroke, when its fill is empty.
		/// A visible paint that is not a plain colour (an image, a gradient, acrylic) also stops the walk, with no brush:
		/// whatever lies under it is not what the eye sees there.
		/// Limits: an element's opacity is checked, its ancestors' are not; a part drawn half-transparent over another
		/// counts as the top one.
		/// </summary>
		private (UIElement? Element, SolidColorBrush? Brush, string Part, List<UIElement> Hits) Probe(Windows.Foundation.Point point, UIElement root)
		{
			var hits = VisualTreeHelper.FindElementsInHostCoordinates(point, root)
				.Where(e => PickLayer is null || !ReferenceEquals(e, PickLayer))
				.Take(12).ToList();

			for (int i = 0; i < hits.Count; i++)
			{
				var element = hits[i];
				if (element.Visibility != Visibility.Visible || element.Opacity <= 0) continue;
				var (fill, edge, edgeWidth, text) = PaintsOf(element);

				if (i == 0 && text is not null && Shows(text)) return Found(element, text, "text colour");
				if (edge is not null && Shows(edge) && InBand(element, edgeWidth, point, root)) return Found(element, edge, "border");
				if (fill is not null && Shows(fill)) return Found(element, fill, element is Shape ? "fill" : "background");
				if (element is Shape { Stroke: { } stroke } && Shows(stroke)) return Found(element, stroke, "stroke");
			}
			return (null, null, "", hits);

			(UIElement?, SolidColorBrush?, string, List<UIElement>) Found(UIElement element, Brush brush, string part) =>
				(element, brush as SolidColorBrush, part, hits);
		}

		private static bool Shows(Brush brush) => brush.Opacity > 0 && (brush is not SolidColorBrush solid || solid.Color.A > 0);

		private static bool InBand(UIElement element, Thickness width, Windows.Foundation.Point point, UIElement root)
		{
			if (element is not FrameworkElement fe || width.Left + width.Top + width.Right + width.Bottom <= 0) return false;
			var local = root.TransformToVisual(element).TransformPoint(point);
			return local.X < width.Left || local.Y < width.Top
				|| local.X > fe.ActualWidth - width.Right || local.Y > fe.ActualHeight - width.Bottom;
		}

		// What an element paints with, for Probe. Unlike BrushesOf, a Control's Background is left out: its template's
		// parts draw it, and they come first in the hit list.
		private static (Brush? Fill, Brush? Edge, Thickness EdgeWidth, Brush? Text) PaintsOf(UIElement element) => element switch
		{
			Border b => (b.Background, b.BorderBrush, b.BorderThickness, null),
			Grid g => (g.Background, g.BorderBrush, g.BorderThickness, null),
			StackPanel s => (s.Background, s.BorderBrush, s.BorderThickness, null),
			RelativePanel r => (r.Background, r.BorderBrush, r.BorderThickness, null),
			Panel p => (p.Background, null, default, null),
			ContentPresenter c => (c.Background, c.BorderBrush, c.BorderThickness, null),
			Shape sh => (sh.Fill, null, default, null),
			TextBlock t => (null, null, default, t.Foreground),
			RichTextBlock rt => (null, null, default, rt.Foreground),
			IconElement ic => (null, null, default, ic.Foreground),
			_ => (null, null, default, null),
		};

		// ===== Saving and copying ========================================================================

		private void LoadOverrides()
		{
			try
			{
				if (File.Exists(_overridesPath))
				{
					_overrides = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(File.ReadAllText(_overridesPath)) ?? new();
				}
			}
			catch (Exception ex)
			{
				_logger.LogWarning(ex, "ThemeTuner: could not read {Path}; starting with no edits", _overridesPath);
				_overrides = new();
			}
		}

		private void SaveOverrides()
		{
			try
			{
				File.WriteAllText(_overridesPath, JsonSerializer.Serialize(_overrides, new JsonSerializerOptions { WriteIndented = true }));
			}
			catch (Exception ex)
			{
				_logger.LogWarning(ex, "ThemeTuner: could not save {Path}", _overridesPath);
			}
		}

		/// <summary>Puts every saved edit on the clipboard, per theme and per source, as XAML to paste over the old
		/// values. A WinUI key comes out as a NEW entry for Styles.xaml's ThemeDictionaries (an override of WinUI's).</summary>
		public void CopyChanges()
		{
			var text = new StringBuilder();
			foreach (var (theme, map) in _overrides.OrderBy(t => t.Key))
			{
				if (map.Count == 0) continue;
				var dictKey = theme == "Light" ? "Light" : "Default";
				text.AppendLine($"<!-- Theme Tuner edits, {theme} (ThemeDictionaries x:Key=\"{dictKey}\") -->");
				foreach (var bySource in map.GroupBy(kv => kv.Key.Split('|')[0]).OrderBy(g => g.Key))
				{
					var where = bySource.Key switch
					{
						AppSource => "Controls/Styles.xaml",
						WinUiSource => "Controls/Styles.xaml, as NEW entries overriding WinUI",
						_ => bySource.Key + ".xaml, its own ThemeDictionaries",
					};
					text.AppendLine($"<!-- {where} -->");
					foreach (var (id, hex) in bySource.OrderBy(kv => kv.Key))
					{
						var key = id[(id.IndexOf('|') + 1)..];
						var was = _rowsByTheme.TryGetValue(theme, out var rows) && rows.TryGetValue(id, out var row) ? $" <!-- was {row.OriginalHex} -->" : "";
						text.AppendLine($"<SolidColorBrush x:Key=\"{key}\" Color=\"{hex}\"/>{was}");
					}
				}
				text.AppendLine();
			}
			AppendShadowChanges(text);
			var package = new DataPackage();
			package.SetText(text.Length > 0 ? text.ToString() : "<!-- Theme Tuner: no edits -->");
			Clipboard.SetContent(package);
		}

		private static bool TryParseHex(string hex, out Color color)
		{
			color = default;
			var s = hex.TrimStart('#');
			if (s.Length == 6) s = "FF" + s;
			if (s.Length != 8 || !uint.TryParse(s, System.Globalization.NumberStyles.HexNumber, null, out var v)) return false;
			color = Color.FromArgb((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v);
			return true;
		}

		/// <summary>Parses a typed hex (#RRGGBB or #AARRGGBB) and applies it to the selected brush.</summary>
		public bool TrySetSelectedHex(string hex)
		{
			if (!TryParseHex(hex, out var color)) return false;
			SetSelectedColor(color);
			return true;
		}
	}
}
