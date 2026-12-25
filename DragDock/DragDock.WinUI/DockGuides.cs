using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Windows.Foundation;
using Windows.Graphics;

namespace DragDock.WinUI
{
	/// <summary>
	/// The dock guides of a drag: the five round the middle of what the pointer is over and the four at the window's edges.
	/// <see cref="DockHost"/> says which can be used and where they go; this shows them, finds the one under the pointer and has the
	/// host preview the landing.
	/// </summary>
	internal sealed class DockGuides
	{
		/// <summary>The first of the four edge guides. The five before it are in <see cref="DockSide"/>'s order, and so are these.</summary>
		internal const int FirstEdge = 5;
		private const int Count = 9;

		private readonly Window _owner;
		private readonly DockHost _host;
		private readonly DockGuideWindow?[] _windows = new DockGuideWindow?[Count];
		private List<DockGuidePlace> _guides = new();
		private bool _preparing;
		private bool _closed;

		internal DockGuides(Window owner, DockHost host)
		{
			_owner = owner;
			_host = host;
		}

		/// <summary>The place under the pointer now: where letting go docks the item. Null = nowhere.</summary>
		internal DockTarget? Target { get; private set; }

		/// <summary>Makes the guides in the background, one in each turn of the dispatcher so that input and drawing get in between.</summary>
		internal void Prepare()
		{
			if (_preparing) return;
			_preparing = true;
			Next();

			void Next()
			{
				var index = Array.IndexOf(_windows, null);
				if (_closed || index < 0) return;
				_owner.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
				{
					if (!_closed) Make(index);
					Next();
				});
			}
		}

		/// <summary>Makes any that are missing now. Before a drag, never in it: a new window takes the focus once (DockGuideWindow).</summary>
		internal void EnsureAll()
		{
			for (int i = 0; i < Count; i++) Make(i);
		}

		private void Make(int index) => _windows[index] ??= new DockGuideWindow(_owner, (DockSide)(index % FirstEdge));

		/// <summary>The pointer moved (physical px) while dragging this item. Ctrl held = no guides, Visual Studio's rule.</summary>
		internal void Update(DockItem item, NativeMethods.POINT pointer)
		{
			var origin = new NativeMethods.POINT();
			if (NativeMethods.IsDown(NativeMethods.VK_CONTROL) || _host.XamlRoot is not { } root
				|| !NativeMethods.ClientToScreen(WinRT.Interop.WindowNative.GetWindowHandle(_owner), ref origin))
			{
				Hide();
				return;
			}

			var scale = root.RasterizationScale;
			var corner = _host.TransformToVisual(null).TransformPoint(default);
			var at = new Point((pointer.X - origin.X) / scale - corner.X, (pointer.Y - origin.Y) / scale - corner.Y);
			// The five stay put while the pointer is among them. They reach past a short section, so without this the way to one of
			// them would lead over the next section, and all five would jump there.
			if (!IsAmongTheFive(at)) _guides = _host.GuidesAt(item, at);
			var guides = _guides;

			DockTarget? target = null;
			var shown = new bool[Count];
			foreach (var guide in guides)
			{
				const double half = DockHost.GuidePitch / 2; // up to the next one: no dead gap between two
				bool lit = target is null && Math.Abs(at.X - guide.Middle.X) <= half && Math.Abs(at.Y - guide.Middle.Y) <= half;
				if (lit) target = guide.Target;
				shown[guide.Index] = true;
				_windows[guide.Index]?.Show(new PointInt32(
					origin.X + (int)Math.Round((corner.X + guide.Middle.X) * scale),
					origin.Y + (int)Math.Round((corner.Y + guide.Middle.Y) * scale)), scale, lit);
			}
			for (int i = 0; i < Count; i++)
			{
				if (!shown[i]) _windows[i]?.Hide();
			}

			if (target == Target) return;
			Target = target;
			_host.ShowPreview(item, target);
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
			foreach (var window in _windows) window?.Hide();
			if (Target is null) return;
			Target = null;
			_host.HidePreview();
		}

		internal void ApplyTheme(ElementTheme theme)
		{
			foreach (var window in _windows) window?.ApplyTheme(theme);
		}

		internal void Close()
		{
			_closed = true;
			for (int i = 0; i < Count; i++)
			{
				_windows[i]?.Close();
				_windows[i] = null;
			}
		}
	}
}
