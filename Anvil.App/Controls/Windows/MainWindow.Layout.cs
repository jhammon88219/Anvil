// THE WINDOW'S LAYOUT CODE: where the time strip, the map-tools tab, the pane headers and the temporal
// panes' layer sit, and the x:Bind helpers MainWindow.xaml's layout binds to. Code because each reads the window's width
// and which panes show; the elements themselves are declared in MainWindow.xaml.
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
			// A temporal pane showing / hiding moves the strip's ends, the tab's room and the headers' visible part.
			ViewModel.PropertyChanged += (_, e) =>
			{
				if (e.PropertyName is nameof(MapViewModel.IsPastPaneShown) or nameof(MapViewModel.IsNowPaneShown)
					or nameof(MapViewModel.IsForePaneShown))
				{
					LayoutRadarStrip();
					PlacePaneHeaders();
				}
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
			// A pane minimized / restored changes its width (OnTemporalPaneSizeChanged).
			TemporalPanePastCast.SizeChanged += OnTemporalPaneSizeChanged;
			TemporalPaneNowCast.SizeChanged += OnTemporalPaneSizeChanged;
			TemporalPaneForeCast.SizeChanged += OnTemporalPaneSizeChanged;
		}

		// ===== THE TIME STRIP + THE MAP-TOOLS TAB (one raised block) =====
		// The strip runs the WHOLE window width (the user's call, 2026-12-11, canvas "Temporal panes between the strips":
		// the panes' edge ran alongside the strip's ends and read as cutting into the chrome); its content's SCRUBBER
		// stays on the WINDOW's midpoint. The temporal panes stop on its top (PlaceTemporalPanes). The tools TAB stands on
		// the strip's top (or the window bottom while the strip is hidden), centred on the window's midpoint, never wider
		// than the room between the temporal panes. CODE, because it reads the window width and which panes show; called on
		// the layer's size, the strip's visibility and the panes' shown flags and widths.
		private void LayoutRadarStrip()
		{
			var width = TemporalPaneLayer.ActualWidth;
			if (width <= 0)
			{
				return;
			}

			var stripShown = RadarStrip.Visibility == Visibility.Visible;
			var leftPane = ShownLeftPaneWidth;
			var rightPane = ShownRightPaneWidth;

			// The tools tab: standing ON the strip (or the window bottom), centred on the window's midpoint by its own
			// alignment. MaxWidth = twice the room from the midpoint to the NEARER pane, so it stays centred and clear of
			// both panes; a row wider than that is clipped at the ends rather than wrapped.
			MapToolsTab.Margin = new Thickness(0, 0, 0, stripShown ? RadarStrip.Height : 0);
			MapToolsTab.MaxWidth = Math.Max(0, 2 * Math.Min(width / 2 - leftPane, width / 2 - rightPane));

			PlaceTemporalPanes();
		}

		// ===== THE TEMPORAL PANES BETWEEN THE STRIPS (the user's call, 2026-12-11) =====
		// Each pane starts at the top bar's foot (its layer's top: ApplyPaneLayerMargin) and stops on the time strip's top
		// (while it shows), so neither the pane nor its edge ever meets chrome. A strip hidden gives its height back.
		// (Until 2026-12-14 the panes started under the top row of pane headers; the headers are tabs now, and a pane
		// covers a tab it overlaps.) Called from LayoutRadarStrip and PlacePaneHeaders, which every change that moves
		// either strip already calls.
		private void PlaceTemporalPanes()
		{
			var bottom = RadarStrip.Visibility == Visibility.Visible ? RadarStrip.Height : 0;
			var margin = new Thickness(0, 0, 0, bottom);
			TemporalPanePastCast.Margin = margin;
			TemporalPaneNowCast.Margin = margin;
			TemporalPaneForeCast.Margin = margin;
			TemporalPaneNowCastEmptyDropAreas.Margin = margin;
			TemporalPaneForeCastEmptyDropAreas.Margin = margin;
			// A map card dragged off its warning stays on the part of the map none of these cover.
			NativeMapHost.PopupInsets = new Thickness(ShownLeftPaneWidth, IsTopBarOverlaid ? 0 : TopChrome.SurfaceHeight,
				ShownRightPaneWidth, bottom);
			PlaceChromeHairlines(bottom);
		}

		// ===== THE CHROME HAIRLINE FRAME (the user's call, 2026-12-14; declared in MainWindow.xaml) =====
		// The top line sits on the panes' top (the top bar's foot), the bottom line on their bottom. Each runs from the
		// left pane's OUTER hairline (its last column: width - 1) to the ForeCast pane's (its first column: width - 1 in from
		// the right), or to the window edge where no pane shows, which drops that side's stub and corner. The TOP line is
		// three pieces: a corner per pane (over the panes) and the straight run between them, which sits under the pane
		// header tabs so each tab's face covers it (MainWindow.xaml, PaneNotchLayer). The bottom line and the tools tab's
		// outline hide while the time strip does: the panes then reach the window bottom and there is no chrome to line.
		// Code because it reads the pane widths and the strips; called with the panes' own margins, so it moves in the same
		// layout pass as a pane being minimized or restored.
		private const double ChromeHairlineCorner = 3;

		// The corner pieces' size: the 3 px curve plus the 1 px stub that meets the pane's shortened outer hairline.
		private const double ChromeHairlineCornerBox = 4;

		private void PlaceChromeHairlines(double bottom)
		{
			var left = ShownLeftPaneWidth;
			var right = ShownRightPaneWidth;
			var leftSide = left > 0 ? 1 : 0;
			var rightSide = right > 0 ? 1 : 0;
			var leftInset = Math.Max(0, left - 1);
			var rightInset = Math.Max(0, right - 1);
			var leftCorner = left > 0 ? ChromeHairlineCorner : 0;
			var rightCorner = right > 0 ? ChromeHairlineCorner : 0;

			// The top run starts where each corner piece ends (or at the window edge), on the top bar's foot - the same
			// top the top-row tabs hang from (PlacePaneHeaders), the screen top while full screen overlays the bar.
			var top = IsTopBarOverlaid ? 0 : TopChrome.SurfaceHeight; // FULL-SCREEN (bolt-on): bar overlaid
			ChromeHairlineTop.Margin = new Thickness(
				left > 0 ? leftInset + ChromeHairlineCornerBox : 0, top,
				right > 0 ? rightInset + ChromeHairlineCornerBox : 0, 0);
			ChromeHairlineTopLeftCorner.Visibility = left > 0 ? Visibility.Visible : Visibility.Collapsed;
			ChromeHairlineTopLeftCorner.Margin = new Thickness(leftInset, 0, 0, 0);
			ChromeHairlineTopRightCorner.Visibility = right > 0 ? Visibility.Visible : Visibility.Collapsed;
			ChromeHairlineTopRightCorner.Margin = new Thickness(0, 0, rightInset, 0);

			var stripShown = bottom > 0;
			ChromeHairlineBottom.Visibility = stripShown ? Visibility.Visible : Visibility.Collapsed;
			MapToolsTabHairline.Visibility = stripShown ? Visibility.Visible : Visibility.Collapsed;
			ChromeHairlineBottom.Margin = new Thickness(leftInset, 0, rightInset, bottom);
			ChromeHairlineBottom.BorderThickness = new Thickness(leftSide, 0, rightSide, 1);
			ChromeHairlineBottom.CornerRadius = new CornerRadius(0, 0, rightCorner, leftCorner);
		}

		// The LEFT pane's width, read off the pane that shows (Past excludes Now): Styles.xaml TemporalPaneWidth, or 40 while
		// it is MINIMIZED to its keys (TemporalPane owns its Width - so the two can't disagree). Before the panes exist it
		// falls back to the same TemporalPaneWidth resource.
		private double LeftPaneWidth =>
			(ViewModel.IsPastPaneShown ? TemporalPanePastCast?.Width : TemporalPaneNowCast?.Width)
			?? (double)Application.Current.Resources["TemporalPaneWidth"];

		// How far each temporal pane reaches in from its window edge: its width while it shows, else 0. The strip and the
		// pane headers dock to these.
		private double ShownLeftPaneWidth => ViewModel.IsPastPaneShown || ViewModel.IsNowPaneShown ? LeftPaneWidth : 0;
		private double ShownRightPaneWidth => ViewModel.IsForePaneShown ? TemporalPaneForeCast.Width : 0;

		// A pane minimized or restored changes its WIDTH: everything docked to it moves (strip ends, tools tab, headers).
		private void OnTemporalPaneSizeChanged(object sender, SizeChangedEventArgs e)
		{
			if (e.PreviousSize.Width == e.NewSize.Width) { return; }
			LayoutRadarStrip();
			PlacePaneHeaders();
			UpdateNotchInputRegions();
		}

		// The temporal panes' layer (the map-tools tab and the time strip are in it too) runs from the TOP BAR's foot to the
		// window bottom; each pane's own margin then keeps it between the strips (PlaceTemporalPanes).
		private void ApplyPaneLayerMargin() =>
			// FULL-SCREEN (bolt-on): from the screen's top in full screen - the auto-hidden bar slides OVER the panes.
			TemporalPaneLayer.Margin = new Thickness(0, IsTopBarOverlaid ? 0 : TopChrome.SurfaceHeight, 0, 0);

		// ===== PANE HEADER TABS (the user's call, 2026-12-14, canvas "Pane picker tabs + hover legends", option C) =====
		// Each header spans its pane cell and centres its tab there itself (PaneHeader.xaml), so the tab NEVER MOVES - not
		// for a temporal pane opening, minimizing or covering it. This sets only the TOP: the top row hangs from the top bar
		// (its MEASURED height, or the screen top while full screen overlays the bar); Quad's bottom row hangs from its own
		// cell's top, the line between the rows. The elements are declared in XAML (PaneHeaderPane0...3). Compare with
		// radar's corner labels move under the tabs here too.
		private const double CompareLabelGap = 8;    // below the header
		private const double CompareLabelInset = 12; // in from the pane's left edge (or the left temporal pane's)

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
			// The left pane's edge, for the compare labels.
			var leftPane = ShownLeftPaneWidth;

			var headers = PaneHeaders;
			for (var i = 0; i < headers.Length; i++)
			{
				headers[i].Margin = new Thickness(0, layout.CellOf(i).Row == 0 ? top : 0, 0, 0);
			}

			// Compare with radar (two across): each corner label just under its pane's tab, clear of a pane and
			// its collapse tab, which stands out over the map at the same height.
			var labelTop = top + PaneHeaderPane0.ActualHeight + CompareLabelGap;
			CompareRadarPaneLabel.Margin = new Thickness(CompareLabelInset + (leftPane > 0 ? leftPane + TemporalPanes.TemporalPane.TabReach : 0), labelTop, 0, 0);
			CompareModelPaneLabel.Margin = new Thickness(CompareLabelInset, labelTop, 0, 0);

			// The top bar casts its shadow only where it OVERLAYS the map (full screen); docked, it just stops at the map.
			TopChrome.EdgeStyle = IsTopBarOverlaid ? BarEdgeStyle.CastShadow : BarEdgeStyle.None; // FULL-SCREEN (bolt-on)

			PlaceTemporalPanes();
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

		/// <summary>
		/// A temporal pane shows while its pane flag is set (MapViewModel; never past its mode).
		/// </summary>
		public Visibility PaneVisibility(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;

		// The map-tools tab: View's Map tools pick, held back while the PastCast loading screen is up (the panes are too,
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
