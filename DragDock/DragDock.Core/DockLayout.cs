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
	/// SAVING: the app listens to <see cref="SaveNeeded"/>, and to nothing else, and stores <see cref="Save"/>'s result in its settings
	/// at that moment, so a crash or a forced close loses nothing.
	/// </para>
	/// <para>
	/// ORDER DOES NOT MATTER: <see cref="Load"/> may run before or after the items are added. A saved state whose item
	/// has not been added yet waits, and is applied when <see cref="Add"/> brings that id. A saved state whose item is
	/// never added (a feature switched off for now) is kept and written back by <see cref="Save"/>, so turning the
	/// feature on again finds its old state.
	/// </para>
	/// <para>
	/// ADDING ONE LATER, while the window is open, works the same way: the WinUI side hears of it (<see cref="ItemAdded"/>). Docked, it shows
	/// where the <see cref="Tree"/> has a place for its id, saved or from <see cref="DockTree.SetDefault"/>. One the tree has no place for
	/// shows nowhere until the app gives it one with <see cref="Dock(DockItem, DockTarget)"/>, or floats it.
	/// </para>
	/// <para>
	/// TAKING ONE OUT (<see cref="Remove"/>) remembers its state and place, for a feature that can be switched on again, or forgets them,
	/// for a document that was closed. To have an item out of sight for a while, hide it or set <see cref="DockItem.IsAvailable"/>.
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
			Tree = new DockTree(id => Find(id) is { IsDocked: true, IsAvailable: true }, id => Find(id)?.Snaps ?? Snaps, id => Find(id)?.Compact,
				leastOf: id => Find(id)?.Least, isCenterOpen: () => BackgroundItem is { IsDocked: true, IsAvailable: true });
			Tree.Changed += (_, _) =>
			{
				RefreshWaiting();
				RaiseSaveNeeded();
			};
			Floats = new DockFloats(id => Find(id) is { IsFloating: true, IsAvailable: true }, id => Find(id)?.Snaps ?? Snaps, id => Find(id)?.Compact);
			Floats.Changed += (_, _) => RaiseSaveNeeded();
		}

		/// <summary>Every item, in the order it was added.</summary>
		public IReadOnlyList<DockItem> Items { get; }

		/// <summary>Where the docked items sit in the window.</summary>
		public DockTree Tree { get; }

		/// <summary>The item that stands for the app's own background (<see cref="AddBackground"/>), or null. HIDDEN, the background is the
		/// background, and shows in the center behind everything. DOCKED, it is a section like any other, and the center is a place for
		/// items (<see cref="DockTree.IsCenterOpen"/>). So its state is the switch between the two, and is saved like every item's.</summary>
		public DockItem? BackgroundItem { get; private set; }

		/// <summary>Which floating items share a window.</summary>
		public DockFloats Floats { get; }

		/// <summary>The sizes every item snaps to while a line is dragged. <see cref="DockItem.Snaps"/> takes its place for one item.
		/// Never saved.</summary>
		public DockSnaps Snaps { get; set; } = DockSnaps.None;

		/// <summary>Docks an item at this place in the <see cref="Tree"/>, from wherever it is.</summary>
		/// <returns>False if it cannot dock there (<see cref="DockTree.CanDock"/>), and nothing changed.</returns>
		public bool Dock(DockItem item, DockTarget target) => Dock(DockGroup.Only(item), target);

		/// <summary>Docks a group at this place, from wherever it is: as one set of tabs, or in the arrangement it has.</summary>
		/// <returns>False if it cannot dock there, and nothing changed.</returns>
		public bool Dock(DockGroup group, DockTarget target)
		{
			if (!HasAll(group)) return false;
			using var _ = Arranging();
			if (!Tree.Dock(IdsOf(group), group.Front.Id, target, group.Arrangement)) return false;
			foreach (var item in group.Items) item.Dock();
			return true;
		}

		/// <summary>Docks an item in the center, in front of what is there, from wherever it is.</summary>
		/// <returns>False if the center is not open (<see cref="DockTree.IsCenterOpen"/>) or it is there already, and nothing changed.</returns>
		public bool PutInCenter(DockItem item) => Dock(item, DockTarget.Background(DockSide.Center));

		/// <summary>Docks a group inside a floating window, from wherever it is. It takes on that window's frame, so it opens there next time.</summary>
		/// <returns>False if it cannot dock there, and nothing changed.</returns>
		public bool DockIn(DockFloat window, DockGroup group, DockTarget target)
		{
			if (!CanFloat(group) || !HasAll(group)) return false;
			using var _ = Arranging();
			var frame = Floats.ActiveIn(window) is { } id ? Find(id)?.FloatingBounds : null;
			if (!Floats.Dock(IdsOf(group), group.Front.Id, window, target, group.Arrangement)) return false;
			foreach (var item in group.Items)
			{
				item.Float();
				item.FloatingBounds = frame;
			}
			return true;
		}

		/// <summary>Puts each of a group back in the place it last had, with the ones in front still in front there. One whose place is in
		/// the center while the background shows there goes to the right of it instead, as it would be out of sight.</summary>
		public void DockBack(DockGroup group)
		{
			if (!HasAll(group)) return;
			using var _ = Arranging();
			var fronts = group.Items.Where(i => TreeOf(i) is { } tree && tree.TabsOf(i.Id) is { } tabs && tree.ActiveIn(tabs) == i.Id).ToList();
			var waiting = group.Items.Select(i => i.Id).Where(Tree.IsWaiting).ToList();
			if (waiting.Count > 0) Tree.Dock(waiting, waiting.Contains(group.Front.Id) ? group.Front.Id : waiting[0], DockTarget.Background(DockSide.Right));
			foreach (var item in group.Items) item.Dock();
			foreach (var item in fronts.Append(group.Front)) Tree.Activate(item.Id);
		}

		/// <summary>True if each of a group can float (<see cref="DockItem.CanFloat"/>).</summary>
		public static bool CanFloat(DockGroup group) => group.Items.All(i => i.CanFloat);

		/// <summary>Puts a group in one floating window, as tabs if there are several, without anything else that was with them. One of
		/// them that cannot float stays where it is, and if that is the one in front, nothing happens.</summary>
		public void Float(DockGroup group)
		{
			if (!group.Front.CanFloat || !HasAll(group)) return;
			if (!CanFloat(group)) group = new DockGroup(group.Items.Where(i => i.CanFloat).ToList(), group.Front);
			using var _ = Arranging();
			var ids = IdsOf(group);
			Floats.Put(group.Arrangement ?? DockNodeState.Tabs(1, [.. ids]) with { ActiveId = group.Front.Id }, ids, group.Front.Id);
			foreach (var item in group.Items) item.Float();
		}

		/// <summary>Makes a floating window as it was before something was taken out of it.</summary>
		/// <param name="window">The window.</param>
		/// <param name="arrangement">Its <see cref="DockTree.Save"/> from before.</param>
		/// <param name="front">The one to go to in it.</param>
		public void FloatAgain(DockFloat window, DockNodeState arrangement, DockItem front)
		{
			using var _ = Arranging();
			Floats.Restore(window, arrangement, front.Id);
			front.Float();
		}

		/// <summary>Hides a group: of tabs only the one in front, of a window with several places all it shows.</summary>
		public void Hide(DockGroup group)
		{
			using var _ = Arranging();
			foreach (var item in group.Arrangement is null ? [group.Front] : group.Items) item.Hide();
		}

		/// <summary>Where the item sits now: the main window's tree, or its floating window's. Null while it is hidden.</summary>
		public DockTree? TreeOf(DockItem item) => item.IsDocked ? Tree : item.IsFloating ? Floats.Of(item.Id)?.Tree : null;

		/// <summary>The item and what shows as tabs with it now, docked or floating. Alone when nothing does.</summary>
		public DockGroup GroupOf(DockItem item)
		{
			if (TreeOf(item) is not { } tree || tree.TabsOf(item.Id) is not { } tabs) return DockGroup.Only(item);
			var items = tree.ShownIn(tabs).Select(Find).OfType<DockItem>().ToList();
			return items.Contains(item) ? new DockGroup(items, Find(tree.ActiveIn(tabs)!)!) : DockGroup.Only(item);
		}

		/// <summary>All a floating window shows now, as its title bar moves it. Null if nothing shows.</summary>
		public DockGroup? AllIn(DockFloat window)
		{
			if (Floats.ActiveIn(window) is not { } id || Find(id) is not { } front) return null;
			var shown = window.Tree.Shown;
			if (shown.Count == 1) return GroupOf(front);
			var ids = shown.SelectMany(window.Tree.ShownIn).ToList();
			return new DockGroup(ids.Select(i => Find(i)!).ToList(), front) { Arrangement = window.Tree.Save()!.Only(ids.Contains) };
		}

		/// <summary>Brings an item to the front of the tabs it is in, docked or floating.</summary>
		public void BringToFront(DockItem item)
		{
			WentTo(item);
			TreeOf(item)?.Activate(item.Id);
		}

		/// <summary>Makes sure the item's own view can be seen where it is: in front of its tabs, and not shut to its title row. One that
		/// waits in the center floats (<see cref="DockItem.IsWaiting"/>).</summary>
		public void Open(DockItem item)
		{
			if (item.IsWaiting) item.Float();
			BringToFront(item);
			TreeOf(item)?.SetShut(item.Id, false);
		}

		// The window it floats in remembers it. Nothing to save by itself.
		private void WentTo(DockItem item)
		{
			if (item.IsFloating && Floats.Of(item.Id) is { } window) window.ActiveId = item.Id;
		}

		/// <summary>Moves a tab to where another one of the same tabs is, docked or floating.</summary>
		public void MoveTab(DockItem item, DockItem toPlaceOf) => TreeOf(item)?.MoveTab(item.Id, toPlaceOf.Id);

		/// <summary>True if the item's own view is on screen: in front of its tabs, and not shut to its title row.</summary>
		public bool IsOpen(DockItem item) => TreeOf(item)?.IsOpen(item.Id) == true;

		/// <summary>True if there is somewhere for the item to show: a place in the <see cref="Tree"/> while it is docked, and always while it
		/// floats. For a hidden one, the same of where it was. False = the app has given it none, so it shows nowhere.</summary>
		public bool HasPlace(DockItem item) => _items.Contains(item) && (item.ShownState == DockItemState.Floating || Tree.Contains(item.Id));

		private static List<string> IdsOf(DockGroup group) => group.Items.Select(i => i.Id).ToList();

		// False for a group from before one of it was removed: a menu that was open, say. Moving it would bring back a place for nothing.
		private bool HasAll(DockGroup group) => group.Items.All(_items.Contains);

		// -- SEVERAL CHANGES AT ONCE --

		private int _arranging;

		/// <summary>True while several items are being moved in one go. What is on screen waits for <see cref="Arranged"/>, so that nothing
		/// is built for a step in between.</summary>
		public bool IsArranging => _arranging > 0;

		/// <summary>A move of several items is complete. Not raised for a change of one item, which has its own events.</summary>
		public event EventHandler? Arranged;

		private ArrangingScope Arranging()
		{
			_arranging++;
			return new ArrangingScope(this);
		}

		private readonly struct ArrangingScope(DockLayout layout) : IDisposable
		{
			public void Dispose()
			{
				if (--layout._arranging > 0) return;
				layout.RefreshWaiting();
				layout.Arranged?.Invoke(layout, EventArgs.Empty);
				layout.RaiseSaveNeeded();
			}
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
			_lastUsed.Remove(item);
			_lastUsed.Insert(0, item);
			if (item is not null) WentTo(item);
			InUseChanged?.Invoke(this, EventArgs.Empty);
		}

		// Everything that has been in use, the latest first; null = none was, which is the app's background.
		private readonly List<DockItem?> _lastUsed = [null];

		/// <summary>All there is to go to now, the last used first: every item that shows, also behind another tab, and null for the app's
		/// background, while it is not an item too. The ones not used yet come last: those in front, then those behind them. Never saved.</summary>
		/// <param name="withDocked">False = only the floating ones, while the docked ones are not on screen.</param>
		public IReadOnlyList<DockItem?> LastUsed(bool withDocked = true)
		{
			var places = Places(withDocked);
			var shown = places.Select(p => p.Front).Concat(places.SelectMany(p => p.Items)).Distinct().ToList();
			return [.. _lastUsed.Where(i => i is null ? !Tree.IsCenterOpen : shown.Contains(i)), .. shown.Where(i => !_lastUsed.Contains(i))];
		}

		// What is on screen, place by place: docked first (left to right, top to bottom), then window by window. Only what shows there: a
		// floating item also keeps its old place among the docked ones.
		private List<DockGroup> Places(bool withDocked)
		{
			var trees = Floats.All.Select(w => w.Tree);
			if (withDocked) trees = trees.Prepend(Tree);
			return trees.SelectMany(t => t.Shown.Select(tabs => new DockGroup(t.ShownIn(tabs).Select(id => Find(id)!).ToList(), Find(t.ActiveIn(tabs)!)!))).ToList();
		}

		/// <summary>The item to go to from the one in use, for a key that steps through what is on screen: the front one of each place,
		/// docked first (left to right, top to bottom), then window by window. It goes round. Null when nothing shows.</summary>
		/// <param name="back">The other way.</param>
		/// <param name="withDocked">False = only the floating ones, while the docked ones are not on screen.</param>
		public DockItem? Next(bool back = false, bool withDocked = true)
		{
			var places = Places(withDocked);
			if (places.Count == 0) return null;
			var at = InUse is { } item ? places.FindIndex(p => p.Items.Contains(item)) : -1;
			if (at < 0) return back ? places[^1].Front : places[0].Front;
			return places[(at + (back ? places.Count - 1 : 1)) % places.Count].Front;
		}

		/// <summary>The tab beside the item in use, going round. Null when nothing is in use or it has no other tabs.</summary>
		/// <param name="back">The one to its left, not its right.</param>
		public DockItem? NextTab(bool back = false)
		{
			if (InUse is not { } item || GroupOf(item).Items is not { Count: > 1 } tabs) return null;
			var at = tabs.ToList().IndexOf(item);
			return tabs[(at + (back ? tabs.Count - 1 : 1)) % tabs.Count];
		}

		private bool CanBeInUse(DockItem item) => item is { IsVisible: true, IsAvailable: true } && _items.Contains(item);

		// It went away: nothing is in use until the user picks another. Floating or docking it is not going away.
		private void OnMayHaveGone(object? sender, EventArgs e)
		{
			if (InUse is { } item && ReferenceEquals(item, sender) && !CanBeInUse(item)) Use(null);
		}

		// The center opened or closed, or something came to be in it: its items are on screen, or wait.
		private void RefreshWaiting()
		{
			if (IsArranging) return; // once, when they are all there
			foreach (var item in _items.ToList()) item.RefreshWaiting(); // a copy: the app may add or remove one when it hears of this
			OnMayHaveGone(InUse, EventArgs.Empty);
		}

		/// <summary>
		/// Raised when any item's state or floating frame changes, including changes made by <see cref="Load"/>, and when one is removed
		/// and forgotten. Not for where it is docked, nor a size: to save, listen to <see cref="SaveNeeded"/>.
		/// </summary>
		public event EventHandler<DockItem>? Changed;

		/// <summary>What <see cref="Save"/> gives has changed, whatever it was: a state, a place, a size, a floating window. The app saves
		/// here. When several items move in one go it comes once they are all there, so there is never half a move to save.</summary>
		/// <remarks>It comes at every step while the user drags a line or a floating window, so an app that writes a file at each save waits
		/// until none has come for a moment. It can come when nothing is different after all. Which section of a floating window was used last is
		/// saved too, but never a reason to save by itself.</remarks>
		public event EventHandler? SaveNeeded;

		private void RaiseSaveNeeded()
		{
			if (!IsArranging) SaveNeeded?.Invoke(this, EventArgs.Empty);
		}

		/// <summary>An item was added, and has its saved state if there was one. Not a layout change: nothing to save. The app may not have
		/// set the item's own properties yet (<see cref="DockItem.Compact"/>), as it gets the item only after this.</summary>
		public event EventHandler<DockItem>? ItemAdded;

		/// <summary>Adds an item, docked unless a saved state for its id says otherwise. Its place is the <see cref="Tree"/>'s. At any time,
		/// also while the window is open (see the remarks).</summary>
		/// <param name="id">A stable id, unique in this layout. It is what the item is saved under, and its view is the app's template named
		/// <c>DockItem&lt;id&gt;</c> (DockTemplates in DragDock.WinUI) unless <paramref name="view"/> says otherwise.</param>
		/// <param name="title">The name shown on the item's header and floating window. <see cref="DockItem.Title"/> can change it later.</param>
		/// <param name="viewModel">What the app's DataTemplate is applied to.</param>
		/// <param name="group">The part of the app the item belongs to, shown before the title. Empty = none.</param>
		/// <param name="view">The name its view goes by in place of the id, for items that share one, such as open documents: with
		/// "document" it is the template <c>DockItemdocument</c>. Null = the id.</param>
		/// <exception cref="ArgumentException">An id, title or view name is empty, or the id is already in use.</exception>
		public DockItem Add(string id, string title, object? viewModel, string group = "", string? view = null)
		{
			var item = Add(id, title, viewModel, group, view ?? id, isBackground: false);
			item.RefreshWaiting(); // its place may be in the center, out of sight
			ItemAdded?.Invoke(this, item);
			return item;
		}

		/// <summary>Adds the item that stands for the app's own background (<see cref="BackgroundItem"/>), so that the user can make it a
		/// section. It starts hidden, so as the background, unless a saved state says otherwise, and it never floats: the app's own element
		/// is never moved to another parent. It is kept in the room of the item's place, and shows through there.</summary>
		/// <exception cref="InvalidOperationException">There is one already.</exception>
		public DockItem AddBackground(string id, string title, object? viewModel)
		{
			if (BackgroundItem is not null) throw new InvalidOperationException("The layout has an item for the background already.");
			BackgroundItem = Add(id, title, viewModel, "", id, isBackground: true);
			RefreshWaiting();
			ItemAdded?.Invoke(this, BackgroundItem);
			return BackgroundItem;
		}

		private DockItem Add(string id, string title, object? viewModel, string group, string view, bool isBackground)
		{
			if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("A dock item needs an id.", nameof(id));
			if (string.IsNullOrWhiteSpace(title)) throw new ArgumentException("A dock item needs a title.", nameof(title));
			if (string.IsNullOrWhiteSpace(view)) throw new ArgumentException("A dock item's view needs a name.", nameof(view));
			if (Find(id) is not null) throw new ArgumentException($"A dock item with id '{id}' is already in this layout.", nameof(id));

			var item = new DockItem(this, id, title, viewModel, group, view) { CanFloat = !isBackground };
			if (isBackground) item.Restore(new DockLayoutItemState(DockItemState.Hidden, DockItemState.Docked, null));
			if (_waitingStates.TryGetValue(id, out var saved))
			{
				_waitingStates.Remove(id);
				item.Restore(saved);
			}
			Settle(item);

			// Hooked AFTER the restore: adding an item is not a change worth saving.
			item.StateChanged += OnItemChanged;
			item.FloatingBoundsChanged += OnItemChanged;
			item.FrozenStyleChanged += OnFrozenStyleChanged;
			item.StateChanged += OnMayHaveGone;
			item.AvailabilityChanged += OnMayHaveGone;
			_items.Add(item);
			return item;
		}

		/// <summary>An item was removed: it is not in <see cref="Items"/> any more. Only a forgotten one is something to save, and
		/// <see cref="SaveNeeded"/> says that next.</summary>
		public event EventHandler<DockItem>? ItemRemoved;

		// An id's saved state and place are to go everywhere: the arrangements kept of this layout hold it too (DockLayoutSet, DockNamedLayouts).
		internal event Action<string>? Forgetting;

		/// <summary>Takes an item out of the layout, at any time: its view goes, and its floating window if nothing else is in it. The item is
		/// of no use after this. <see cref="Add"/> with the same id makes a new one.</summary>
		/// <param name="item">The item.</param>
		/// <param name="forget">False = its state and place are kept, and saved, so an item added with its id later is where this one was.
		/// True = nothing of it is left, here or in the arrangements a <see cref="DockLayoutSet"/> and <see cref="DockNamedLayouts"/> keep, for one
		/// that does not come back, such as a document. Its id in <see cref="DockTree.SetDefault"/>'s arrangement stays, as that is the app's.</param>
		/// <returns>False if it is not in this layout (any more), and nothing changed.</returns>
		public bool Remove(DockItem item, bool forget = false)
		{
			if (!_items.Remove(item)) return false;
			item.StateChanged -= OnItemChanged;
			item.FloatingBoundsChanged -= OnItemChanged;
			item.FrozenStyleChanged -= OnFrozenStyleChanged;
			item.StateChanged -= OnMayHaveGone;
			item.AvailabilityChanged -= OnMayHaveGone;
			if (ReferenceEquals(BackgroundItem, item)) BackgroundItem = null;

			if (forget)
			{
				Tree.Remove(item.Id);
				Floats.Settle(item.Id, floats: false);
			}
			else
			{
				_waitingStates[item.Id] = item.ToSaved(); // as if it had not been added yet
			}
			if (ReferenceEquals(InUse, item)) Use(null);
			_lastUsed.Remove(item);
			RefreshWaiting(); // it may have been the background's
			ItemRemoved?.Invoke(this, item);
			if (forget)
			{
				Forgetting?.Invoke(item.Id);
				Changed?.Invoke(this, item);
				RaiseSaveNeeded();
			}
			return true;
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
			return new DockLayoutState(DockLayoutState.CurrentVersion, items) { Tree = Tree.Save(), Floats = Floats.Save(_ => true) };
		}

		/// <summary>
		/// Applies a saved layout: items already added take their saved state now (raising <see cref="Changed"/>); the rest
		/// wait for <see cref="Add"/>. Null, an unknown version, or a damaged entry is ignored rather than thrown, so a bad
		/// settings file never stops the app starting. Items with no saved entry are left as they are.
		/// </summary>
		public void Load(DockLayoutState? state)
		{
			if (state?.Items is null || state.Version != DockLayoutState.CurrentVersion) return;

			using var _ = Arranging();
			Tree.Load(state.Tree); // first, so an item that shows below shows at its place
			Floats.Load(state.Floats, state.Items.Keys); // and one that floats, in its window
			foreach (var (id, saved) in state.Items)
			{
				if (string.IsNullOrWhiteSpace(id) || Clean(saved) is not { } clean) continue;
				if (Find(id) is { } item) item.Restore(clean);
				else _waitingStates[id] = clean;
			}
			foreach (var item in _items) Settle(item);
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
			return saved with { State = state, ShownState = shown, FloatingBounds = bounds };
		}

		// It is saved, but nothing moved.
		private void OnFrozenStyleChanged(object? sender, EventArgs e) => RaiseSaveNeeded();

		private void OnItemChanged(object? sender, EventArgs e)
		{
			if (sender is not DockItem item) return;
			Settle(item);
			RefreshWaiting();
			Changed?.Invoke(this, item);
			RaiseSaveNeeded();
		}

		private void Settle(DockItem item) => Floats.Settle(item.Id, item.ShownState == DockItemState.Floating);
	}
}
