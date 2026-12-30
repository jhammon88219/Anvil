// THE WINDOW'S LAYOUT CODE: where the pane name tags, the chrome hairline and the docked
// sections sit, and the x:Bind helpers MainWindow.xaml's layout binds to. Code because each reads the room
// the docked sections leave the map; the elements themselves are declared in MainWindow.xaml.
using System;
using Anvil.Controls.Primitives;
using Anvil.Models;
using Anvil.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Anvil.Controls.Windows
{
	public sealed partial class MainWindow
	{
		// Called once from the constructor, after InitializeComponent: every change that moves the pane name tags re-places them.
		private void InitLayoutHooks()
		{
			// The sections moved: so did the map's room, and everything that keeps to it.
			DockHost.Arranged += (_, _) =>
			{
				PlacePaneNameTags();
				UpdateNotchInputRegions();
			};

			// Whenever the pane layout changes too (and when the top bar does - its SizeChanged).
			ViewModel.Radar.PropertyChanged += (_, e) =>
			{
				if (e.PropertyName == nameof(RadarViewModel.PaneLayout)) PlacePaneNameTags();
			};
			PlacePaneNameTags();
			TemporalPaneLayer.SizeChanged += (_, _) => PlacePaneNameTags();
		}

		// ===== THE MAP AS A SECTION (MapViewModel.MapDock, 2026-12-29) =====
		// The map fills the window behind the sections, or keeps to the room of its own section. So does all that lies on it: the pane
		// name tags' grid and the loading screen. Its spot and zoom stay: NativeMaps keeps its centre through any resize.
		private void PlaceMap()
		{
			var at = new Thickness(0);
			if (DockHost.IsBackgroundASection)
			{
				var room = DockHost.BackgroundBounds;
				at = new Thickness(room.X, BarFoot + room.Y, Math.Max(0, DockHost.ActualWidth - room.Right), Math.Max(0, DockHost.ActualHeight - room.Bottom));
			}
			if (NativeMapHost.Margin == at) return;
			NativeMapHost.Margin = at;
			PaneNotchLayer.Margin = at;
			LoopGate.Margin = at;
		}

		// The top bar's foot, or the screen's top while full screen overlays the bar: where the sections' layer starts.
		private double BarFoot => IsTopBarOverlaid ? 0 : TopChrome.SurfaceHeight; // FULL-SCREEN (bolt-on): bar overlaid

		// What the docked sections leave the map, in the layer's own coordinates (DockHost starts at its corner), without the
		// gaps beside them. Everything, before the first arrange.
		private global::Windows.Foundation.Rect MapRoom => DockHost.BackgroundBounds is { Width: > 0 } room
			? room
			: new global::Windows.Foundation.Rect(0, 0, TemporalPaneLayer.ActualWidth, DockHost.ActualHeight);

		// ===== THE CHROME HAIRLINE (canvas option 7A, 2026-12-26; declared in MainWindow.xaml) =====
		// One line on the top bar's foot, straight across the window, in three pieces: the run over the map sits under the pane name
		// tags so each tag's face covers it (PaneNotchLayer), the other two over the sections. With a section docked above the map, or
		// the map a section itself, the left piece takes the whole width.
		private void PlaceChromeHairlines()
		{
			var room = MapRoom;
			var width = TemporalPaneLayer.ActualWidth;
			var reachesTop = room.Y <= 0 && !DockHost.IsBackgroundASection;
			var left = reachesTop ? room.X : width;
			var right = reachesTop ? Math.Max(0, width - room.Right) : 0;

			// The top bar's foot - the same top the top-row tags hang from (PlacePaneNameTags), the screen top while full screen
			// overlays the bar.
			var top = BarFoot;
			ChromeHairlineTop.Visibility = ShownWhen(reachesTop);
			ChromeHairlineTop.Margin = new Thickness(left, top, right, 0);
			ChromeHairlineTopLeft.Width = left;
			ChromeHairlineTopRight.Width = right;
		}

		// The sections' layer runs from the TOP BAR's foot to the window bottom.
		private void ApplyPaneLayerMargin() =>
			// FULL-SCREEN (bolt-on): from the screen's top in full screen - the auto-hidden bar slides OVER the sections.
			TemporalPaneLayer.Margin = new Thickness(0, BarFoot, 0, 0);

		// ===== PANE NAME TAGS =====
		// Each tag spans its pane cell and centres itself there (PaneNameTag.xaml), so it NEVER MOVES sideways -
		// not for a section opening beside it or covering it. This sets only the TOP: the top row hangs from the top bar
		// (its MEASURED height, or the screen top while full screen overlays the bar), or from a section docked above the map; Quad's bottom row hangs from its own
		// cell's top, the line between the rows. The elements are declared in XAML (PaneNameTagPane0...3). Compare with
		// radar's corner labels move under the tags here too.
		private const double PaneNameTagHeight = 26; // PaneNameTag.xaml's; a hidden tag has none to ask for
		private const double CompareLabelGap = 8;    // below the tag
		private const double CompareLabelInset = 12; // in from the pane's left edge (or the left side's)

		private void PlacePaneNameTags()
		{
			PlaceMap(); // the tags' grid goes with it

			if (PaneNotchLayer.ActualWidth <= 0)
			{
				return;
			}

			var layout = ViewModel.Radar.PaneLayout;
			// In its own section the map's grid starts at the map's corner, and there is nothing over it.
			var room = DockHost.IsBackgroundASection ? default : MapRoom;
			var top = DockHost.IsBackgroundASection ? 0 : BarFoot + room.Y;

			var tags = new[] { PaneNameTagPane0, PaneNameTagPane1, PaneNameTagPane2, PaneNameTagPane3 };
			for (var i = 0; i < tags.Length; i++)
			{
				tags[i].Margin = new Thickness(0, layout.CellOf(i).Row == 0 ? top : 0, 0, 0);
			}

			// Compare with radar (two across): each corner label just under its pane's tag, clear of
			// the sections on the left.
			var labelTop = top + PaneNameTagHeight + CompareLabelGap;
			CompareRadarPaneLabel.Margin = new Thickness(CompareLabelInset + room.X, labelTop, 0, 0);
			CompareModelPaneLabel.Margin = new Thickness(CompareLabelInset, labelTop, 0, 0);

			// The top bar casts its shadow only where it OVERLAYS the map (full screen); docked, it just stops at the map.
			TopChrome.EdgeStyle = IsTopBarOverlaid ? BarEdgeStyle.CastShadow : BarEdgeStyle.None; // FULL-SCREEN (bolt-on)

			// A map this narrow is all map: no tags over it. Panes keep theirs, however narrow, in a wider one.
			PaneNotchLayer.Opacity = DockHost.IsBackgroundASection && DockHost.BackgroundBounds.Width <= LeastWidthWithTags ? 0 : 1;

			PlaceChromeHairlines();
		}

		private const double LeastWidthWithTags = 200;

		// ===== Pane notches =====
		// The overlay grid in MainWindow.xaml has to line its cells up with the map's pane rects, so both
		// sides take the groove width from the same constant and the placement from PaneLayoutInfo.CellOf.
		// x:Bind functions rather than VM properties: this is view geometry, so it stays in the view and
		// Anvil.Core keeps no notion of grid cells.
		public GridLength PaneGutter => new(PaneLayoutInfo.GutterPx);

		public int PaneRow(PaneLayout layout, int index) => layout.CellOf(index).Row;
		public int PaneColumn(PaneLayout layout, int index) => layout.CellOf(index).Column;
		public int PaneRowSpan(PaneLayout layout, int index) => layout.CellOf(index).RowSpan;
		public int PaneColumnSpan(PaneLayout layout, int index) => layout.CellOf(index).ColumnSpan;

		/// <summary>
		/// A pane's name tag shows while its pane is up, View -> Pane names is on, AND a radar site is selected (Now and Past
		/// alike) or a ForeCast model draws. NO SITE, NO TAG (the user's call, 2026-11-04, the console's same rule).
		/// </summary>
		public Visibility PaneNameTagVisibility(bool paneVisible, bool namesOn, bool hasSite, bool modelDrawing) =>
			ShownWhen(paneVisible && namesOn && (hasSite || modelDrawing));

		/// <summary>Shown or not, by a flag.</summary>
		public Visibility ShownWhen(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;

		/// <summary>The window's ground behind the map: the selected theme's GroundColor (AppTheme), the same colour the
		/// map host paints between panes and the splash screen uses, so nothing flashes before the first map frame.
		/// A brush from code because the colour is theme DATA (a hex string), not a XAML theme resource.</summary>
		public SolidColorBrush GroundBrush(string? groundColor) => new(Converters.ColorUtil.FromHex(groundColor));

		/// <summary>COMPARE WITH RADAR: the two panes' corner labels show only while comparing.</summary>
		public Visibility CompareLabelVisibility(bool comparing) => comparing ? Visibility.Visible : Visibility.Collapsed;

		/// <summary>The radar pane's corner label: "KTLX, live radar" ("Live radar" before a site is picked).</summary>
		public string RadarPaneLabel(RadarOption? site) =>
			site?.Site is { } s ? $"{s.Id} · live radar" : "Live radar · pick a site";
	}
}
