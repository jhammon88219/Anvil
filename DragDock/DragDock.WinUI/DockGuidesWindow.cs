using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Foundation;
using Windows.Graphics;

namespace DragDock.WinUI
{
	/// <summary>
	/// The one borderless window the dock guides (<see cref="DockGuidesLayer"/>) are drawn in during a drag. It lies over the whole
	/// docking area but is cut to the shape of the guides that show, so everything between them stays visible.
	/// <see cref="DockGuides"/> makes it once, and then only shows and hides it.
	/// </summary>
	/// <remarks>
	/// <para>
	/// WHY A WINDOW: a guide has to sit ABOVE the floating window being dragged, which is right under the pointer when
	/// it reaches the guide. Anything drawn inside the main window would be covered by it (Visual Studio draws its guides
	/// in windows of their own for the same reason).
	/// </para>
	/// <para>
	/// WHY ONLY ONE (2026-12-24): each guide used to have its own window. Nine took half a second to make, and over six with the
	/// debugger attached, which froze the app at start whenever a section had been left floating.
	/// </para>
	/// <para>
	/// OWNED BY THE MAIN WINDOW, never by a floating one: Windows destroys owned windows with their owner, and a floating
	/// window hides the moment its item docks, taking the windows it owns with it. Raised to the top of the owner's windows when it
	/// shows, without taking focus (that would end Windows' own title-bar move).
	/// </para>
	/// <para>
	/// Important: SHOWN ONCE WITH Activate, OFF SCREEN, when made: a WinUI window's content first loads on its first
	/// Activate, and activating it mid-drag would steal the drag. After that it only shows without activating.
	/// </para>
	/// </remarks>
	internal sealed class DockGuidesWindow
	{
		private const int OffScreen = -32000;
		// The corner radius of DockGuide.xaml's ring, logical px.
		private const double Corner = 8;

		private readonly Window _window;
		private readonly DockGuidesLayer _layer;
		private readonly IntPtr _hwnd;
		private bool _shown;
		private RectInt32 _area;
		private double _scale;
		private List<DockGuidePlace> _guides = new();
		private int? _lit;

		internal DockGuidesWindow(Window owner)
		{
			// The window shell has to be made in code (a Window cannot be declared inside another window's XAML); what it
			// shows is declared in DockGuidesLayer.xaml.
			_layer = new DockGuidesLayer();
			if (owner.Content is FrameworkElement ownerRoot) _layer.RequestedTheme = ownerRoot.ActualTheme;
			_window = new Window { Title = "Dock guides", Content = _layer };
			_hwnd = WinRT.Interop.WindowNative.GetWindowHandle(_window);

			var appWindow = _window.AppWindow;
			appWindow.IsShownInSwitchers = false;
			if (appWindow.Presenter is OverlappedPresenter presenter)
			{
				presenter.IsMinimizable = false;
				presenter.IsMaximizable = false;
				presenter.IsResizable = false;
				presenter.IsAlwaysOnTop = false;
				presenter.SetBorderAndTitleBar(false, false);
			}
			NativeMethods.SetOwner(_hwnd, WinRT.Interop.WindowNative.GetWindowHandle(owner));
			NativeMethods.RemoveFrame(_hwnd); // or a hidden frame shifts the guides off their spots

			appWindow.MoveAndResize(new RectInt32(OffScreen, OffScreen, 44, 44));
			_window.Activate();
			appWindow.Hide();
		}

		/// <summary>Shows these guides, one of them lit or none, above the owner's windows.</summary>
		/// <param name="area">The docking area on the screen, physical px. The guides' places are inside it.</param>
		internal void Show(RectInt32 area, double scale, List<DockGuidePlace> guides, int? lit)
		{
			// Called every frame of a drag, so nothing is done again that has not changed.
			if (!area.Equals(_area)) _window.AppWindow.MoveAndResize(area);
			if (scale != _scale || !guides.SequenceEqual(_guides))
			{
				for (int i = 0; i < DockGuides.Count; i++) _layer.Remove(i);
				foreach (var guide in guides) _layer.Place(guide.Index, guide.Middle);
				NativeMethods.CutToSquares(_hwnd, guides.Select(g => SquareOf(g, scale)), (int)Math.Round(Corner * scale));
			}
			if (lit != _lit)
			{
				if (_lit is { } before) _layer.SetLit(before, false);
				if (lit is { } now) _layer.SetLit(now, true);
			}
			_area = area;
			_scale = scale;
			_guides = guides;
			_lit = lit;

			if (!_shown)
			{
				_window.AppWindow.Show(false);
				_shown = true;
			}
			NativeMethods.BringToTopNoActivate(_hwnd);
		}

		private static RectInt32 SquareOf(DockGuidePlace guide, double scale)
		{
			var size = (int)Math.Round(DockGuide.Size * scale);
			return new RectInt32(
				(int)Math.Round((guide.Middle.X - DockGuide.Size / 2) * scale),
				(int)Math.Round((guide.Middle.Y - DockGuide.Size / 2) * scale), size, size);
		}

		internal void Hide()
		{
			if (!_shown) return;
			_shown = false;
			if (_lit is { } lit) _layer.SetLit(lit, false);
			_lit = null;
			_window.AppWindow.Hide();
		}

		internal void ApplyTheme(ElementTheme theme) => _layer.RequestedTheme = theme;

		internal void Close() => _window.Close();
	}
}
