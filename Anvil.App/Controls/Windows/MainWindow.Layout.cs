// THE WINDOW'S LAYOUT CODE: where the time strip, the map-tools tab, the pane headers and the docked
// sections sit, and the x:Bind helpers MainWindow.xaml's layout binds to. Code because each reads the room
// the docked sections leave the map; the elements themselves are declared in MainWindow.xaml.
using System;
using Anvil.Controls.Composites;
using Anvil.Controls.Primitives;
using Anvil.Models;
using Anvil.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Anvil.Controls.Windows
{
	public sealed partial class MainWindow
	{
		// Called once from the constructor, after InitializeComponent: every change that moves the strip, the tools tab
		// or the pane headers re-lays them.
		private void InitLayoutHooks()
		{
			// The sections moved: so did the map's room, and everything that keeps to it.
			DockHost.Arranged += (_, _) =>
			{
				LayoutRadarStrip();
				PlacePaneHeaders();
				UpdateNotchInputRegions();
			};

			// PANE HEADERS: re-placed whenever the pane layout changes (and when the top bar does - its SizeChanged).
			ViewModel.Radar.PropertyChanged += (_, e) =>
			{
				if (e.PropertyName == nameof(RadarViewModel.PaneLayout)) PlacePaneHeaders();
			};
			PlacePaneHeaders();

			// THE TIME STRIP + TOOLS TAB (LayoutRadarStrip): the window's width, the strip showing / hiding and the tab
			// showing / hiding.
			TemporalPaneLayer.SizeChanged += (_, _) =>
			{
				LayoutRadarStrip();
				PlacePaneHeaders();
			};
			RadarStrip.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => LayoutRadarStrip());
			MapToolsTab.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) =>
			{
				LayoutRadarStrip();
				PlacePaneHeaders();
			});
		}

		// ===== THE TIME STRIP + THE MAP-TOOLS TAB (one raised block) =====
		// The strip runs the WHOLE window width (the user's call, 2026-12-11: ends beside a side's edge read as cutting into the
		// chrome); its content's SCRUBBER stays on the WINDOW's midpoint. The docked sections stop on its top (LayoutSections).
		// The tools TAB stands at the foot of the map's room, centred on the window's midpoint while it fits there, else on the
		// room's. CODE, because it reads that room; called on the layer's size, the strip's and the tab's visibility, and every
		// time the sections are arranged.
		private void LayoutRadarStrip()
		{
			var width = TemporalPaneLayer.ActualWidth;
			if (width <= 0)
			{
				return;
			}
			LayoutSections();

			var room = MapRoom;
			var left = room.X;
			var right = Math.Max(0, width - room.Right);
			var foot = DockHost.Margin.Bottom + Math.Max(0, DockHost.ActualHeight - room.Bottom);

			// The tools' own width, asked of the row itself: the tab's could be a clipped one.
			ToolsStrip.Measure(new global::Windows.Foundation.Size(double.PositiveInfinity, MapToolsTab.Height));
			var wanted = ToolsStrip.DesiredSize.Width + MapToolsTab.Padding.Left + MapToolsTab.Padding.Right;
			var centred = 2 * Math.Min(width / 2 - left, width / 2 - right);
			var fits = centred >= wanted;
			MapToolsTab.Margin = fits ? new Thickness(0, 0, 0, foot) : new Thickness(left, 0, right, foot);
			MapToolsTab.MaxWidth = Math.Max(0, fits ? centred : room.Width);
			MapToolsTab.InvalidateMeasure(); // the row was just measured without its limit

			PlaceChromeHairlines(DockHost.Margin.Bottom);
		}

		// What the docked sections leave the map, in the layer's own coordinates (DockHost starts at its corner). Up to each side's
		// outer hairline, which is drawn just outside it. Everything, before the first arrange.
		private global::Windows.Foundation.Rect MapRoom => DockHost.BackgroundBounds is { Width: > 0 } room
			? room
			: new global::Windows.Foundation.Rect(0, 0, TemporalPaneLayer.ActualWidth, DockHost.ActualHeight);

		// ===== THE SECTIONS BETWEEN THE STRIPS (the user's call, 2026-12-11, for the panes before them) =====
		// They start at the top bar's foot (their layer's top: ApplyPaneLayerMargin) and stop on the time strip's top (while it
		// shows). A strip hidden gives its height back.
		private void LayoutSections() =>
			DockHost.Margin = new Thickness(0, 0, 0, RadarStrip.Visibility == Visibility.Visible ? RadarStrip.Height : 0);

		// ===== THE CHROME HAIRLINE FRAME (the user's call, 2026-12-14; declared in MainWindow.xaml) =====
		// The top line sits on the top bar's foot, the bottom line on the time strip's top. Each runs from the OUTER hairline of the
		// side on the left to the one on the right, or to the window edge where no section is docked, which drops that side's stub
		// and corner. The TOP line is three pieces: a corner per side (over the sections) and the straight run between them, which
		// sits under the pane header tabs so each tab's face covers it (MainWindow.xaml, PaneNotchLayer). The bottom line and the
		// tools tab's outline hide while the time strip does: there is then no chrome to line. With a section docked between the
		// map and a strip, that line goes too: DragDock's own line is there.
		private const double ChromeHairlineCorner = 3;

		// The corner pieces' size: the 3 px curve plus the 1 px stub that meets the side's shortened outer hairline.
		private const double ChromeHairlineCornerBox = 4;

		private void PlaceChromeHairlines(double bottom)
		{
			var room = MapRoom;
			var hasLeft = room.X > 0;
			var hasRight = room.Right < TemporalPaneLayer.ActualWidth - 0.5;
			var leftInset = Math.Max(0, room.X - 1);
			var rightInset = Math.Max(0, TemporalPaneLayer.ActualWidth - room.Right - 1);
			var reachesTop = room.Y <= 0;
			var reachesBottom = room.Bottom >= DockHost.ActualHeight - 1;

			// The top run starts where each corner piece ends (or at the window edge), on the top bar's foot - the same
			// top the top-row tabs hang from (PlacePaneHeaders), the screen top while full screen overlays the bar.
			var top = IsTopBarOverlaid ? 0 : TopChrome.SurfaceHeight; // FULL-SCREEN (bolt-on): bar overlaid
			ChromeHairlineTop.Visibility = ShownWhen(reachesTop);
			ChromeHairlineTop.Margin = new Thickness(
				hasLeft ? leftInset + ChromeHairlineCornerBox : 0, top,
				hasRight ? rightInset + ChromeHairlineCornerBox : 0, 0);
			ChromeHairlineTopLeftCorner.Visibility = ShownWhen(hasLeft && reachesTop);
			ChromeHairlineTopLeftCorner.Margin = new Thickness(leftInset, 0, 0, 0);
			ChromeHairlineTopRightCorner.Visibility = ShownWhen(hasRight && reachesTop);
			ChromeHairlineTopRightCorner.Margin = new Thickness(0, 0, rightInset, 0);

			var stripShown = bottom > 0;
			ChromeHairlineBottom.Visibility = ShownWhen(stripShown && reachesBottom);
			MapToolsTabHairline.Visibility = ShownWhen(stripShown || !reachesBottom);
			ChromeHairlineBottom.Margin = new Thickness(leftInset, 0, rightInset, bottom);
			ChromeHairlineBottom.BorderThickness = new Thickness(hasLeft ? 1 : 0, 0, hasRight ? 1 : 0, 1);
			ChromeHairlineBottom.CornerRadius = new CornerRadius(0, 0, hasRight ? ChromeHairlineCorner : 0, hasLeft ? ChromeHairlineCorner : 0);
		}

		// The sections' layer (the map-tools tab and the time strip are in it too) runs from the TOP BAR's foot to the window
		// bottom; LayoutSections then keeps the sections between the strips.
		private void ApplyPaneLayerMargin() =>
			// FULL-SCREEN (bolt-on): from the screen's top in full screen - the auto-hidden bar slides OVER the sections.
			TemporalPaneLayer.Margin = new Thickness(0, IsTopBarOverlaid ? 0 : TopChrome.SurfaceHeight, 0, 0);

		// ===== PANE HEADER TABS (the user's call, 2026-12-14, canvas "Pane picker tabs + hover legends", option C) =====
		// Each header spans its pane cell and centres its tab there itself (PaneHeader.xaml), so the tab NEVER MOVES sideways -
		// not for a section opening beside it or covering it. This sets only the TOP: the top row hangs from the top bar
		// (its MEASURED height, or the screen top while full screen overlays the bar), or from a section docked above the map; Quad's bottom row hangs from its own
		// cell's top, the line between the rows. The elements are declared in XAML (PaneHeaderPane0...3). Compare with
		// radar's corner labels move under the tabs here too.
		private const double CompareLabelGap = 8;    // below the header
		private const double CompareLabelInset = 12; // in from the pane's left edge (or the left side's)

		// The top bar's PLACE SEARCH is as wide as pane 0's header CONTENT (the old selector's width rule, 2026-11-03) - and
		// KEEPS it whether or not the header shows: a hidden header is invisible but still laid out (IsNotchShown). Only the
		// FULL radar form counts (Single or two across; Quad is compact, a drawing model wears the model form).
		private void OnPaneHeaderContentWidthChanged(object? sender, double width)
		{
			if (ViewModel.Radar.PaneLayout != PaneLayout.Quad && !ViewModel.ShortRange.IsDrawing && width > 0)
			{
				PlaceSearchBox.Width = width;
			}
		}

		private PaneHeader[] PaneHeaders => new[] { PaneHeaderPane0, PaneHeaderPane1, PaneHeaderPane2, PaneHeaderPane3 };

		private void PlacePaneHeaders()
		{
			if (PaneNotchLayer.ActualWidth <= 0)
			{
				return;
			}

			var layout = ViewModel.Radar.PaneLayout;
			var top = IsTopBarOverlaid ? 0 : TopChrome.SurfaceHeight; // FULL-SCREEN (bolt-on): bar overlaid
			var room = MapRoom;
			top += room.Y;

			var headers = PaneHeaders;
			for (var i = 0; i < headers.Length; i++)
			{
				headers[i].Margin = new Thickness(0, layout.CellOf(i).Row == 0 ? top : 0, 0, 0);
			}

			// Compare with radar (two across): each corner label just under its pane's tab, clear of
			// the sections on the left.
			var labelTop = top + PaneHeaderPane0.ActualHeight + CompareLabelGap;
			CompareRadarPaneLabel.Margin = new Thickness(CompareLabelInset + room.X, labelTop, 0, 0);
			CompareModelPaneLabel.Margin = new Thickness(CompareLabelInset, labelTop, 0, 0);

			// The top bar casts its shadow only where it OVERLAYS the map (full screen); docked, it just stops at the map.
			TopChrome.EdgeStyle = IsTopBarOverlaid ? BarEdgeStyle.CastShadow : BarEdgeStyle.None; // FULL-SCREEN (bolt-on)

			PlaceChromeHairlines(DockHost.Margin.Bottom);
		}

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
		/// A pane's selector shows while View -> Pane selectors is on, its pane is up, AND a radar site is selected
		/// (Now and Past alike) - or a ForeCast model draws (the selector's read-only model form needs no site).
		///
		/// <para>Important: NO SITE, NO SELECTOR (the user's call, 2026-11-04, alongside the console's same rule): the map is
		/// bare until a site is picked, and the selector arrives with its loop.</para>
		///
		/// <para>Important: HIDDEN = INVISIBLE, NOT COLLAPSED (2026-11-04): a hidden selector stays LAID OUT (Opacity 0, not
		/// hit-testable), so its width is always measured and the top bar's place search keeps it whether or not the selector
		/// shows (OnPaneHeaderContentWidthChanged). Only a pane that isn't in the layout collapses its selector (Visibility).</para>
		/// </summary>
		public bool IsNotchShown(bool selectorsVisible, bool hasSite, bool modelDrawing) =>
			selectorsVisible && (hasSite || modelDrawing);

		public double NotchOpacity(bool selectorsVisible, bool hasSite, bool modelDrawing) =>
			IsNotchShown(selectorsVisible, hasSite, modelDrawing) ? 1 : 0;

		/// <summary>Shown or not, by a flag.</summary>
		public Visibility ShownWhen(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;

		// The map-tools tab: View's Map tools pick, held back while the PastCast loading screen is up (the sections are too,
		// MapViewModel.OnLoadingScreenChanged). The saved pick is never touched, so the tab comes back.
		public Visibility MapToolsTabVisibility(bool wanted, bool loading) => wanted && !loading ? Visibility.Visible : Visibility.Collapsed;

		/// <summary>The radar strip: View -> Radar console on, AND a radar site selected (Now and Past alike, the
		/// user's call 2026-11-04) - or a ForeCast model playing in it, which needs no site.</summary>
		public Visibility RadarStripVisibility(bool consoleOn, bool hasSite, bool modelConsole) =>
			consoleOn && (hasSite || modelConsole) ? Visibility.Visible : Visibility.Collapsed;

		/// <summary>MODEL MODE (the bar's console cell): RadarControls goes INVISIBLE, never Collapsed, while ModelConsole
		/// plays over it - the strip's layout keeps measuring it (see MainWindow.xaml at TimeModule). The argument is
		/// ShortRange.IsModelConsoleShown (drawing and NOT comparing with radar).</summary>
		public double RadarConsoleOpacity(bool modelConsole) => modelConsole ? 0 : 1;

		public bool IsRadarConsoleLive(bool modelConsole) => !modelConsole;

		// Important: Visibility, not x:Load: x:Load in a Window's XAML generates a FindName call a Window doesn't have (CS1061).
		public Visibility ModelConsoleVisibility(bool modelConsole) => modelConsole ? Visibility.Visible : Visibility.Collapsed;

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
