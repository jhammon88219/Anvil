using Microsoft.UI.Windowing;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Extensions.Logging;
using Anvil.Models;
using Anvil.Services;
using Anvil.Controls.Composites;
using Anvil.Controls.Primitives;   // BarEdgeStyle, for the bar's runtime edge swap
using Anvil.ViewModels;
using Anvil.Dialogs;
using System;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Collections.Generic;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Storage.Pickers;   // the basemap folder picker (Map settings tab)
using Windows.Graphics;
using Windows.UI.ViewManagement;
using Anvil.Diagnostics;
using Anvil.Windowing;

namespace Anvil
{
	public sealed partial class MainWindow : Window
	{
		public MapViewModel ViewModel { get; }

		/// <summary>DEV-ONLY site-sweep engine. Non-null only in Debug builds (see the ctor). Handed to the
		/// Settings window, whose Dev tab exists only in Debug.</summary>
		public SiteSweepViewModel? SweepVm { get; }

		/// <summary>DEV-ONLY load-time seeding run. Non-null only in Debug builds; handed to the Dev tab.</summary>
		public LoadTimeSeedingViewModel? SeedVm { get; }

		// NOTE: the floating console + selectors are GONE (2026-11-20, the user's call - canvas "Pane headers + L strip"): the
		// time module is the docked TIME STRIP, joined to the MAP-TOOLS RAIL as one L (both in the TEMPORAL PANES layer), and
		// each map pane wears a full-width HEADER (PANE HEADERS layer). The site picker is the top bar's Radar menu.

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
			var leftPane = ViewModel.IsPastPaneShown || ViewModel.IsNowPaneShown ? LeftPaneWidth : 0;
			var rightPane = ViewModel.IsForePaneShown ? TemporalPaneForeCast.Width : 0;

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
			var leftPane = ViewModel.IsPastPaneShown || ViewModel.IsNowPaneShown ? LeftPaneWidth : 0;
			var rightPane = ViewModel.IsForePaneShown ? TemporalPaneForeCast.Width : 0;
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
		// it is MINIMIZED to its keys (TemporalPane owns its Width - so the two can't disagree).
		private double LeftPaneWidth =>
			(ViewModel.IsPastPaneShown ? TemporalPanePastCast?.Width : TemporalPaneNowCast?.Width) ?? 388;

		// A pane minimized / restored changes its WIDTH: everything docked to it moves (strip ends, rail, headers, map frame).
		private void OnTemporalPaneSizeChanged(object sender, SizeChangedEventArgs e)
		{
			if (e.PreviousSize.Width == e.NewSize.Width) { return; }
			LayoutRadarStrip();
			PlacePaneHeaders();
			UpdateNotchInputRegions();
		}


		// ===== PANE MODE (top menu bar) =====
		// Greyed while the PastCast loading screen is up (Radar.AreControlsLocked) - Isolation too.
		public bool Free(bool locked) => !locked;
		public bool FreeAnd(bool can, bool locked) => can && !locked;

		// x:Bind can't compare against an enum literal, so the XAML passes the member's ordinal.
		public bool IsPaneLayout(PaneLayout layout, int ordinal) => (int)layout == ordinal;

		// Important: Re-assert all three items after the VM answers: a same or refused pick changes no property, so the one-way
		// IsChecked would leave the clicked item flipped.
		private void OnPaneModeClick(object sender, RoutedEventArgs e)
		{
			if (sender is FrameworkElement { Tag: string tag } && Enum.TryParse<PaneLayout>(tag, out var layout))
			{
				ViewModel.Radar.PaneLayout = layout;
			}
			var now = ViewModel.Radar.PaneLayout;
			PaneModeSingleItem.IsChecked = IsPaneLayout(now, 0);
			PaneModeDoubleItem.IsChecked = IsPaneLayout(now, 1);
			PaneModeQuadItem.IsChecked = IsPaneLayout(now, 2);
		}

		// -- SITE MENU -- the menu a map site key's chevron opens. Its items are DECLARED in MainWindow.xaml
		// (SiteMenu); RadarSiteMenu describes one open (labels, icons, enabled) and does what the items do.
		private readonly RadarSiteMenu _siteMenu;
		private RadarSiteMenuState? _siteMenuState; // the site the open menu is about

		// The point is in the native map host's DIPs, so it needs no conversion. Shown at MapSurface (the native host).
		private void OnRadarSiteMenuRequested(string id, double x, double y)
		{
			var state = _siteMenu.Describe(id);
			if (state is null)
			{
				return; // an unknown id does nothing
			}

			_siteMenuState = state;
			SiteMenuHeader.Text = state.Title;
			SiteMenuHeader.KeyboardAcceleratorTextOverride = state.Status;
			SiteMenuLoad.Text = state.LoadText;
			SiteMenuLoadIcon.Symbol = state.LoadSymbol;
			SiteMenuLoad.IsEnabled = state.CanLoad;
			SiteMenuLoad.KeyboardAcceleratorTextOverride = state.LoadReason;
			SiteMenuHome.Text = state.HomeText;
			SiteMenuFavorite.Text = state.FavoriteText;
			SiteMenuFavoriteIcon.Symbol = state.FavoriteSymbol;
			SiteMenu.ShowAt(MapSurface, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions
			{
				Position = new Windows.Foundation.Point(x, y),
				Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft,
			});
		}

		private void OnSiteMenuLoad(object sender, RoutedEventArgs e)
		{
			if (_siteMenuState is { } s) _siteMenu.Load(s.Row);
		}

		private void OnSiteMenuAtlas(object sender, RoutedEventArgs e)
		{
			if (_siteMenuState is { } s) _siteMenu.OpenInAtlas(s.Row);
		}

		private void OnSiteMenuHome(object sender, RoutedEventArgs e)
		{
			if (_siteMenuState is { } s) _siteMenu.ToggleHome(s.Row);
		}

		private void OnSiteMenuFavorite(object sender, RoutedEventArgs e)
		{
			if (_siteMenuState is { } s) _siteMenu.ToggleFavorite(s.Row);
		}

		// The temporal panes (and the map-tools rail in their layer) run from the TOP BAR's foot to the window bottom.
		private void ApplyPaneLayerMargin() =>
			// FULL-SCREEN (bolt-on): from the screen's top in full screen - the auto-hidden bar slides OVER the panes.
			TemporalPaneLayer.Margin = new Thickness(0, IsTopBarOverlaid ? 0 : TopChrome.SurfaceHeight, 0, 0);

		// ===== TOP MENU BAR (2026-11-01) =====
		// Its height moves the temporal panes' top, the top row of pane headers (they sit under it) and the caption band
		// (the bar IS the caption now).
		private void OnTopChromeSizeChanged(object sender, SizeChangedEventArgs e)
		{
			KeepHiddenTopBarHidden(); // FULL-SCREEN (bolt-on)
			ApplyPaneLayerMargin();
			PlacePaneHeaders();
			UpdateCaptionBand();
			UpdateNotchInputRegions();
		}

		// View menu -> the pane items (ToggleMenuFlyoutItem IsChecked is ONE-WAY to the VM's "open" tick; the item has
		// already flipped itself by Click, so it is re-asserted from the VM's answer - the bar keys' rule).
		private void OnViewPastPaneClick(object sender, RoutedEventArgs e) => TogglePaneFromMenu(TemporalMode.Past, ViewPastPaneItem);
		private void OnViewNowPaneClick(object sender, RoutedEventArgs e) => TogglePaneFromMenu(TemporalMode.Now, ViewNowPaneItem);
		private void OnViewForePaneClick(object sender, RoutedEventArgs e) => TogglePaneFromMenu(TemporalMode.Fore, ViewForePaneItem);

		private void TogglePaneFromMenu(TemporalMode mode, ToggleMenuFlyoutItem item)
		{
			ViewModel.TogglePane(mode);
			item.IsChecked = mode switch
			{
				TemporalMode.Past => ViewModel.IsPastPaneOpen,
				TemporalMode.Now => ViewModel.IsNowPaneOpen,
				_ => ViewModel.IsForePaneOpen,
			};
		}

		// Temporal Mode menu (Composites/TemporalModeMenu): every click there closes the flyout, like a menu.
		private void OnTemporalModeMenuActed(object? sender, EventArgs e) => TemporalModeFlyout.Hide();

		// View's pane items: the shortcut while enabled; while disabled, what to do first (a disabled item shows no
		// tooltip in WinUI, so the hint sits in the shortcut column where it is always visible).
		public string PastPaneAccel(bool canPick) => canPick ? "Ctrl+1" : "Turn on PastCast first";
		public string NowPaneAccel(bool canPick) => canPick ? "Ctrl+2" : "Turn on NowCast first";
		public string ForePaneAccel(bool canPick) => canPick ? "Ctrl+3" : "Turn on ForeCast first";


		// ===== PANE HEADERS - each across the top of its pane, BETWEEN the temporal panes (the user's call, 2026-11-20) =====
		// The top row sits under the top bar (its MEASURED height, or the screen top while full screen overlays the bar);
		// the bottom row on the crossing. Each bar FLOWS INTO the temporal panes (the strip's rule: left pane's edge or the
		// window's -> ForeCast pane's edge or the window's). Its content centres on the
		// PANE CELL's centre (Single = the window's, the scrubber's line) via ContentPadding, sliding only to stay on the
		// visible map. The elements are declared in XAML (PaneHeaderPane0...3); this sets their margins + padding. Compare with
		// radar's corner labels move under the headers here too.
		private const double CompareLabelGap = 8;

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
			var leftPane = ViewModel.IsPastPaneShown || ViewModel.IsNowPaneShown ? LeftPaneWidth : 0;
			var rightEdge = width - (ViewModel.IsForePaneShown ? TemporalPaneForeCast.Width : 0);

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
			CompareRadarPaneLabel.Margin = new Thickness(12 + leftPane, labelTop, 0, 0);
			CompareModelPaneLabel.Margin = new Thickness(12, labelTop, 0, 0);

			LayoutMapEdges();
		}

		// (AlignCentreSection is GONE, 2026-11-04: the console's top row it edge-aligned went when Inspect + rings/ruler moved
		// to the map-tools rail; the site picker is the console's TAB again, centred by layout alone. The tools strip's
		// AlignSideSections went with the strip.)

		// NOTE: DevVisibility is gone. It existed to collapse the dev bar key in Release; there is no dev key
		// any more - the dev tools are a tab of the Settings window, and SettingsWindow omits that tab from
		// its strip (and never constructs its body) in Release.

		// ===== Pane notches =====
		// The overlay grid in MainWindow.xaml has to line its cells up with the map's pane rects, so both
		// sides take the groove width from the same constant and the placement from PaneLayoutInfo.CellOf.
		// x:Bind functions rather than VM properties: this is view geometry, so it stays in the view and
		// Anvil.Core keeps no notion of grid cells.
		//
		// These four placement helpers are UNCHANGED from when this grid held the pane watermarks - the
		// notch sits in exactly the same cell the watermark did, just aligned to its top centre instead of
		// its top left.
		public GridLength PaneGutter => new(PaneLayoutInfo.GutterPx);

		public int PaneRow(PaneLayout layout, int index) => layout.CellOf(index).Row;
		public int PaneColumn(PaneLayout layout, int index) => layout.CellOf(index).Column;
		public int PaneRowSpan(PaneLayout layout, int index) => layout.CellOf(index).RowSpan;
		public int PaneColumnSpan(PaneLayout layout, int index) => layout.CellOf(index).ColumnSpan;

		/// <summary>
		/// A pane's selector shows while View -> Pane selectors is on, its pane is up, AND a radar site is selected
		/// (Now and Past alike) - or a ForeCast model draws (the selector's read-only model form needs no site).
		///
		/// <para>Important: NO SITE, NO SELECTOR (the user's call, 2026-11-04, alongside the console's same rule). It used to
		/// show from launch, DORMANT (dimmed, controls off - PaneNotchContent.IsDormant) as "yours once you pick a
		/// site"; now the map is bare until a site is picked, and the selector arrives with its loop.</para>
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
		/// plays over it - the tools tier's alignment keeps measuring it (see MainWindow.xaml at TimeModule). The argument is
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

		// ===== Pane notches vs the TITLE BAR =====
		// Important: THE TOP-ROW NOTCHES SIT INSIDE THE WINDOW'S CAPTION. This window sets
		// ExtendsContentIntoTitleBar = true (so the map runs edge to edge) and never calls SetTitleBar, so
		// WinUI applies a DEFAULT drag region across the whole top of the window. That band is NON-CLIENT:
		// the system takes its input for dragging and double-click-to-maximize, and XAML controls inside it
		// are only partly reachable. It is why a notch in the top band behaved as if its dropdown were
		// dead - the flyout opened (IsOpen true) but the clicks that should have driven it were being
		// swallowed by the caption - while the BOTTOM-row notches in a quad, which sit below the band,
		// worked perfectly. That asymmetry is what identified it.
		//
		// The fix is to punch interactive holes in the caption: every visible notch is registered as a
		// PASSTHROUGH non-client region, which hands its rect back to XAML. Everything around the notches
		// stays draggable, so the window still behaves like a window.
		//
		// Important: Rects are PHYSICAL pixels relative to the window, so they are scaled by RasterizationScale -
		// pass logical units and the holes land in the wrong place on any display that is not 100%.
		private RectInt32[] _notchRegions = Array.Empty<RectInt32>();

		// Important: SET ON Closed, AND EVERY NOTCH-REGION PATH MUST CHECK IT. A closing window still runs one or
		// more layout passes as its content tears down, so LayoutUpdated fires AFTER the native window is
		// gone - and every member this method touches (Content, AppWindow) is a projection over that dead
		// object, so touching one throws COMException "The WinUI Desktop Window object has already been
		// closed". Unsubscribing in Closed is not enough on its own: a pass already queued still lands.
		// (It never reproduced under VS Stop, which kills the process instead of closing the window.)
		private bool _isClosed;

		// LayoutUpdated rather than SizeChanged: a notch also MOVES without resizing (the window resizes,
		// the pane layout changes, a notch is hidden). It fires often, so the work is four transforms and an
		// equality check, and SetRegionRects is only called when the rects actually change.
		private void OnPaneNotchLayerLayoutUpdated(object? sender, object e)
		{
			UpdateCaptionBand();
			UpdateNotchInputRegions();
		}

		// ===== CAPTION BAND = THE TOP MENU BAR (2026-11-01) =====
		// The system minimize/maximize/close stay HIDDEN (TitleBarHeightOption.Collapsed, set in the ctor): the top
		// bar draws its own (Primitives/WindowCaptionKey, at its right end), and OnCaption* below drive the presenter.
		//
		// The window's caption - drag, double-click to maximize/restore, Alt+Space, snap - is declared EXPLICITLY
		// here as a Caption region: the top bar's whole surface (its View button and caption key are Passthrough
		// holes, UpdateNotchInputRegions). Collapsing the title bar is not trusted to leave a default in place, so
		// the band is re-asserted on every layout pass and size change (only written when the system's copy differs).
		// Important: TOP BAR HIDDEN = NO CAPTION BAND (accepted for now, the user's call): only the tab remains.
		private void UpdateCaptionBand()
		{
			// FULL-SCREEN (bolt-on): never written mid presenter switch (the first attempt's crash) - re-written after it.
			if (_isClosed || _isSwitchingPresenter || Content?.XamlRoot is not { } root)
			{
				return;
			}
			if (_isFullScreen)
			{
				ApplyFullScreenRegions(); // FULL-SCREEN (bolt-on): no caption, the whole window passthrough
				return;
			}

			var height = (int)Math.Ceiling(TopChrome.SurfaceHeight * root.RasterizationScale);
			var bands = height > 0
				? new[] { new RectInt32(0, 0, AppWindow.Size.Width, height) }
				: Array.Empty<RectInt32>();

			var source = InputNonClientPointerSource.GetForWindowId(AppWindow.Id);
			if (SameRegions(source.GetRegionRects(NonClientRegionKind.Caption), bands))
			{
				return;
			}

			if (bands.Length == 0)
			{
				source.ClearRegionRects(NonClientRegionKind.Caption);
			}
			else
			{
				source.SetRegionRects(NonClientRegionKind.Caption, bands);
			}
		}

		private void OnCaptionMinimize(object? sender, EventArgs e)
		{
			if (LeaveFullScreenForCaption(thenMinimize: true)) return; // FULL-SCREEN (bolt-on)
			(AppWindow.Presenter as OverlappedPresenter)?.Minimize();
		}

		private void OnCaptionMaximizeRestore(object? sender, EventArgs e)
		{
			if (LeaveFullScreenForCaption(thenMinimize: false)) return; // FULL-SCREEN (bolt-on)
			if (AppWindow.Presenter is not OverlappedPresenter presenter)
			{
				return;
			}

			if (presenter.State == OverlappedPresenterState.Maximized)
			{
				presenter.Restore();
			}
			else
			{
				presenter.Maximize();
			}
		}

		private void OnCaptionClose(object? sender, EventArgs e) => Close();

		// The menu bar's Atlas and Settings items: each closes its window if open, else opens it (Atlas on Radar sites).
		// -- ATLAS + SETTINGS MENUS: one item per page, Tag = the page index (MainWindow.xaml) --
		/// <summary>An item's tick: the window is open AND on this page.</summary>
		public bool IsWindowPage(bool isOpen, int selected, int page) => isOpen && selected == page;

		/// <summary>The Settings menu's Dev item + its rule: Debug builds only (the page doesn't exist in Release).</summary>
#if DEBUG
		public Visibility DevOnly => Visibility.Visible;
#else
		public Visibility DevOnly => Visibility.Collapsed;
#endif

		private void OnAtlasPageClick(object sender, RoutedEventArgs e)
		{
			if (sender is not ToggleMenuFlyoutItem item || !int.TryParse(item.Tag as string, out var page)) return;
			ViewModel.AtlasTabIndex = page;
			ViewModel.IsAtlasOpen = true;
			item.IsChecked = true; // RE-ASSERT: the page already showing changes no property (see the XAML)
		}

		private void OnSettingsPageClick(object sender, RoutedEventArgs e)
		{
			if (sender is not ToggleMenuFlyoutItem item || !int.TryParse(item.Tag as string, out var page)) return;
			ViewModel.OpenSettings((SettingsTab)page);
			item.IsChecked = true; // RE-ASSERT: the page already showing changes no property (see the XAML)
		}

		private void UpdateNotchInputRegions()
		{
			// FULL-SCREEN (bolt-on): never written mid presenter switch (the first attempt's crash) - re-written after it.
			// FULL-SCREEN (bolt-on): in full screen the whole window is ONE passthrough rect (UpdateCaptionBand) - no holes.
			if (_isClosed || _isSwitchingPresenter || _isFullScreen)
			{
				return;
			}

			if (Content?.XamlRoot is not { } root)
			{
				return;
			}

			var scale = root.RasterizationScale;

			// Keep clear of the caption buttons: a passthrough rect over them would break close/maximize.
			// The insets are already physical pixels.
			var captionLeft = AppWindow.TitleBar.LeftInset;
			var captionRight = AppWindow.Size.Width - AppWindow.TitleBar.RightInset;

			// The TOP BAR's controls sit IN the caption band (it is the bar), so they are the holes that matter now; the
			// tab, selectors and panes are listed too so nothing interactive can ever end up under a caption rect.
			var rects = new List<RectInt32>(PaneLayoutInfo.MaxPanes + 8);
			foreach (var notch in new FrameworkElement[]
				{ MenuBarMenus, PlaceSearchBox, CaptionKey, RadarStrip,
				  PaneHeaderPane0, PaneHeaderPane1, PaneHeaderPane2, PaneHeaderPane3,
				  TemporalPanePastCast, TemporalPaneNowCast, TemporalPaneForeCast })
			{
				// A hidden pane selector is invisible but laid out (IsNotchShown) - not hit-testable, so it is no hole either.
				if (notch.Visibility != Visibility.Visible || !notch.IsHitTestVisible || notch.ActualWidth <= 0 || notch.ActualHeight <= 0)
				{
					continue;
				}

				var origin = notch.TransformToVisual(null).TransformPoint(new Point(0, 0));
				var left = (int)Math.Floor(origin.X * scale);
				var right = (int)Math.Ceiling((origin.X + notch.ActualWidth) * scale);
				left = Math.Max(left, (int)captionLeft);
				right = Math.Min(right, (int)captionRight);
				if (right <= left)
				{
					continue;
				}

				rects.Add(new RectInt32(
					left,
					(int)Math.Floor(origin.Y * scale),
					right - left,
					(int)Math.Ceiling(notch.ActualHeight * scale)));
			}

			var next = rects.ToArray();
			if (SameRegions(_notchRegions, next))
			{
				return;
			}

			_notchRegions = next;
			var source = InputNonClientPointerSource.GetForWindowId(AppWindow.Id);
			if (next.Length == 0)
			{
				source.ClearRegionRects(NonClientRegionKind.Passthrough);
			}
			else
			{
				source.SetRegionRects(NonClientRegionKind.Passthrough, next);
			}
		}

		private static bool SameRegions(RectInt32[] a, RectInt32[] b)
		{
			if (a.Length != b.Length)
			{
				return false;
			}

			for (var i = 0; i < a.Length; i++)
			{
				if (a[i].X != b[i].X || a[i].Y != b[i].Y || a[i].Width != b[i].Width || a[i].Height != b[i].Height)
				{
					return false;
				}
			}

			return true;
		}

		// (The pane-layout key moved to MapControlsStrip as three 1/2/4 toggles.)

		// (The marker key's glyph + tooltip moved with it to MapControlsStrip.)
		// (The Location key's tooltip + click handler moved with the key to MapControlsStrip.)

		// (The Home key and the Atlas key's home/favorites flyout are gone: both became the tools tier's site
		// picker - MapControlsStrip. The Atlas key is a plain TwoWay latch now, with no handler.)

		// A temporal pane's body drew for the first time: the LAUNCH WINDOWS show the next restored pane on it.
		private void OnTemporalPaneShown(object? sender, EventArgs e)
		{
			ViewModel.OnTemporalPaneShown();
			if (sender is Controls.TemporalPanes.TemporalPane pane)
			{
				LaunchTiming.LogMoment(_logger, $"pane temporal.{pane.Mode} drawn");
			}
		}

		// (The Map tab's offline-folder Browse... - and its FolderPicker here - went with that tab, 2026-11-16: the same
		// choice lives on Settings -> Basemap, whose own pickers are BasemapPickers.)

		// Opens the site-sweep results pop-up (Save / Close). Raised by the dev window on run completion
		// or its Report button.
		private async void OnSweepReportRequested(object? sender, SweepReport report)
		{
			var dialog = new SweepReportDialog(report, WinRT.Interop.WindowNative.GetWindowHandle(this))
			{
				XamlRoot = Content.XamlRoot,
			};
			await dialog.ShowAsync();
		}

		// The map service: the mirrors the native map draws from (markers, outlooks, scope, model field, radar).
		private readonly IMapService _mapService;

		// The data layers whose on-disk caches the native map's layers read their files from (the NativeMap*.cs
		// partials turn a cache URL into a path under the service's CacheDirectory).
		private readonly ISpcOutlookService _spcOutlookService;
		private readonly ISpcWatchService _spcWatchService;
		private readonly IWarningService _warningService;
		private readonly IStormReportService _stormReportService;
		private readonly IDamageSurveyService _damageSurveyService;
		private readonly IStormCellService _stormCellService;
		private readonly IPastAlertService _pastAlertService;
		private readonly IMesoDiscussionService _discussionService;
		private readonly ITropicalService _tropicalService;
		private readonly IHrrrService _hrrrService;

		// Level II radar data layer (fetch + cache of .V06 volumes); radar engine V2 reads its volumes from the cache.
		private readonly ILevel2RadarService _radarService;

		// App settings (the offline basemap folder and file the native map opens, ...).
		private readonly ISettingsService _settingsService;

		// Hosts each app-wide panel in its own OS window (multi-monitor). MainWindow registers each window
		// with it after construction (below).
		private readonly WindowManager _windows;

		/// <summary>Serilog-backed log for this window (launch timing, pane draws, the native map's reports).</summary>
		private readonly ILogger<MainWindow> _logger;

		public MainWindow(
			MapViewModel viewModel,
			MapService mapService,
			ISpcOutlookService spcOutlookService,
			ISpcWatchService spcWatchService,
			IWarningService warningService,
			IStormReportService stormReportService,
			IDamageSurveyService damageSurveyService,
			IStormCellService stormCellService,
			IPastAlertService pastAlertService,
			IMesoDiscussionService discussionService,
			ITropicalService tropicalService,
			IHrrrService hrrrService,
			ILevel2RadarService radarService,
			ISettingsService settingsService,
			WindowManager windows,
			ILogger<MainWindow> logger,
			ISavedEventLibrary savedEventLibrary,
			RadarSiteMenu siteMenu)
		{
			// The DI container (App.ConfigureServices) built the whole graph and injected it here; this
			// window is just the composition ROOT that wires the view-coupled bits the container can't.
			// Important: ViewModel must be assigned BEFORE InitializeComponent - Maximize() below can make x:Bind
			// evaluate synchronously, and a null ViewModel then silently breaks every binding.
			ViewModel = viewModel;
			_mapService = mapService;
			_spcOutlookService = spcOutlookService;
			_spcWatchService = spcWatchService;
			_warningService = warningService;
			_stormReportService = stormReportService;
			_damageSurveyService = damageSurveyService;
			_stormCellService = stormCellService;
			_pastAlertService = pastAlertService;
			_discussionService = discussionService;
			_tropicalService = tropicalService;
			_hrrrService = hrrrService;
			_radarService = radarService;
			_settingsService = settingsService;
			_windows = windows;
			_logger = logger;

			// Start the dedicated radar diagnostics for this run: a per-launch JSONL event stream +
			// a derived markdown report under a package-local Diagnostics/ folder (kept ~6 months under a
			// size cap; see RadarDiagnostics). This is the primary tool for chasing intermittent radar issues.
			// RadarLevel2\Diagnostics - BESIDE the volume cache (RadarLevel2\Volumes = CacheDirectory), not inside it.
			Services.RadarDiagnostics.Init(Services.Level2RadarService.DiagnosticsDirectory);

#if DEBUG
			// DEV-ONLY automated site sweep. Constructed only in Debug; the Settings window's Dev tab, which is
			// the only thing that reaches it, is omitted from the tab strip in Release. (The engine TYPE lives
			// in Anvil.Core and ships with it, but is never constructed here in Release.)
			SweepVm = new SiteSweepViewModel(ViewModel.Radar);

			// DEV-ONLY load-time seeding run: every built-in event x window x cold/warm into the (Debug-only) load-time log.
			SeedVm = new LoadTimeSeedingViewModel(ViewModel.Radar, savedEventLibrary, _radarService, _mapService, ViewModel.LoadTimes);
#endif

			// A map site key's chevron -> its WinUI menu (SiteMenu, declared in MainWindow.xaml), under the key.
			_siteMenu = siteMenu;

			ExtendsContentIntoTitleBar = true;
			InitializeComponent();

			// The theme's BASE palette, applied to the whole XAML tree. This one line is what makes WinUI's
			// several hundred system brushes (text ranks, card strokes, focus rects, every stock control)
			// resolve to the same light/dark ground the theme's own surfaces in Controls/Styles.xaml are
			// authored against. Set straight after InitializeComponent, before the first render, so nothing
			// paints on the other palette first. A panel window that is ALREADY open needs the change pushed
			// to it (ApplyAppTheme); one opened later copies this window's ActualTheme itself.
			// The theme applied is the DRAWN one: with Theme on System it follows Windows, so Windows' light or dark is
			// read first, and every later change flips it live (MainWindow.Theme.cs).
			StartFollowingWindowsTheme();
			ApplyAppTheme();

			// The identity can change at runtime, and the WinUI half of it lives out here: Core raises the
			// property, the view turns it into a palette. (The map half is pushed by the view model itself,
			// as one ApplyThemeAsync command.)
			ViewModel.PropertyChanged += (_, e) =>
			{
				if (e.PropertyName == nameof(MapViewModel.SelectedTheme)) ApplyAppTheme();
				// A temporal pane showing / hiding moves the strip's ends, the tab's room and the headers' visible part.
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


			// Hand the caption band back to XAML wherever a pane notch sits in it (see the PANE NOTCHES vs
			// THE TITLE BAR block above). Hooked straight after InitializeComponent so the very first layout
			// pass registers the holes - otherwise the notch is dead until something else forces a relayout.
			PaneNotchLayer.LayoutUpdated += OnPaneNotchLayerLayoutUpdated;

			// FULL-SCREEN (bolt-on): F11 / Esc / the map's forwarded keys / the probe timer (MainWindow.FullScreen.cs).
			InitFullScreen();

			// NATIVE-MAP (bolt-on): the dev map-engine switch's hand-over (MainWindow.NativeMap.cs).
			InitNativeMap();

			// Hide the system caption buttons - they moved to the bar (see the CAPTION BAND block above).
			AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Collapsed;

			// App-wide windows: every panel that isn't the radar console or a temporal pane lives in its own native OS
			// window (multi-monitor). The manager watches the coordinator VM's open flags and opens/closes a window
			// to match; content is a fresh section instance bound to this same VM, rendered headerless (the
			// window caption is the chrome). Each flag is INDEPENDENT - any combination may be open at once.
			// The time strip is deliberately NOT here.
			// Important: The panels' usable band ends at the WINDOW BOTTOM: the bottom chrome is gone (2026-11-04) - the map tools
			// are the left rail - so nothing opaque sits across the window's foot any more.
			_windows.Initialize(this, ViewModel,
				availableBottom: () => ((FrameworkElement)Content).ActualHeight,
				monitorMode: () => ViewModel.MonitorMode);
			_windows.WindowShown += (_, id) => LaunchTiming.LogMoment(_logger, $"window {id} drawn");
			// LAUNCH TIMING: the home radar's first frame, once (later frames are ordinary use).
			EventHandler? onFirstFrame = null;
			onFirstFrame = (_, _) =>
			{
				ViewModel.Radar.FirstFrameShown -= onFirstFrame;
				LaunchTiming.LogMoment(_logger, "home radar first frame");
			};
			ViewModel.Radar.FirstFrameShown += onFirstFrame;
			// ONE settings window with a tab strip - it absorbed the former App Settings, Map Controls and Dev
			// Tools windows, which is why the bar's right cluster is down to Panes / Atlas / Settings.
			// Important: Every panel's size AND spot come from its anchor (WindowManager's PLACEMENT block) - there
			// are no per-window sizes, and nothing sizes to its content any more.
			// The dev VMs are handed over unconditionally; they are null in Release, where SettingsWindow
			// omits the dev tab from its strip and never constructs its body.
			_windows.Register(
				id: "settings",
				isOpen: () => ViewModel.IsSettingsWindowOpen,
				close: () => ViewModel.IsSettingsWindowOpen = false,
				buildContent: () =>
				{
					var settings = new Controls.Windows.SettingsWindow
					{
						ViewModel = ViewModel,
						SweepVm = SweepVm,
						SeedVm = SeedVm,
					};
					// Wired per-instance (the window's content is rebuilt each time it opens) so a finished
					// dev run still pops its results dialog.
					settings.SweepReportRequested += OnSweepReportRequested;
					return settings;
				},
				title: "Settings", anchor: WindowAnchor.Center,
				customChrome: true);
			_windows.Register(
				id: "sites",
				isOpen: () => ViewModel.IsAtlasOpen,
				close: () => ViewModel.IsAtlasOpen = false,
				buildContent: () => new Controls.Windows.AtlasWindow { ViewModel = ViewModel },
				title: "Anvil Atlas", anchor: WindowAnchor.Center,
				customChrome: true);
			// (The three temporal panes are NOT windows any more: they are overlays declared in MainWindow.xaml's
			// TEMPORAL PANES block, shown by their pane flags. Only their first-draw signal is wired here.)
			TemporalPanePastCast.Shown += OnTemporalPaneShown;
			TemporalPaneNowCast.Shown += OnTemporalPaneShown;
			TemporalPaneForeCast.Shown += OnTemporalPaneShown;
			TemporalPanePastCast.SizeChanged += OnTemporalPaneSizeChanged;
			TemporalPaneNowCast.SizeChanged += OnTemporalPaneSizeChanged;
			TemporalPaneForeCast.SizeChanged += OnTemporalPaneSizeChanged;
			// SPC's forecast discussion, opened from either outlook section's "Discussion." button (one window:
			// Past excludes Fore, so it reads whichever outlook mode runs). Center, like Settings and the Atlas.
			_windows.Register(
				id: "outlookDiscussion",
				isOpen: () => ViewModel.IsOutlookDiscussionOpen,
				close: () => ViewModel.IsOutlookDiscussionOpen = false,
				buildContent: () => new Controls.Windows.OutlookDiscussionWindow { ViewModel = ViewModel },
				title: "Outlook Discussion", anchor: WindowAnchor.Center,
				customChrome: true);
			// SPC MDs + WPC MPDs to read, opened from the Now/Past "Mesoscale discussions" section or a click on a
			// discussion's area on the map (Discussions.ReaderRequested). Center, like the Outlook Discussion.
			_windows.Register(
				id: "mesoDiscussion",
				isOpen: () => ViewModel.IsMesoDiscussionOpen,
				close: () => ViewModel.IsMesoDiscussionOpen = false,
				buildContent: () => new Controls.Windows.MesoDiscussionWindow { ViewModel = ViewModel },
				title: "Mesoscale Discussions", anchor: WindowAnchor.Center,
				customChrome: true);
			// (The dev tools no longer register a window of their own - they are the Settings window's
			// Debug-only Dev tab, registered above with everything else.)

			// Start maximized.
			(AppWindow.Presenter as OverlappedPresenter)?.Maximize();

			// The Atlas's site-hours clock PAUSES while the main window is minimized. Read the presenter state on
			// EVERY change rather than trusting one flag - SetMinimized is idempotent, so the extra calls are free.
			// The same read drives the bar's caption key (Maximize <-> Restore) and re-asserts the caption band.
			AppWindow.Changed += (_, args) =>
			{
				if (_isClosed) return;
				// FULL-SCREEN (bolt-on): the chrome follows a presenter change on a FRESH turn, never inside this callback.
				if (args.DidPresenterChange) DispatcherQueue.TryEnqueue(AfterPresenterSwitch);
				var state = (AppWindow.Presenter as OverlappedPresenter)?.State;
				ViewModel.SiteUsage.SetMinimized(state == OverlappedPresenterState.Minimized);
				CaptionKey.IsMaximized = state == OverlappedPresenterState.Maximized;
				UpdateCaptionBand();
			};
			CaptionKey.IsMaximized =
				(AppWindow.Presenter as OverlappedPresenter)?.State == OverlappedPresenterState.Maximized;

			// Start the SPC outlook + watch background refresh loops (each owned by its own subsystem VM):
			// the app stays usable offline from the existing cache while fresh data downloads, then
			// keeps refreshing on a timer so a long-running session doesn't sit on stale data.
			// The live-update source FIRST, so the feeds' first cycles can already find it connected (Settings -> Live Data).
			ViewModel.LiveFeed.Start();
			ViewModel.Outlook.StartBackgroundRefresh();
			ViewModel.Watches.StartBackgroundRefresh();
			ViewModel.Warnings.StartBackgroundRefresh();
			ViewModel.StormReports.StartBackgroundRefresh();
			ViewModel.StormCells.StartBackgroundRefresh();
			ViewModel.Discussions.StartBackgroundRefresh();
			ViewModel.Tropical.StartBackgroundRefresh();
			ViewModel.ShortRange.StartBackgroundRefresh();

			// Write a final flush + report on close so the run's last events aren't lost between
			// the ~2 s background flushes. Also latch _isClosed and drop the layout hook FIRST - the
			// teardown still runs layout passes, and the notch-region work touches the native window
			// (see _isClosed).
			Closed += (_, _) =>
			{
				_isClosed = true;
				PaneNotchLayer.LayoutUpdated -= OnPaneNotchLayerLayoutUpdated;

				// Stop every app-lifetime background loop BEFORE the flush. They resume on this window's
				// DispatcherQueue and end in property notifications / map pushes, so one still ticking after
				// this point is notifying a XAML tree that is being destroyed. See MapViewModel.Shutdown.
				ViewModel.Shutdown();

				Services.RadarDiagnostics.FlushAll();
			};

			LaunchTiming.Mark("main window");
		}

		// The WinUI half of a theme change: the palette every system brush resolves against, pushed to this
		// window's tree and to any panel window already open. (The map's own colours come from the NativeMaps
		// theme the view model hands the native view.)
		private void ApplyAppTheme()
		{
			var theme = ViewModel.SelectedTheme;

			if (Content is FrameworkElement themeRoot)
			{
				themeRoot.RequestedTheme = theme.Base == ThemeBase.Dark ? ElementTheme.Dark : ElementTheme.Light;
			}

			// Important: A panel window is its own top-level XAML tree and takes its palette once, when it opens -
			// nothing propagates a later change, so open ones have to be told.
			_windows.ApplyOwnerTheme();
		}
	}
}
