using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace DragDock.WinUI
{
	/// <summary>
	/// The small borderless window one dock guide (<see cref="DockGuide"/>) is drawn in during a drag. <see cref="DockGuides"/> makes
	/// each once, and then only shows and hides it.
	/// </summary>
	/// <remarks>
	/// <para>
	/// WHY A WINDOW: the guide has to sit ABOVE the floating window being dragged, which is right under the pointer when
	/// it reaches the guide. Anything drawn inside the main window would be covered by it (Visual Studio draws its guides
	/// in windows of their own for the same reason).
	/// </para>
	/// <para>
	/// OWNED BY THE MAIN WINDOW, never by a floating one: Windows destroys owned windows with their owner, and a floating
	/// window hides the moment its item docks, taking the windows it owns with it. Raised to the top of the owner's windows each time it shows, without
	/// taking focus (that would end Windows' own title-bar move).
	/// </para>
	/// <para>
	/// Important: SHOWN ONCE WITH Activate, OFF SCREEN, when made: a WinUI window's content first loads on its first
	/// Activate, and activating it mid-drag would steal the drag. After that it only shows without activating.
	/// </para>
	/// </remarks>
	internal sealed class DockGuideWindow
	{
		private const int OffScreen = -32000;

		private readonly Window _window;
		private readonly DockGuide _guide;
		private readonly IntPtr _hwnd;
		private bool _shown;
		private bool _lit;
		private RectInt32 _spot;

		internal DockGuideWindow(Window owner, DockSide side)
		{
			// The window shell has to be made in code (a Window cannot be declared inside another window's XAML); the
			// guide it shows is declared in DockGuide.xaml.
			_guide = new DockGuide(side);
			if (owner.Content is FrameworkElement ownerRoot) _guide.RequestedTheme = ownerRoot.ActualTheme;
			_window = new Window { Title = "Dock guide", Content = _guide };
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
			NativeMethods.RemoveFrame(_hwnd); // or Windows makes it wider than the guide, and its picture sits beside its spot
			NativeMethods.RoundCorners(_hwnd);

			appWindow.MoveAndResize(new RectInt32(OffScreen, OffScreen, 44, 44));
			_window.Activate();
			appWindow.Hide();
		}

		/// <summary>Shows the guide centred on a screen point (physical px), lit or not, above the owner's windows.</summary>
		internal void Show(PointInt32 centre, double scale, bool lit)
		{
			var size = (int)Math.Round(DockGuide.Size * scale);
			var spot = new RectInt32(centre.X - size / 2, centre.Y - size / 2, size, size);
			// Called every frame of a drag, so nothing is done again that has not changed.
			if (_shown && spot.Equals(_spot) && lit == _lit) return;
			if (!spot.Equals(_spot)) _window.AppWindow.MoveAndResize(spot);
			_spot = spot;
			_lit = lit;
			_guide.SetLit(lit);
			if (!_shown)
			{
				_window.AppWindow.Show(false);
				_shown = true;
			}
			NativeMethods.BringToTopNoActivate(_hwnd);
		}

		internal void Hide()
		{
			if (!_shown) return;
			_shown = false;
			_guide.SetLit(false);
			_window.AppWindow.Hide();
		}

		internal void ApplyTheme(ElementTheme theme) => _guide.RequestedTheme = theme;

		internal void Close() => _window.Close();
	}
}
