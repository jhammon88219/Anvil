using System;
using System.Collections.Generic;
using System.Linq;

namespace DragDock
{
	/// <summary>One floating window's items: one, or several as tabs.</summary>
	public sealed class DockFloat
	{
		/// <summary>The items' ids, in tab order. One that is hidden or unavailable keeps its place here.</summary>
		public IReadOnlyList<string> ItemIds => Ids;

		internal List<string> Ids { get; } = new();

		/// <summary>The tab the user picked. If that item does not show, the first one that does stands in for it.</summary>
		public string ActiveId { get; internal set; } = "";
	}

	/// <summary>
	/// Which floating items share a window. The counterpart of <see cref="DockTree"/> for what is not docked.
	/// </summary>
	/// <remarks>
	/// Every item whose <see cref="DockItem.ShownState"/> is Floating is in exactly one <see cref="DockFloat"/>, also while it is
	/// hidden, so it comes back to the tabs it was in. <see cref="DockLayout"/> sees to that. Docking takes it out.
	/// </remarks>
	public sealed class DockFloats
	{
		private readonly Func<string, bool> _shows;
		private readonly List<DockFloat> _all = new();

		/// <param name="shows">Whether the item with this id is floating and available now.</param>
		internal DockFloats(Func<string, bool> shows) => _shows = shows;

		/// <summary>Every floating window's items, also those with none that shows now.</summary>
		public IReadOnlyList<DockFloat> All => _all;

		/// <summary>Items were put together or apart, reordered, or another one came to the front. The app saves here. An item that
		/// starts or stops floating by itself does not raise it; <see cref="DockLayout.Changed"/> says that.</summary>
		public event EventHandler? Changed;

		/// <summary>The window's items that this one is in, or null.</summary>
		public DockFloat? Of(string itemId) => _all.FirstOrDefault(f => f.Ids.Contains(itemId));

		/// <summary>The ids that show now, in tab order.</summary>
		public IEnumerable<string> ShownIn(DockFloat window) => window.Ids.Where(_shows);

		/// <summary>The item in front, or null if none of them shows.</summary>
		public string? ActiveIn(DockFloat window) =>
			window.Ids.Contains(window.ActiveId) && _shows(window.ActiveId) ? window.ActiveId : ShownIn(window).FirstOrDefault();

		/// <summary>Brings an item to the front of its window's tabs.</summary>
		public void Activate(string itemId)
		{
			if (Of(itemId) is not { } window || window.ActiveId == itemId) return;
			window.ActiveId = itemId;
			RaiseChanged();
		}

		/// <summary>Moves a tab to where another one in the same window is.</summary>
		public void MoveTab(string itemId, string toPlaceOf)
		{
			if (Of(itemId) is { } window && DockTabOrder.Move(window.Ids, itemId, toPlaceOf)) RaiseChanged();
		}

		/// <summary>Puts these in one window, without any others. A window that holds only some of them is used again.</summary>
		internal void Put(IReadOnlyList<string> ids, string activeId)
		{
			var window = _all.Where(f => f.Ids.All(ids.Contains)).OrderByDescending(f => f.Ids.Count).FirstOrDefault();
			if (window is not null && window.Ids.SequenceEqual(ids) && window.ActiveId == activeId) return;
			foreach (var id in ids)
			{
				if (Of(id) is { } from && from != window) TakeOutOf(from, id);
			}
			if (window is null) _all.Add(window = new DockFloat());
			window.Ids.Clear();
			window.Ids.AddRange(ids);
			window.ActiveId = activeId;
			RaiseChanged();
		}

		/// <summary>Puts an item into a window's tabs at this place, in front.</summary>
		internal void Join(string itemId, DockFloat window, int at)
		{
			if (Of(itemId) is { } from) TakeOutOf(from, itemId);
			if (!_all.Contains(window)) _all.Add(window);
			window.Ids.Insert(Math.Clamp(at, 0, window.Ids.Count), itemId);
			window.ActiveId = itemId;
			RaiseChanged();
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
				var added = new DockFloat { ActiveId = itemId };
				added.Ids.Add(itemId);
				_all.Add(added);
			}
		}

		private void TakeOutOf(DockFloat window, string itemId)
		{
			var at = window.Ids.IndexOf(itemId);
			window.Ids.RemoveAt(at);
			if (window.Ids.Count == 0) _all.Remove(window);
			else if (window.ActiveId == itemId) window.ActiveId = window.Ids[Math.Min(at, window.Ids.Count - 1)];
		}

		// -- SAVING: only windows with tabs. An item alone needs no more than its own state. --

		internal List<DockFloatState>? Save(Func<string, bool> which)
		{
			var saved = new List<DockFloatState>();
			foreach (var window in _all)
			{
				var ids = window.Ids.Where(which).ToList();
				if (ids.Count > 1) saved.Add(new DockFloatState { ItemIds = ids, ActiveId = window.ActiveId });
			}
			return saved.Count == 0 ? null : saved;
		}

		/// <summary>Puts the loaded items together as they were saved, and apart where they were not. Others are left alone.</summary>
		internal void Load(IEnumerable<DockFloatState?>? saved, IEnumerable<string> loadedIds)
		{
			var placed = new HashSet<string>(StringComparer.Ordinal);
			foreach (var window in saved ?? [])
			{
				var ids = (window?.ItemIds ?? new()).Where(id => !string.IsNullOrWhiteSpace(id) && placed.Add(id)).ToList();
				if (ids.Count > 0) Put(ids, ids.Contains(window!.ActiveId ?? "") ? window.ActiveId! : ids[0]);
			}
			foreach (var id in loadedIds)
			{
				if (!placed.Contains(id) && Of(id) is { Ids.Count: > 1 }) Put([id], id);
			}
		}

		private void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);
	}
}
