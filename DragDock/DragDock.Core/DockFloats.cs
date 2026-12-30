using System;
using System.Collections.Generic;
using System.Linq;

namespace DragDock
{
	/// <summary>One floating window's items: one, several as tabs, or several beside each other.</summary>
	public sealed class DockFloat
	{
		internal DockFloat(DockTree tree) => Tree = tree;

		/// <summary>Where the items sit in the window: a tree like the main window's, without a background. One that is hidden or
		/// unavailable keeps its place here.</summary>
		public DockTree Tree { get; }

		/// <summary>The ids of its items, shown or not.</summary>
		public IReadOnlyList<string> ItemIds => Tree.ItemIds;

		/// <summary>The item the user went to last here. If it does not show, another stands in for it (<see cref="DockFloats.ActiveIn"/>).</summary>
		public string ActiveId { get; internal set; } = "";
	}

	/// <summary>
	/// Which floating items share a window. The counterpart of <see cref="DockTree"/> for what is not docked.
	/// </summary>
	/// <remarks>
	/// Every item whose <see cref="DockItem.ShownState"/> is Floating is in exactly one <see cref="DockFloat"/>, also while it is
	/// hidden, so it comes back to the place it had. <see cref="DockLayout"/> sees to that. Docking takes it out.
	/// </remarks>
	public sealed class DockFloats
	{
		private readonly Func<string, bool> _shows;
		private readonly Func<string, DockSnaps> _snapsOf;
		private readonly Func<string, DockCompact?> _compactOf;
		private readonly List<DockFloat> _all = new();

		/// <param name="shows">Whether the item with this id is floating and available now.</param>
		/// <param name="snapsOf">The sizes the item with this id snaps to.</param>
		/// <param name="compactOf">How thin the item with this id gets.</param>
		internal DockFloats(Func<string, bool> shows, Func<string, DockSnaps> snapsOf, Func<string, DockCompact?> compactOf)
		{
			_shows = shows;
			_snapsOf = snapsOf;
			_compactOf = compactOf;
		}

		/// <summary>Every floating window's items, also those with none that shows now.</summary>
		public IReadOnlyList<DockFloat> All => _all;

		/// <summary>Items were put together or apart, or a window's <see cref="DockFloat.Tree"/> changed. An item that starts or stops
		/// floating by itself does not raise it; <see cref="DockLayout.Changed"/> says that. To save, listen to <see cref="DockLayout.SaveNeeded"/>.</summary>
		public event EventHandler? Changed;

		/// <summary>The window's items that this one is in, or null.</summary>
		public DockFloat? Of(string itemId) => _all.FirstOrDefault(f => f.Tree.Contains(itemId));

		/// <summary>The item that stands for the whole window: the one the user went to last, or else the first in front of its tabs.
		/// Null if none of them shows.</summary>
		public string? ActiveIn(DockFloat window) =>
			(window.Tree.TabsOf(window.ActiveId) is { } tabs ? window.Tree.ActiveIn(tabs) : null)
			?? (window.Tree.Shown.FirstOrDefault() is { } first ? window.Tree.ActiveIn(first) : null);

		/// <summary>Puts these in one window, without any others. A window that holds only some of them is used again.</summary>
		internal void Put(DockNodeState arrangement, IReadOnlyList<string> ids, string activeId)
		{
			var window = _all.Where(f => f.ItemIds.All(ids.Contains)).OrderByDescending(f => f.ItemIds.Count).FirstOrDefault();
			TakeOutOfOthers(ids, window);
			if (window is null) _all.Add(window = Make());
			window.ActiveId = activeId;
			window.Tree.Put(arrangement);
			RaiseChanged();
		}

		/// <summary>Docks items in a window, from wherever they are.</summary>
		/// <returns>False if they cannot dock there, and nothing changed.</returns>
		internal bool Dock(IReadOnlyList<string> ids, string activeId, DockFloat window, DockTarget target, DockNodeState? arrangement)
		{
			if (!_all.Contains(window) || !window.Tree.CanDock(ids, target, arrangement)) return false;
			TakeOutOfOthers(ids, window);
			window.ActiveId = activeId;
			return window.Tree.Dock(ids, activeId, target, arrangement);
		}

		/// <summary>Makes a window as it was, with an arrangement saved from it before.</summary>
		internal void Restore(DockFloat window, DockNodeState arrangement, string activeId)
		{
			TakeOutOfOthers(arrangement.AllIds.ToList(), window);
			if (!_all.Contains(window)) _all.Add(window);
			window.ActiveId = activeId;
			window.Tree.Load(arrangement);
		}

		/// <summary>The item began to float (a window of its own, if it has none) or stopped. Raises nothing.</summary>
		internal void Settle(string itemId, bool floats)
		{
			if (Of(itemId) is { } window)
			{
				if (!floats) TakeOutOf(window, itemId);
			}
			else if (floats)
			{
				var added = Make();
				added.ActiveId = itemId;
				added.Tree.Put(DockNodeState.Tabs(1, itemId));
				_all.Add(added);
			}
		}

		private DockFloat Make()
		{
			var window = new DockFloat(new DockTree(_shows, _snapsOf, _compactOf, hasBackground: false));
			window.Tree.Changed += (_, _) => RaiseChanged();
			return window;
		}

		private void TakeOutOfOthers(IEnumerable<string> ids, DockFloat? except)
		{
			foreach (var id in ids)
			{
				if (Of(id) is { } from && from != except) TakeOutOf(from, id);
			}
		}

		private void TakeOutOf(DockFloat window, string itemId)
		{
			var tabs = window.Tree.TabsOf(itemId)!;
			window.Tree.Remove(itemId);
			if (window.Tree.Root is null) _all.Remove(window);
			else if (window.ActiveId == itemId) window.ActiveId = tabs.ActiveId; // the one beside it, if it had tabs
		}

		// -- SAVING: only windows with several items. An item alone needs no more than its own state. --

		internal List<DockFloatState>? Save(Func<string, bool> which)
		{
			var saved = new List<DockFloatState>();
			foreach (var window in _all)
			{
				if (window.ItemIds.Count(which) > 1) saved.Add(new DockFloatState { Tree = window.Tree.Save()!.Only(which), ActiveId = window.ActiveId });
			}
			return saved.Count == 0 ? null : saved;
		}

		/// <summary>Puts the loaded items together as they were saved, and apart where they were not. Others are left alone.</summary>
		internal void Load(IEnumerable<DockFloatState?>? saved, IEnumerable<string> loadedIds)
		{
			var placed = new HashSet<string>(StringComparer.Ordinal);
			foreach (var window in saved ?? [])
			{
				var tree = window?.Tree ?? new DockNodeState { Kind = DockNodeKind.Tabs, ItemIds = window?.ItemIds, ActiveId = window?.ActiveId };
				if (tree.Only(id => !string.IsNullOrWhiteSpace(id) && placed.Add(id)) is not { } usable) continue;
				if (usable.AllIds.ToList() is { Count: > 0 } ids) Put(usable, ids, window!.ActiveId ?? "");
			}
			foreach (var id in loadedIds)
			{
				if (!placed.Contains(id) && Of(id) is { ItemIds.Count: > 1 }) Put(DockNodeState.Tabs(1, id), [id], id);
			}
		}

		private void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);
	}
}
