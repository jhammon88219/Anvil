// THE WINDOW'S LAYOUT CODE: where the time strip, the map-tools tab, the map frame, the pane headers and the temporal
// panes' layer sit, and the x:Bind helpers MainWindow.xaml's layout binds to. Code because each reads the window's width
// and which panes show; the elements themselves are declared in MainWindow.xaml.
using System;
using Anvil.Controls.Composites;
using Anvil.Controls.Primitives;
using Anvil.Models;
using Anvil.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Anvil
{
	public sealed partial class MainWindow
	{
		// Called once from the constructor, after InitializeComponent: every change that moves the strip, the tools tab,
		// the map frame or the pane headers re-lays them.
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

			// THE TIME STRIP + TOOLS TAB (LayoutRadarStrip): the window's width, the strip showing / hiding, the tab showing /
			// hiding and the hatch's depth.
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
			// The headers showing / hiding (one rule for all four, IsNotchShown) moves the map frame's top.
			PaneHeaderPane0.RegisterPropertyChangedCallback(UIElement.IsHitTestVisibleProperty, (_, _) => LayoutRadarStrip());

			// A pane minimized / restored changes its width (OnTemporalPaneSizeChanged).
			TemporalPanePastCast.SizeChanged += OnTemporalPaneSizeChanged;
			TemporalPaneNowCast.SizeChanged += OnTemporalPaneSizeChanged;
			TemporalPaneForeCast.SizeChanged += OnTemporalPaneSizeChanged;
		}

		// ===== THE TIME STRIP + THE MAP-TOOLS TAB (one raised block) =====
		// The strip runs from the left temporal pane's edge (or the window's) to the ForeCast pane's edge (or the window's);
		// its content's SCRUBBER stays on the WINDOW's midpoint. A side whose block (RadarControls.LeftNeed / RightNeed)
		// doesn't fit between the scrubber and that side's pane runs to the window edge instead, and THAT pane stops on the
		// strip's top (nothing is ever covered). The tools TAB stands on the strip's top (or the window bottom while the
		// strip is hidden), centred on the window's midpoint, never wider than the room between the temporal panes. CODE,
		// because it reads the window width and which panes show; called on the
		// layer's size, the strip's visibility, the panes' shown flags and the time module's first layout.
		private void LayoutRadarStrip()
		{
			var width = TemporalPaneLayer.ActualWidth;
			if (width <= 0)
			{
				return;
			}

			var stripShown = RadarStrip.Visibility == Visibility.Visible;
			var stripHeight = RadarStrip.Height;
			var leftPane = ShownLeftPaneWidth;
			var rightPane = ShownRightPaneWidth;

			// Room each side of the scrubber (which sits on the window's midpoint) before that side's pane.
			var half = RadarControls.ScrubberWidthPx / 2;
			var leftFits = width / 2 - half - leftPane >= RadarControls.LeftNeed;
			var rightNeed = TimeModule.RightNeed; // 0 before the module's first layout: assume it fits until measured
			var rightFits = rightNeed <= 0 || width / 2 - half - rightPane >= rightNeed;
			var stripLeft = leftFits ? leftPane : 0;
			var stripRight = rightFits ? rightPane : 0;

			// The strip's face spans its ends (its map-side effect is the MAP FRAME's - LayoutMapEdges).
			RadarStripSurface.Margin = new Thickness(stripLeft, 0, stripRight, 0);
			var insets = new Thickness(stripLeft, 0, stripRight, 0);
			TimeModule.SideInsets = insets;
			ModelConsole.SideInsets = insets;

			// The tools tab: standing ON the strip (or the window bottom), centred on the window's midpoint by its own
			// alignment. MaxWidth = twice the room from the midpoint to the NEARER pane, so it stays centred and clear of
			// both panes; a row wider than that is clipped at the ends rather than wrapped.
			MapToolsTab.Margin = new Thickness(0, 0, 0, stripShown ? stripHeight : 0);
			MapToolsTab.MaxWidth = Math.Max(0, 2 * Math.Min(width / 2 - leftPane, width / 2 - rightPane));

			// A side the strip had to run under: that side's pane stops on the strip's top.
			var leftPaneBottom = stripShown && !leftFits ? stripHeight : 0;
			TemporalPanePastCast.Margin = new Thickness(0, 0, 0, leftPaneBottom);
			TemporalPaneNowCast.Margin = new Thickness(0, 0, 0, leftPaneBottom);
			TemporalPaneForeCast.Margin = new Thickness(0, 0, 0, stripShown && !rightFits ? stripHeight : 0);

			LayoutMapEdges();
		}

		// ===== THE MAP FRAME (2026-11-20): the edge effect traced once round each map OPENING, turning at its corners =====
		// The opening = the map you can see: right of a left pane, left of the ForeCast pane, under the pane
		// headers (or the top bar), over the time strip. Each side says what is beyond it - RAISED chrome (header,
		// strip), GROUND chrome (a temporal pane, the top bar) or the WINDOW's edge (no effect). Quad with headers shown
		// has TWO openings, split by the bottom row's headers on the crossing. Called from LayoutRadarStrip and
		// PlacePaneHeaders, which between them see every change that moves an edge.
		private void LayoutMapEdges()
		{
			var width = PaneNotchLayer.ActualWidth;
			var height = PaneNotchLayer.ActualHeight;
			if (width <= 0 || height <= 0)
			{
				return;
			}

			// The top bar draws its own shadow only where it OVERLAYS the map (full screen); otherwise the frame owns that edge.
			TopChrome.EdgeStyle = IsTopBarOverlaid ? BarEdgeStyle.CastShadow : BarEdgeStyle.None; // FULL-SCREEN (bolt-on)

			var headersShown = ArePaneHeadersShown;
			var stripShown = RadarStrip.Visibility == Visibility.Visible;
			var leftPane = ShownLeftPaneWidth;
			var rightPane = ShownRightPaneWidth;
			var barBottom = IsTopBarOverlaid ? 0 : TopChrome.SurfaceHeight;

			// The tools tab stands over the strip's top edge; the frame runs straight under it (no notch round the tab).
			var left = leftPane;
			var right = width - rightPane;
			var bottom = height - (stripShown ? RadarStrip.Height : 0);
			var leftSide = leftPane > 0 ? MapEdgeSide.Ground : MapEdgeSide.None;
			var rightSide = rightPane > 0 ? MapEdgeSide.Ground : MapEdgeSide.None;
			var bottomSide = stripShown ? MapEdgeSide.Raised : MapEdgeSide.None;
			// Under the headers: raised. No headers: the top bar's foot (ground) - or, full screen, the screen's top (none).
			var top = barBottom + TopPaneHeaderHeight();
			var topSide = headersShown ? MapEdgeSide.Raised : IsTopBarOverlaid ? MapEdgeSide.None : MapEdgeSide.Ground;

			var quadSplit = headersShown && ViewModel.Radar.PaneLayout == PaneLayout.Quad;
			if (!quadSplit)
			{
				PlaceMapEdgeFrame(MapEdgeFrameUpper, left, top, right, bottom, topSide, leftSide, rightSide, bottomSide);
				MapEdgeFrameLower.Visibility = Visibility.Collapsed;
				return;
			}

			// QUAD: the bottom row's headers sit on the crossing (grid row 2 starts after the groove) and split the map.
			var rowTwoTop = (height - PaneLayoutInfo.GutterPx) / 2 + PaneLayoutInfo.GutterPx;
			var rowTwoHeader = Math.Max(PaneHeaderPane0.ActualHeight, PaneHeaderPane1.ActualHeight);
			PlaceMapEdgeFrame(MapEdgeFrameUpper, left, top, right, rowTwoTop, topSide, leftSide, rightSide, MapEdgeSide.Raised);
			PlaceMapEdgeFrame(MapEdgeFrameLower, left, rowTwoTop + rowTwoHeader, right, bottom, MapEdgeSide.Raised, leftSide, rightSide, bottomSide);
			MapEdgeFrameLower.Visibility = Visibility.Visible;
		}

		private static void PlaceMapEdgeFrame(MapEdgeFrame frame, double left, double top, double right, double bottom,
			MapEdgeSide topSide, MapEdgeSide leftSide, MapEdgeSide rightSide, MapEdgeSide bottomSide)
		{
			frame.HorizontalAlignment = HorizontalAlignment.Left;
			frame.VerticalAlignment = VerticalAlignment.Top;
			frame.Margin = new Thickness(left, top, 0, 0);
			frame.Width = Math.Max(0, right - left);
			frame.Height = Math.Max(0, bottom - top);
			frame.SetSides(topSide, leftSide, rightSide, bottomSide);
		}

		// The time module's transport block got its width (RightNeed is 0 until then).
		private void OnTimeModuleSizeChanged(object sender, SizeChangedEventArgs e) => LayoutRadarStrip();

		// The LEFT pane's width, read off the pane that shows (Past excludes Now): Styles.xaml TemporalPaneWidth, or 40 while
		// it is MINIMIZED to its keys (TemporalPane owns its Width - so the two can't disagree). Before the panes exist it
		// falls back to the same TemporalPaneWidth resource.
		private double LeftPaneWidth =>
			(ViewModel.IsPastPaneShown ? TemporalPanePastCast?.Width : TemporalPaneNowCast?.Width)
			?? (double)Application.Current.Resources["TemporalPaneWidth"];

		// How far each temporal pane reaches in from its window edge: its width while it shows, else 0. The strip, the map
		// frame and the pane headers all dock to these.
		private double ShownLeftPaneWidth => ViewModel.IsPastPaneShown || ViewModel.IsNowPaneShown ? LeftPaneWidth : 0;
		private double ShownRightPaneWidth => ViewModel.IsForePaneShown ? TemporalPaneForeCast.Width : 0;

		// A pane minimized / restored changes its WIDTH: everything docked to it moves (strip ends, tools tab, headers, map frame).
		private void OnTemporalPaneSizeChanged(object sender, SizeChangedEventArgs e)
		{
			if (e.PreviousSize.Width == e.NewSize.Width) { return; }
			// Drag smoothness hunt (2026-12-10, temporary): each docking step's cost while a pane's edge is dragged.
			var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
			LayoutRadarStrip();
			var t1 = System.Diagnostics.Stopwatch.GetTimestamp();
			PlacePaneHeaders();
			var t2 = System.Diagnostics.Stopwatch.GetTimestamp();
			UpdateNotchInputRegions();
			var t3 = System.Diagnostics.Stopwatch.GetTimestamp();
			Anvil.Services.RadarDiagnostics.Log("ui", "pane.dock",
				("stripMs", Math.Round(System.Diagnostics.Stopwatch.GetElapsedTime(t0, t1).TotalMilliseconds, 2)),
				("headersMs", Math.Round(System.Diagnostics.Stopwatch.GetElapsedTime(t1, t2).TotalMilliseconds, 2)),
				("inputRegionsMs", Math.Round(System.Diagnostics.Stopwatch.GetElapsedTime(t2, t3).TotalMilliseconds, 2)));
		}

		// The temporal panes (and the map-tools tab in their layer) run from the TOP BAR's foot to the window bottom.
		private void ApplyPaneLayerMargin() =>
			// FULL-SCREEN (bolt-on): from the screen's top in full screen - the auto-hidden bar slides OVER the panes.
			TemporalPaneLayer.Margin = new Thickness(0, IsTopBarOverlaid ? 0 : TopChrome.SurfaceHeight, 0, 0);

		// ===== PANE HEADERS - each across the top of its pane, BETWEEN the temporal panes (the user's call, 2026-11-20) =====
		// The top row sits under the top bar (its MEASURED height, or the screen top while full screen overlays the bar);
		// the bottom row on the crossing. Each bar FLOWS INTO the temporal panes (the strip's rule: left pane's edge or the
		// window's -> ForeCast pane's edge or the window's). Its content centres on the
		// PANE CELL's centre (Single = the window's, the scrubber's line) via ContentPadding, sliding only to stay on the
		// visible map. The elements are declared in XAML (PaneHeaderPane0...3); this sets their margins + padding. Compare with
		// radar's corner labels move under the headers here too.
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

		// A header's row changed size: re-centre it (its width) and re-trace the map frame under the top row (its height).
		private void OnPaneHeaderRowSizeChanged(object? sender, EventArgs e)
		{
			PlacePaneHeaders();
			LayoutRadarStrip();
		}

		private PaneHeader[] PaneHeaders => new[] { PaneHeaderPane0, PaneHeaderPane1, PaneHeaderPane2, PaneHeaderPane3 };

		// The headers show (one rule for all four - IsNotchShown, bound in XAML).
		private bool ArePaneHeadersShown => PaneHeaderPane0.IsHitTestVisible;

		/// <summary>The TOP row's header height while the headers show (the tallest top-row one), else 0 - where the map frame's
		/// top side runs (LayoutMapEdges).</summary>
		private double TopPaneHeaderHeight()
		{
			if (!ArePaneHeadersShown)
			{
				return 0;
			}
			var layout = ViewModel.Radar.PaneLayout;
			var height = 0.0;
			var headers = PaneHeaders;
			for (var i = 0; i < headers.Length; i++)
			{
				if (headers[i].Visibility == Visibility.Visible && layout.CellOf(i).Row == 0)
				{
					height = Math.Max(height, headers[i].ActualHeight);
				}
			}
			return height;
		}

		private void PlacePaneHeaders()
		{
			var width = PaneNotchLayer.ActualWidth;
			if (width <= 0)
			{
				return;
			}

			var layout = ViewModel.Radar.PaneLayout;
			var top = IsTopBarOverlaid ? 0 : TopChrome.SurfaceHeight; // FULL-SCREEN (bolt-on): bar overlaid
			// The bars FLOW INTO the temporal panes (the strip's rule): from the left pane's edge (or 0) to the ForeCast
			// pane's edge (or the window's).
			var leftPane = ShownLeftPaneWidth;
			var rightEdge = width - ShownRightPaneWidth;

			var headers = PaneHeaders;
			var columnWidth = (width - PaneLayoutInfo.GutterPx) / 2;
			for (var i = 0; i < headers.Length; i++)
			{
				var cell = layout.CellOf(i);
				// The cell's x run in the [*, gutter, *] grid (a span of 3 = the whole width).
				var cellLeft = cell.Column == 0 ? 0 : columnWidth + PaneLayoutInfo.GutterPx;
				var cellRight = cell.ColumnSpan == 3 || cell.Column == 2 ? width : columnWidth;
				var barLeft = Math.Max(cellLeft, leftPane);
				var barRight = Math.Min(cellRight, rightEdge);
				headers[i].Margin = new Thickness(barLeft - cellLeft, cell.Row == 0 ? top : 0, cellRight - barRight, 0);

				// CENTRE on the cell's centre (Single = the window's, the scrubber's line); slide only as far as needed to
				// keep the row on the map you can see (clear of a pane).
				var seenLeft = barLeft;
				var row = headers[i].RowWidth;
				var centre = (cellLeft + cellRight) / 2;
				if (row > 0 && row <= barRight - seenLeft)
				{
					centre = Math.Clamp(centre, seenLeft + row / 2, barRight - row / 2);
				}
				else if (row > 0)
				{
					centre = (seenLeft + barRight) / 2; // doesn't fit at all: the middle of what's seen
				}
				var skew = 2 * (centre - (barLeft + barRight) / 2); // + = pad left, - = pad right
				headers[i].ContentPadding = new Thickness(Math.Max(0, skew), 0, Math.Max(0, -skew), 0);
			}

			// Compare with radar (two across): each corner label just under its pane's header, clear of a pane.
			var labelTop = top + PaneHeaderPane0.ActualHeight + CompareLabelGap;
			CompareRadarPaneLabel.Margin = new Thickness(CompareLabelInset + leftPane, labelTop, 0, 0);
			CompareModelPaneLabel.Margin = new Thickness(CompareLabelInset, labelTop, 0, 0);

			LayoutMapEdges();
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
