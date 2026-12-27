using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace DragDock
{
	/// <summary>
	/// An app's dock items, in the order they were added, plus saving and restoring their state between sessions.
	/// </summary>
	/// <remarks>
	/// <para>
	/// An app makes one layout, adds its items, and hands the layout to the WinUI side, which shows each item in its slot
	/// or in a floating window as its state says.
	/// </para>
	/// <para>
	/// SAVING: the app listens to <see cref="Changed"/> and stores <see cref="Save"/>'s result in its settings at that
	/// moment, so a crash or a forced close loses nothing.
	/// </para>
	/// <para>
	/// ORDER DOES NOT MATTER: <see cref="Load"/> may run before or after the items are added. A saved state whose item
	/// has not been added yet waits, and is applied when <see cref="Add"/> brings that id. A saved state whose item is
	/// never added (a feature switched off for now) is kept and written back by <see cref="Save"/>, so turning the
	/// feature on again finds its old state.
	/// </para>
	/// </remarks>
	public sealed class DockLayout
	{
		private readonly List<DockItem> _items = new();
		private readonly Dictionary<string, DockLayoutItemState> _waitingStates = new(StringComparer.Ordinal);

		/// <summary>Makes an empty layout.</summary>
		public DockLayout()
		{
			Items = new ReadOnlyCollection<DockItem>(_items);
			Tree = new DockTree(id => Find(id) is { IsDocked: true, IsAvailable: true }, id => Find(id)?.Snaps ?? Snaps);
		}

		/// <summary>Every item, in the order it was added.</summary>
		public IReadOnlyList<DockItem> Items { get; }

		/// <summary>Where the docked items sit in the window. Its own Changed event says when to save.</summary>
		public DockTree Tree { get; }

		/// <summary>The sizes every item snaps to while a line is dragged. <see cref="DockItem.Snaps"/> takes its place for one item.
		/// Never saved.</summary>
		public DockSnaps Snaps { get; set; } = DockSnaps.None;

		/// <summary>Docks an item at this place in the <see cref="Tree"/>, from wherever it is.</summary>
		/// <returns>False if it cannot dock there (<see cref="DockTree.CanDock"/>), and nothing changed.</returns>
		public bool Dock(DockItem item, DockTarget target)
		{
			if (!Tree.Dock(item.Id, target)) return false;
			item.Dock();
			return true;
		}

		/// <summary>The item the user is working in, docked or floating, or null. The WinUI side outlines it, and sets it from clicks,
		/// the keyboard and window activation. One for the whole layout, so only one outline ever shows. Never saved.</summary>
		public DockItem? InUse { get; private set; }

		/// <summary>Raised when <see cref="InUse"/> changes. Not a layout change: nothing to save.</summary>
		public event EventHandler? InUseChanged;

		/// <summary>Makes this item the one in use; null = none. An item that is hidden or unavailable cannot be, and is ignored.</summary>
		public void Use(DockItem? item)
		{
			if (ReferenceEquals(InUse, item) || (item is not null && !CanBeInUse(item))) return;
			InUse = item;
			InUseChanged?.Invoke(this, EventArgs.Empty);
		}

		private static bool CanBeInUse(DockItem item) => item is { IsVisible: true, IsAvailable: true };

		// It went away: nothing is in use until the user picks another. Floating or docking it is not going away.
		private void OnMayHaveGone(object? sender, EventArgs e)
		{
			if (InUse is { } item && ReferenceEquals(item, sender) && !CanBeInUse(item)) Use(null);
		}

		/// <summary>
		/// Raised when any item's state or floating frame changes, including changes made by <see cref="Load"/>. The app
		/// saves here.
		/// </summary>
		public event EventHandler<DockItem>? Changed;

		/// <summary>Adds an item, docked unless a saved state for its id says otherwise. Its place is the <see cref="Tree"/>'s.</summary>
		/// <param name="id">A stable id, unique in this layout. It is what the item is saved under.</param>
		/// <param name="title">The name shown on the item's header and floating window.</param>
		/// <param name="viewModel">What the app's DataTemplate is applied to.</param>
		/// <param name="group">The part of the app the item belongs to, shown before the title. Empty = none.</param>
		/// <exception cref="ArgumentException">An id or title is empty, or the id is already in use.</exception>
		public DockItem Add(string id, string title, object? viewModel, string group = "")
		{
			if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("A dock item needs an id.", nameof(id));
			if (string.IsNullOrWhiteSpace(title)) throw new ArgumentException("A dock item needs a title.", nameof(title));
			if (Find(id) is not null) throw new ArgumentException($"A dock item with id '{id}' is already in this layout.", nameof(id));

			var item = new DockItem(id, title, viewModel, group);
			if (_waitingStates.TryGetValue(id, out var saved))
			{
				_waitingStates.Remove(id);
				item.Restore(saved);
			}

			// Hooked AFTER the restore: adding an item is not a change worth saving.
			item.StateChanged += OnItemChanged;
			item.FloatingBoundsChanged += OnItemChanged;
			item.StateChanged += OnMayHaveGone;
			item.AvailabilityChanged += OnMayHaveGone;
			_items.Add(item);
			return item;
		}

		/// <summary>The item with this id, or null.</summary>
		public DockItem? Find(string id) => _items.FirstOrDefault(i => string.Equals(i.Id, id, StringComparison.Ordinal));

		/// <summary>The items in floating windows now, in the order they were added.</summary>
		public IEnumerable<DockItem> Floating => _items.Where(i => i.IsFloating);

		/// <summary>Every item's state, plus any saved state still waiting for its item, as data to store.</summary>
		public DockLayoutState Save()
		{
			var items = new Dictionary<string, DockLayoutItemState>(_waitingStates, StringComparer.Ordinal);
			foreach (var item in _items) items[item.Id] = item.ToSaved();
			return new DockLayoutState(DockLayoutState.CurrentVersion, items) { Tree = Tree.Save() };
		}

		/// <summary>
		/// Applies a saved layout: items already added take their saved state now (raising <see cref="Changed"/>); the rest
		/// wait for <see cref="Add"/>. Null, an unknown version, or a damaged entry is ignored rather than thrown, so a bad
		/// settings file never stops the app starting. Items with no saved entry are left as they are.
		/// </summary>
		public void Load(DockLayoutState? state)
		{
			if (state?.Items is null || state.Version != DockLayoutState.CurrentVersion) return;

			Tree.Load(state.Tree); // first, so an item that shows below shows at its place
			foreach (var (id, saved) in state.Items)
			{
				if (string.IsNullOrWhiteSpace(id) || Clean(saved) is not { } clean) continue;
				if (Find(id) is { } item) item.Restore(clean);
				else _waitingStates[id] = clean;
			}
		}

		/// <summary>
		/// A saved entry made safe to apply, or null if it is unusable. Settings files can be hand-edited or written by an
		/// older build, so states outside the enum fall back to Docked, and a shown state of Hidden (which means nothing)
		/// becomes Docked. A frame with no size is dropped, so the WinUI side picks a default spot instead.
		/// </summary>
		private static DockLayoutItemState? Clean(DockLayoutItemState? saved)
		{
			if (saved is null) return null;

			var state = Enum.IsDefined(saved.State) ? saved.State : DockItemState.Docked;
			var shown = saved.ShownState is DockItemState.Docked or DockItemState.Floating ? saved.ShownState : DockItemState.Docked;
			if (state != DockItemState.Hidden) shown = state;

			var bounds = saved.FloatingBounds is { Width: > 0, Height: > 0 } b ? b : null;
			return new DockLayoutItemState(state, shown, bounds);
		}

		private void OnItemChanged(object? sender, EventArgs e)
		{
			if (sender is DockItem item) Changed?.Invoke(this, item);
		}
	}
}
