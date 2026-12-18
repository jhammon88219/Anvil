// THE CAPTION BAND: the top menu bar is the window's caption. This file declares the caption region, punches the
// passthrough holes the bar's controls (and the panes, headers and strip) need, and drives minimize / maximize / close
// from the bar's caption key.
using System;
using System.Collections.Generic;
using Anvil.Models;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Foundation;
using Windows.Graphics;

namespace Anvil.Controls.Windows
{
	public sealed partial class MainWindow
	{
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

		// Called once from the constructor, after InitializeComponent.
		private void InitCaption()
		{
			// Hand the caption band back to XAML wherever a pane notch sits in it (see the PANE NOTCHES vs
			// THE TITLE BAR block above). Hooked straight after InitializeComponent so the very first layout
			// pass registers the holes - otherwise the notch is dead until something else forces a relayout.
			PaneNotchLayer.LayoutUpdated += OnPaneNotchLayerLayoutUpdated;

			// Hide the system caption buttons - they moved to the bar (see the CAPTION BAND block below).
			AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Collapsed;
		}

		// The Atlas's site-hours clock PAUSES while the main window is minimized. Read the presenter state on
		// EVERY change rather than trusting one flag - SetMinimized is idempotent, so the extra calls are free.
		// The same read drives the bar's caption key (Maximize <-> Restore) and re-asserts the caption band.
		// Called once from the constructor, after it maximizes the window.
		private void FollowPresenterState()
		{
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
		}

		// LayoutUpdated rather than SizeChanged: a notch also MOVES without resizing (the window resizes,
		// the pane layout changes, a notch is hidden). It fires often, so the work is four transforms and an
		// equality check, and SetRegionRects is only called when the rects actually change.
		private void OnPaneNotchLayerLayoutUpdated(object? sender, object e)
		{
			UpdateCaptionBand();
			UpdateNotchInputRegions();
		}

		// ===== CAPTION BAND = THE TOP MENU BAR (2026-11-01) =====
		// The system minimize/maximize/close stay HIDDEN (TitleBarHeightOption.Collapsed, set in InitCaption): the top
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
			// FULL-SCREEN (bolt-on): no caption, the whole window passthrough. The Theme Tuner's Pick (Debug) borrows the
			// same layout so the menu bar's empty run reaches its pick layer (MainWindow.ThemeTuner.cs).
			if (_isFullScreen || _isThemeTunerPicking)
			{
				ApplyFullScreenRegions();
				return;
			}

			var height = (int)Math.Ceiling(TopChrome.SurfaceHeight * root.RasterizationScale);
			var bands = height > 0
				? new[] { new RectInt32(0, 0, AppWindow.Size.Width, height) }
				: Array.Empty<RectInt32>();

			var source = InputNonClientPointerSource.GetForWindowId(AppWindow.Id);
			// Null when no caption rects are set (after full screen or the Theme Tuner's Pick cleared them).
			if (SameRegions(source.GetRegionRects(NonClientRegionKind.Caption) ?? Array.Empty<RectInt32>(), bands))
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

		private void UpdateNotchInputRegions()
		{
			// FULL-SCREEN (bolt-on): never written mid presenter switch (the first attempt's crash) - re-written after it.
			// FULL-SCREEN (bolt-on): in full screen the whole window is ONE passthrough rect (UpdateCaptionBand) - no holes.
			// Theme Tuner Pick (Debug): the same, while UpdateCaptionBand holds full screen's layout for it.
			if (_isClosed || _isSwitchingPresenter || _isFullScreen || _isThemeTunerPicking)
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

			// HELD WHILE A PANE EDGE IS DRAGGED: every write made WinUI re-pick the cursor, and about half the time it
			// picked the arrow over the edge's two-way cursor (the cursor trace, 2026-12-10: ~80 flips in a 10 s drag
			// with writes, a handful without). A resize writes twice per step, so the writes wait for the release. A drag
			// that changed anything shows the resize preview, and the release collapses it (and saves the width), so the
			// release always runs a layout; _notchRegions is left stale here, so that layout writes the real rects. Cost:
			// mid-drag the click-through rects lag the pane's width - only where a pane reaches into the title-bar band,
			// and the drag holds the pointer anyway. The handful left is a WINUI BUG (microsoft-ui-xaml #11543: Windows App
			// SDK 2.x re-picks the cursor on layout passes, fine on 1.8). RECHECK on each Windows App SDK update - and if it
			// is fixed, this hold may be dropped too: docs/bugs.md U15.
			if (TemporalPanePastCast.IsEdgeHeld || TemporalPaneNowCast.IsEdgeHeld || TemporalPaneForeCast.IsEdgeHeld)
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
	}
}
