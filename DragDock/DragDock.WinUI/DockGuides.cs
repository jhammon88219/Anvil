using Microsoft.UI.Xaml;
using Windows.Foundation;
using Windows.Graphics;

namespace DragDock.WinUI
{
	/// <summary>The window a drag is over: the main one, or a floating one that can be docked in.</summary>
	/// <param name="Hwnd">Its handle.</param>
	/// <param name="Host">What shows its sections.</param>
	/// <param name="Window">The floating window's items. Null = the main window.</param>
	internal readonly record struct DockOver(IntPtr Hwnd, DockHost Host, DockFloat? Window);

	/// <summary>Where a drag would land: a place in the main window (null) or in a floating one.</summary>
	internal readonly record struct DockLanding(DockFloat? Window, DockTarget Target);

	/// <summary>
	/// The dock guides of a drag: the five round the middle of what the pointer is over and the four at the window's edges.
	/// The <see cref="DockHost"/> of the window the pointer is over says which can be used and where they go; this shows them, finds the
	/// one under the pointer and has the host preview the landing.
	/// </summary>
	internal sealed class DockGuides
	{
		/// <summary>The first of the four edge guides. The five before it are in <see cref="DockSide"/>'s order, and so are these.</summary>
		internal const int FirstEdge = 5;
		internal const int Count = 9;

		private readonly Window _owner;
		// The window whose guides show, or null.
		private DockOver? _over;
		private DockGuidesWindow? _window;
		private List<DockGuidePlace> _guides = new();
		private bool _closed;

		internal DockGuides(Window owner) => _owner = owner;

		/// <summary>The place under the pointer now: where letting go docks the item. Null = nowhere.</summary>
		internal DockLanding? Target { get; private set; }

		/// <summary>Makes the guides' window if it is missing. Before a drag, never in it: a new window takes the focus once
		/// (DockGuidesWindow).</summary>
		internal void Prepare()
		{
			if (_closed || _window is not null) return;
			DockTrace.Write("guides: make begins");
			_window = new DockGuidesWindow(_owner);
			DockTrace.Write("guides: made");
		}

		/// <summary>The pointer moved (physical px) while dragging this. Ctrl held = no guides, Visual Studio's rule.</summary>
		/// <param name="group">What is dragged.</param>
		/// <param name="pointer">Where the pointer is.</param>
		/// <param name="over">The window under it, not counting the one being dragged.</param>
		internal void Update(DockGroup group, NativeMethods.POINT pointer, DockOver over)
		{
			if (NativeMethods.IsDown(NativeMethods.VK_CONTROL))
			{
				Hide();
				return;
			}

			// The five stay put while the pointer is among them. They reach past a short section, so without this the way to one of
			// them would lead over the next section, or another window, and all five would jump there.
			if (_over is { } last && PlaceOf(last, pointer) is { } still && IsAmongTheFive(still.At)) over = last;
			else _guides = PlaceOf(over, pointer) is { } now ? over.Host.GuidesAt(group, now.InHost) : new();
			if (PlaceOf(over, pointer) is not { } place)
			{
				Hide();
				return;
			}
			if (_over is { } before && before != over) before.Host.HidePreview();
			var isOther = _over != over;
			_over = over;
			var (at, _, origin, corner, scale) = place;
			var guides = _guides;

			DockTarget? target = null;
			int? litIndex = null;
			foreach (var guide in guides)
			{
				const double half = DockHost.GuidePitch / 2; // up to the next one: no dead gap between two
				if (Math.Abs(at.X - guide.Middle.X) > half || Math.Abs(at.Y - guide.Middle.Y) > half) continue;
				target = guide.Target;
				litIndex = guide.Index;
				break;
			}
			if (target is null && over.Host.RoomAt(group, at) is { } room)
			{
				target = room;
				litIndex = guides.Where(g => g.Target == room).Select(g => (int?)g.Index).FirstOrDefault();
			}
			if (guides.Count == 0)
			{
				_window?.Hide();
			}
			else
			{
				var area = new RectInt32(
					origin.X + (int)Math.Round(corner.X * scale), origin.Y + (int)Math.Round(corner.Y * scale),
					(int)Math.Round(over.Host.ActualWidth * scale), (int)Math.Round(over.Host.ActualHeight * scale));
				_window?.Show(area, scale, guides, litIndex);
			}

			var landing = target is { } to ? new DockLanding(over.Window, to) : (DockLanding?)null;
			if (landing == Target && !isOther) return;
			Target = landing;
			over.Host.ShowPreview(group, target);
		}

		// The pointer in a window's host (At), and the same moved in from a floating window's title bar, which counts as the section
		// under it (InHost); with the window's client corner on the screen, the host's corner in it, and the scale.
		private static (Point At, Point InHost, NativeMethods.POINT Origin, Point Corner, double Scale)? PlaceOf(DockOver over, NativeMethods.POINT pointer)
		{
			var origin = new NativeMethods.POINT();
			if (over.Host.XamlRoot is not { } root || !NativeMethods.ClientToScreen(over.Hwnd, ref origin)) return null;
			var scale = root.RasterizationScale;
			var corner = over.Host.TransformToVisual(null).TransformPoint(default);
			var at = new Point((pointer.X - origin.X) / scale - corner.X, (pointer.Y - origin.Y) / scale - corner.Y);
			var inHost = over.Window is null ? at : new Point(Math.Clamp(at.X, 0, over.Host.ActualWidth), Math.Clamp(at.Y, 0, over.Host.ActualHeight));
			return (at, inHost, origin, corner, scale);
		}

		private bool IsAmongTheFive(Point at)
		{
			var five = _guides.Where(g => g.Index < FirstEdge).ToList();
			const double half = DockHost.GuidePitch / 2;
			return five.Count > 0
				&& at.X >= five.Min(g => g.Middle.X) - half && at.X <= five.Max(g => g.Middle.X) + half
				&& at.Y >= five.Min(g => g.Middle.Y) - half && at.Y <= five.Max(g => g.Middle.Y) + half;
		}

		/// <summary>The drag is over, or has left the window.</summary>
		internal void Hide()
		{
			_guides = new();
			_window?.Hide();
			Target = null;
			_over?.Host.HidePreview();
			_over = null;
		}

		internal void ApplyTheme(ElementTheme theme)
		{
			_window?.ApplyTheme(theme);
		}

		internal void Close()
		{
			_closed = true;
			_window?.Close();
			_window = null;
		}
	}
}
