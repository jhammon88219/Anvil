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
	// ANVIL'S NAMES ONLY (the user's call, 2026-12-19): the list is ThemeTunerCatalogue - places (Settings window, Map)
	// and their parts (Page, Frame) - never WinUI's keys. Each part has its own brush, so changing one moves nothing else.
	// The list itself: ThemeTuner.Places.cs.
	//
	// WHERE BRUSHES LIVE (each a "source"):
	// - App: Controls/Styles.xaml (merged into App.Resources): its ThemeDictionaries, and the theme-less storage colours.
	// - WinUI: XamlControlsResources. Scanned so a pick can say what it hit; only the few shared ones the catalogue
	//   names (text, thin lines, status) are listed.
	// - A control type: its own UserControl.Resources. One COPY PER INSTANCE, so an edit is written to every copy the
	//   last scan found. A control loaded after the scan keeps the XAML value until the next scan (Rescan, a panel window
	//   opening, or a theme change all scan and re-apply).
	// - Unnamed: a brush on screen that no dictionary owns (a colour fixed in the XAML). Never tuned.
	// Important: THEME-LESS brushes are one instance for every theme, so each scan writes their edit OR their original;
	// otherwise the dark theme's edit would stay on after switching to light.
	//
	// Important: ALIASES. A key declared as {StaticResource OtherKey} IS the other key's instance: editing either edits
	// both. Saving keeps only the row that was edited, so the two never fight. No catalogued part may be an alias.
	// Important: a Color resource (not a brush) cannot be changed live; the tuner lists brushes only.
	//
	// THE SCAN walks the visual tree of the main window and every open panel window (template parts included) and
	// counts which brush instances elements draw with (Background, BorderBrush, Fill, Stroke, and the Foreground of
	// whatever draws text or icons). It sees only what is loaded and in its current visual state: a hover brush counts
	// only while hovered.
	//
	// SAVING: edits go to ThemeTunerOverrides.json in LocalState, per theme, and are re-applied at launch (Debug only).
	// "Copy changes" puts the edits on the clipboard as XAML; the tuner never writes source files. A file saved before the
	// parts had their own brushes is brought up to date once (ThemeTunerCatalogue.Migrate).
	//
	// SHADOWS: the temporal panes' activity shadow (strength, depth, falloff) is its own place, in
	// ThemeTuner.Shadows.cs.
	public sealed partial class ThemeTuner : ObservableObject
	{
		private const string AppSource = ThemeTunerCatalogue.App;
		private const string WinUiSource = ThemeTunerCatalogue.WinUi;
		private const string UnnamedSource = "Unnamed";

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

		private string _editingText = "";

		/// <summary>"Editing: Anvil Dark, dark colours".</summary>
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
			}
		}

		public bool HasSelection => Selected is not null;

		private ThemeTunerUnnamedPick? _unnamedPick;

		/// <summary>The last pick, when it landed on a colour Anvil has no name for; else null.</summary>
		public ThemeTunerUnnamedPick? UnnamedPick
		{
			get => _unnamedPick;
			private set { if (SetProperty(ref _unnamedPick, value)) OnPropertyChanged(nameof(HasUnnamedPick)); }
		}

		public bool HasUnnamedPick => UnnamedPick is not null;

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
			var usage = new Dictionary<SolidColorBrush, int>(ReferenceEqualityComparer.Instance);
			foreach (var root in Roots())
			{
				WalkTree(root, usage, countUsage: root is not Controls.Windows.ThemeTunerWindow);
			}

			// 3. Saved edits onto every copy found (after discovery, so no row reads an edit as its original).
			foreach (var row in rows.Values)
			{
				if (Overrides.TryGetValue(row.Id, out var hex) && TryParseHex(hex, out var color))
				{
					foreach (var brush in row.Instances) brush.Color = color;
				}
				else if (row.IsThemeless)
				{
					foreach (var brush in row.Instances) brush.Color = row.OriginalColor;
				}
			}

			// 4. Usage onto rows; brushes no dictionary owns become Unnamed rows.
			foreach (var (brush, count) in usage)
			{
				foreach (var row in OwnersOf(brush)) row.OnScreen += count;
			}
			foreach (var row in rows.Values) RefreshRow(row);

			EditingText = $"Editing: {_themeName()}, {ThemeKey.ToLowerInvariant()} colours";
			int named = rows.Values.Count(r => r.IsNamed);
			ScanText = $"{named} Anvil colours in {Places.Count} places, scanned {DateTime.Now:h:mm:ss}";
			_logger.LogInformation("ThemeTuner: scanned {Rows} brushes ({Named} named) for {Theme} in {Ms} ms",
				rows.Count, named, ThemeKey, clock.ElapsedMilliseconds);

			if (Selected is not null && !rows.ContainsValue(Selected)) Selected = null;
			ScanShadows(); // the Shadows place (ThemeTuner.Shadows.cs)
			Rebuild();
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
				// By key, not by enumerating: the plain entries are mostly styles and templates.
				foreach (var part in ThemeTunerCatalogue.ThemelessOf(source))
				{
					if (dict.TryGetValue(part.Key, out var plain) && plain is SolidColorBrush brush) Register(source, part.Key, brush);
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
					Register(source, key, brush);
				}
			}
		}

		private ThemeTunerBrush Register(string source, string key, SolidColorBrush brush)
		{
			_pristine.TryAdd(brush, brush.Color);
			var id = source + "|" + key;
			if (!Rows.TryGetValue(id, out var row))
			{
				Rows[id] = row = new ThemeTunerBrush(source, key, _pristine[brush]);
			}
			if (!row.Instances.Contains(brush)) row.Instances.Add(brush);
			if (!_rowsByInstance.TryGetValue(brush, out var owners)) _rowsByInstance[brush] = owners = new();
			if (!owners.Contains(row)) owners.Add(row);
			return row;
		}

		private void WalkTree(DependencyObject node, Dictionary<SolidColorBrush, int> usage, bool countUsage)
		{
			if (PickLayer is not null && ReferenceEquals(node, PickLayer)) return; // the pick layer is the tuner's, not Anvil's

			if (node is UserControl control)
			{
				WalkElementDictionary(control, control.GetType().Name);
			}
			else if (node is FrameworkElement { Name.Length: > 0 } named && named.Resources.ThemeDictionaries.Count > 0)
			{
				WalkElementDictionary(named, named.Name);
			}

			if (countUsage)
			{
				foreach (var brush in BrushesOf(node)) usage[brush] = usage.GetValueOrDefault(brush) + 1;
			}

			int count = VisualTreeHelper.GetChildrenCount(node);
			for (int i = 0; i < count; i++)
			{
				WalkTree(VisualTreeHelper.GetChild(node, i), usage, countUsage);
			}
		}

		private void WalkElementDictionary(FrameworkElement element, string source)
		{
			var dict = element.Resources;
			if (dict.ThemeDictionaries.Count == 0 && dict.MergedDictionaries.Count == 0
				&& !ThemeTunerCatalogue.ThemelessOf(source).Any()) return;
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

		// ===== Editing ===================================================================================

		/// <summary>Sets the selected brush's colour live and saves it (the colour field, Hex box, steps).</summary>
		public void SetSelectedColor(Color color)
		{
			if (Selected is not { } row || row.NowColor == color) return;
			SetColor(row, color);
		}

		/// <summary>Lightens (amount &gt; 0) or darkens the selected brush by a step, alpha kept.</summary>
		public void StepSelected(double amount)
		{
			if (Selected is not { } row) return;
			var c = row.NowColor;
			byte Step(byte v) => (byte)Math.Clamp(Math.Round(v + 255 * amount), 0, 255);
			SetColor(row, Color.FromArgb(c.A, Step(c.R), Step(c.G), Step(c.B)));
		}

		public void ResetSelected()
		{
			if (Selected is { } row) SetColor(row, row.OriginalColor);
		}

		public void ResetAll()
		{
			foreach (var row in Rows.Values.Where(r => r.IsNamed && (r.IsEdited || Overrides.ContainsKey(r.Id))).ToList())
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
			RefreshPlaces();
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
			FooterText = edited == 0 ? "No edits" : $"{edited} edited, saved";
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
		// (see Probe for the rule): its place opens with the part selected. A colour Anvil has no name for fills the
		// unnamed-pick card instead. It stays on until Pick is pressed again or the tuner closes.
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

		private void OnPickPressed(object sender, PointerRoutedEventArgs e)
		{
			if (sender is UIElement root) PickAt(e.GetCurrentPoint(root).Position, root);
		}

		/// <summary>Picks at a point in <paramref name="root"/>'s coordinates (a window's content): selects the part
		/// painting there, or says what is there when Anvil has no name for it.</summary>
		public void PickAt(Windows.Foundation.Point point, UIElement root)
		{
			if (!IsPicking) return;
			Rescan(); // fresh instances first, so the brush found is matched to its row

			var probe = Probe(point, root);
			var owners = probe.Brush is null ? new List<ThemeTunerBrush>() : OwnersOf(probe.Brush);
			// The most specific named owner: the control's own copy, then App, then the shared WinUI ones.
			var row = owners.Where(r => r.IsNamed)
				.OrderBy(r => r.Source == WinUiSource ? 2 : r.Source == AppSource ? 1 : 0).FirstOrDefault();
			if (row is not null)
			{
				UnnamedPick = null;
				GoTo(row);
			}
			else
			{
				Selected = null;
				UnnamedPick = DescribeUnnamed(probe.Element, probe.Part, probe.Brush, owners, probe.Hits, root);
			}
			Picked?.Invoke(this, EventArgs.Empty);
		}

		// The card for a pick with no Anvil name. The raw brush keys go only into Copy details, never on the card.
		private ThemeTunerUnnamedPick DescribeUnnamed(UIElement? painted, string part, SolidColorBrush? brush,
			List<ThemeTunerBrush> owners, List<UIElement> hits, UIElement root)
		{
			var at = painted ?? hits.FirstOrDefault();
			var what = at is null ? "Nothing under the click" : Describe(at) + (part.Length > 0 ? ", " + part : "");
			var window = root is UserControl ? root.GetType().Name : "MainWindow";
			var control = NearestControl(at);
			var where = control is null || control == window ? $"In {window}" : $"In {control}, {window}";

			string reason;
			if (brush is null)
			{
				reason = part.Length > 0 ? "It is a gradient, a picture or a blur, so there is no one colour to change."
					: "Nothing there paints a plain colour (it may be the map or a picture).";
			}
			else if (owners.Any(r => r.Source == WinUiSource && (r.Key.StartsWith("Accent", StringComparison.Ordinal) || r.Key.StartsWith("SystemAccent", StringComparison.Ordinal))))
			{
				reason = "It is your Windows accent colour, which Anvil always takes from Windows.";
			}
			else if (owners.All(r => r.Source == UnnamedSource))
			{
				reason = "Its colour is fixed in the XAML, so it can't be tuned until it has an Anvil name.";
			}
			else
			{
				reason = "Its colour is WinUI's own, so it can't be tuned until it has an Anvil name.";
			}

			var details = new StringBuilder();
			details.AppendLine("Theme Tuner pick with no Anvil name");
			details.AppendLine($"Part: {what}");
			details.AppendLine($"Where: {where[3..]}");
			details.AppendLine($"Theme: {ThemeKey}");
			if (brush is not null)
			{
				details.AppendLine($"Colour: {ThemeTunerBrush.ToHex(brush.Color)}");
				details.AppendLine($"Brush: {string.Join(", ", owners.Select(r => r.Id))}");
			}
			details.AppendLine($"Under the click: {string.Join(" > ", hits.Select(Describe))}");
			return new ThemeTunerUnnamedPick(what, where, reason, brush?.Color, details.ToString());
		}

		private static string? NearestControl(UIElement? element)
		{
			for (DependencyObject? node = element; node is not null; node = VisualTreeHelper.GetParent(node))
			{
				if (node is UserControl) return node.GetType().Name;
			}
			return null;
		}

		public void DismissUnnamedPick() => UnnamedPick = null;

		public void CopyUnnamedPick()
		{
			if (UnnamedPick is { } pick) CopyText(pick.Details);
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
				: new List<ThemeTunerBrush> { Register(UnnamedSource, ThemeTunerBrush.ToHex(brush.Color), brush) };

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
			bool exists = File.Exists(_overridesPath);
			try
			{
				if (exists)
				{
					_overrides = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(File.ReadAllText(_overridesPath)) ?? new();
				}
			}
			catch (Exception ex)
			{
				_logger.LogWarning(ex, "ThemeTuner: could not read {Path}; starting with no edits", _overridesPath);
				_overrides = new();
				exists = false;
			}

			// Important: always, even with no file: it also stamps the format, so a new file is never migrated later.
			if (!ThemeTunerCatalogue.Migrate(_overrides, out var dropped)) return;
			if (dropped.Count > 0) _logger.LogInformation("ThemeTuner: dropped edits to colours it no longer lists: {Ids}", string.Join(", ", dropped));
			if (exists) SaveOverrides();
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

		/// <summary>Puts every saved edit on the clipboard, per theme and per file, as XAML to paste over the old values,
		/// each with its part's name and its old value.</summary>
		public void CopyChanges()
		{
			var text = new StringBuilder();
			foreach (var (theme, map) in _overrides.Where(t => ThemeTunerCatalogue.IsTheme(t.Key)).OrderBy(t => t.Key))
			{
				if (map.Count == 0) continue;
				var dictKey = theme == "Light" ? "Light" : "Default";
				text.AppendLine($"<!-- Theme Tuner edits, {theme} (ThemeDictionaries x:Key=\"{dictKey}\") -->");
				foreach (var bySource in map.GroupBy(kv => kv.Key.Split('|')[0]).OrderBy(g => g.Key))
				{
					var where = bySource.Key switch
					{
						AppSource => "Controls/Styles.xaml",
						WinUiSource => "Controls/Styles.xaml, as NEW entries",
						"OverlayBar" => "MainWindow.xaml, TopChrome's own ThemeDictionaries",
						_ => bySource.Key + ".xaml, its own resources",
					};
					text.AppendLine($"<!-- {where} -->");
					foreach (var (id, hex) in bySource.OrderBy(kv => kv.Key))
					{
						var key = id[(id.IndexOf('|') + 1)..];
						var part = ThemeTunerCatalogue.Find(id) is { } named
							? $"{named.Place.Title}, {named.Part.Name}{(named.Part.Themeless ? " (one value for every theme)" : "")}" : id;
						var was = _rowsByTheme.TryGetValue(theme, out var rows) && rows.TryGetValue(id, out var row) ? $"; was {row.OriginalHex}" : "";
						text.AppendLine($"<SolidColorBrush x:Key=\"{key}\" Color=\"{hex}\"/> <!-- {part}{was} -->");
					}
				}
				text.AppendLine();
			}
			AppendShadowChanges(text);
			CopyText(text.Length > 0 ? text.ToString() : "<!-- Theme Tuner: no edits -->");
		}

		private static void CopyText(string text)
		{
			var package = new DataPackage();
			package.SetText(text);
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
