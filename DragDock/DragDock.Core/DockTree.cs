using System;
using System.Collections.Generic;
using System.Linq;

namespace DragDock
{
	/// <summary>
	/// Where the docked items sit in the window: rows, columns and tabs, around the app's background if it has one. The same rules as
	/// Visual Studio's tool windows.
	/// </summary>
	/// <remarks>
	/// <para>
	/// AN ITEM KEEPS ITS PLACE while it floats, is hidden or is unavailable. It takes no room then: the background gets it, so the
	/// other sides stay as wide as they were, and where there is no background the ones beside it spread over it. Docking or showing
	/// it brings it back to that place. Only <see cref="Dock"/> moves it.
	/// </para>
	/// <para>
	/// IDS, NOT ITEMS: the tree may hold an id the layout does not have (yet). It takes no room and is kept, so a saved
	/// arrangement can be loaded before the items are added, and a feature that is off for now finds its place again.
	/// </para>
	/// <para>
	/// THE CENTER (<see cref="DockBackground"/>) is always there once the app has a background. While the background is a section
	/// (<see cref="DockLayout.BackgroundItem"/>) items can go in it too; otherwise they keep their places there and wait, taking no room.
	/// </para>
	/// <para>
	/// OPEN ROOM (DockTree.Rooms.cs): a section made smaller from its corner leaves a place with nothing in it, which keeps its room
	/// until the user fills it.
	/// </para>
	/// <para>
	/// EMPTY UNTIL ASKED: an app that never calls <see cref="SetDefault"/>, <see cref="Load"/> or <see cref="Dock"/> has no tree,
	/// and its docked items show nowhere.
	/// </para>
	/// <para>
	/// SIZES are shares, never pixels, so a side takes the same part of any window. <see cref="Arrange"/> turns them into places
	/// and applies the smallest sizes.
	/// </para>
	/// </remarks>
	public sealed partial class DockTree
	{
		/// <summary>How much of the window an item gets when it docks at its edge or beside the background, as a part of 1.</summary>
		public const double EdgePart = 0.2;

		private readonly Func<string, bool> _shows;
		private readonly Func<string, DockSnaps> _snapsOf;
		private readonly Func<string, DockCompact?> _compactOf;
		private readonly Func<string, DockLeast?> _leastOf;
		private readonly Func<bool> _isCenterOpen;
		private readonly bool _hasBackground;

		// The share of a part that is to stay at its least size, whatever the window's.
		internal const double LeastShare = 1e-6;
		private DockNodeState? _default;

		/// <param name="shows">Whether the item with this id is docked and available now, so that it takes room.</param>
		/// <param name="snapsOf">The sizes the item with this id snaps to. Null = none do.</param>
		/// <param name="compactOf">How thin the item with this id gets. Null = none is compact.</param>
		/// <param name="hasBackground">False = a background is dropped from whatever it is given (a floating window has none).</param>
		/// <param name="leastOf">The item's own smallest size (<see cref="DockItem.Least"/>). Null = none has one.</param>
		/// <param name="isCenterOpen">Whether the center shows its items, not the app's background. Null = never.</param>
		internal DockTree(Func<string, bool> shows, Func<string, DockSnaps>? snapsOf = null, Func<string, DockCompact?>? compactOf = null, bool hasBackground = true,
			Func<string, DockLeast?>? leastOf = null, Func<bool>? isCenterOpen = null)
		{
			_leastOf = leastOf ?? (_ => null);
			_isCenterOpen = isCenterOpen ?? (() => false);
			_hasBackground = hasBackground;
			_shows = shows;
			_snapsOf = snapsOf ?? (_ => DockSnaps.None);
			_compactOf = compactOf ?? (_ => null);
		}

		/// <summary>The outermost part, or null while the tree is empty.</summary>
		public DockNode? Root { get; private set; }

		/// <summary>The arrangement changed: something was docked, resized, shut, brought to the front or loaded. An item
		/// that starts or stops showing does not raise it; <see cref="DockLayout.Changed"/> says that. To save, listen to
		/// <see cref="DockLayout.SaveNeeded"/>.</summary>
		public event EventHandler? Changed;

		/// <summary>True if the item has a place here, showing or not.</summary>
		public bool Contains(string itemId) => TabsOf(itemId) is not null;

		/// <summary>A tree with one item in it, which always shows: for a view that is made before its item has a place.</summary>
		public static DockTree OfOne(string itemId)
		{
			var tree = new DockTree(_ => true, hasBackground: false);
			tree.Put(DockNodeState.Tabs(1, itemId));
			return tree;
		}

		/// <summary>The ids of every item with a place here, showing or not.</summary>
		public IReadOnlyList<string> ItemIds => Leaves(Root).OfType<DockTabs>().SelectMany(t => t.Ids).ToList();

		/// <summary>Every set of tabs with an item that shows now.</summary>
		public IReadOnlyList<DockTabs> Shown => Leaves(Root).OfType<DockTabs>().Where(t => ShownIn(t).Any()).ToList();

		/// <summary>The set of tabs the item is in, or null.</summary>
		public DockTabs? TabsOf(string itemId) => Leaves(Root).OfType<DockTabs>().FirstOrDefault(t => t.Ids.Contains(itemId));

		/// <summary>The ids in a set of tabs that show now, in tab order.</summary>
		public IEnumerable<string> ShownIn(DockTabs tabs) => tabs is DockBackground && !IsCenterOpen ? [] : tabs.Ids.Where(_shows);

		/// <summary>The center shows its items, or nothing, not the app's background (<see cref="DockBackground"/>).</summary>
		public bool IsCenterOpen => _isCenterOpen();

		/// <summary>True if the item's place is in the center while the app's background shows there. Docked, it is out of sight until the
		/// background is a section again.</summary>
		public bool IsWaiting(string itemId) => !IsCenterOpen && TabsOf(itemId) is DockBackground;

		/// <summary>True if the item's place is in the center.</summary>
		public bool IsInCenter(string itemId) => TabsOf(itemId) is DockBackground;

		/// <summary>The item in front in a set of tabs, or null if none of them shows.</summary>
		public string? ActiveIn(DockTabs tabs) =>
			ShownIn(tabs).Contains(tabs.ActiveId) ? tabs.ActiveId : ShownIn(tabs).FirstOrDefault();

		/// <summary>True if the item's own view is on screen here: docked, in front of its tabs, and not shut to its title row.</summary>
		public bool IsOpen(string itemId) =>
			_shows(itemId) && TabsOf(itemId) is { } tabs && ActiveIn(tabs) == itemId && !IsShutNow(tabs);

		/// <summary>True if only its title row shows. Alone in its stack it shows whole, shut or not.</summary>
		internal bool IsShutNow(DockTabs tabs) =>
			tabs.Parent is { } parent && IsShutIn(parent, tabs) && ShownParts(parent).Count > 1;

		/// <summary>True if the part is shut to its title row.</summary>
		internal bool IsShutIn(DockSplitNode split, DockNode part) => part is DockTabs { IsShut: true } && CanShutIn(split, part);

		/// <summary>True if the user dragged the part under the least height. A compact one goes down to its own.</summary>
		internal bool IsSmallIn(DockSplitNode split, DockNode part) => part is DockTabs { IsSmall: true } && CanShutIn(split, part);

		/// <summary>True if the part can shut to its title row, so in a stack. Not the center, nor one with an item that has its own
		/// least size, nor a compact one, which has no title row to shut to.</summary>
		internal bool CanShutIn(DockSplitNode split, DockNode part) =>
			!split.IsRow && part is DockTabs and not DockBackground && !IsOpenRoom(part) && CompactOf(part) is null && LeastOf(part) == default;

		/// <summary>The largest of the least sizes that the items showing in the part have themselves. 0 = none has.</summary>
		internal DockLeast LeastOf(DockNode part)
		{
			if (part is not DockTabs tabs) return default;
			var own = ShownIn(tabs).Select(_leastOf).OfType<DockLeast>().ToList();
			return own.Count == 0 ? default : new DockLeast(own.Max(l => l.Width), own.Max(l => l.Height));
		}

		/// <summary>How thin the part gets, or null if it is not one compact item without tabs.</summary>
		internal DockCompact? CompactOf(DockNode part) => part is DockTabs tabs and not DockBackground && ShownIn(tabs).Take(2).ToList() is [var id] ? _compactOf(id) : null;

		internal bool HasLeast(string itemId) => _leastOf(itemId) is not null;

		/// <summary>The item's own <see cref="DockItem.Compact"/>.</summary>
		internal DockCompact? CompactOf(string itemId) => _compactOf(itemId);

		// -- MOVING ITEMS --

		/// <summary>True if docking the item there would do something. False for a target that is not in the tree, the center of the
		/// window, or of the background while it is one, and an item against itself. An item that floats or is hidden can go back to the tabs it left.</summary>
		public bool CanDock(string itemId, DockTarget target) => CanDock([itemId], target);

		/// <summary>The same for several items that go there together, as one set of tabs or in an arrangement of their own
		/// (<see cref="DockGroup.Arrangement"/>), which cannot go among tabs.</summary>
		public bool CanDock(IReadOnlyList<string> itemIds, DockTarget target, DockNodeState? arrangement = null)
		{
			if (arrangement is not null && target.Side == DockSide.Center) return false;
			if (itemIds.Count == 0 || itemIds.Any(string.IsNullOrWhiteSpace)) return false;
			switch (target.Kind)
			{
				case DockTargetKind.Item:
					if (TabsOf(target.ItemId) is not { } tabs || IsWaiting(target.ItemId)) return false;
					// With tabs, one that is not among them already has to join. Beside them, one has to stay behind.
					return target.Side == DockSide.Center
						? !itemIds.Contains(target.ItemId) && itemIds.Any(id => !tabs.Ids.Contains(id) || !_shows(id))
						: StaysWithout(tabs, itemIds);
				case DockTargetKind.Background:
					return Background is { } center
						&& (target.Side != DockSide.Center || IsCenterOpen && itemIds.Any(id => !center.Ids.Contains(id) || !_shows(id)));
				case DockTargetKind.Room:
					return RoomAt(target.RoomIndex) is { } room && IsOpenRoom(room);
				default:
					return target.Side != DockSide.Center && Leaves(Root).Any(l => StaysWithout(l, itemIds));
			}
		}

		// Whether something is left there once these are gone. The center always is.
		private static bool StaysWithout(DockNode leaf, IReadOnlyList<string> itemIds) =>
			leaf is DockBackground || leaf is DockTabs tabs && tabs.Ids.Any(id => !itemIds.Contains(id));

		/// <summary>Gives the item this place, taking it from the one it had. Against an item it takes half of that item's room; at
		/// the window's edge or beside the background, <see cref="EdgePart"/> of the window, or as thin as it gets if it is <see cref="DockItem.Compact"/>. Moves its place only:
		/// <see cref="DockLayout.Dock"/> also docks the item itself.</summary>
		/// <returns>False if <see cref="CanDock"/> is false, and nothing changed.</returns>
		public bool Dock(string itemId, DockTarget target) => Dock([itemId], itemId, target);

		/// <summary>The same for several items, as one set of tabs in this order, or in an arrangement of their own.</summary>
		/// <param name="itemIds">The items.</param>
		/// <param name="activeId">The one of them in front.</param>
		/// <param name="target">Where.</param>
		/// <param name="arrangement">How they sit beside each other. Null = one set of tabs.</param>
		public bool Dock(IReadOnlyList<string> itemIds, string activeId, DockTarget target, DockNodeState? arrangement = null)
		{
			if (!CanDock(itemIds, target, arrangement)) return false;
			Move(itemIds, activeId, target, arrangement);
			Changed?.Invoke(this, EventArgs.Empty);
			return true;
		}

		private void Move(IReadOnlyList<string> itemIds, string activeId, DockTarget target, DockNodeState? arrangement)
		{
			// The leaf docked against outlives the tidying: that only takes out empty tabs and needless splits.
			DockNode? against = target.Kind switch
			{
				DockTargetKind.Item => TabsOf(target.ItemId),
				DockTargetKind.Background => Background,
				DockTargetKind.Room => RoomAt(target.RoomIndex),
				_ => null,
			};
			var hadCenter = Background is { } filled && ShownIn(filled).Any();
			foreach (var id in itemIds) TakeOut(id);
			Tidy(joinRooms: false); // the target may be one
			against ??= Root!;

			if (target.Side == DockSide.Center)
			{
				var tabs = (DockTabs)against;
				tabs.Ids.AddRange(itemIds);
				tabs.ActiveId = activeId;
				tabs.IsShut = tabs.IsSmall = false;
			}
			else
			{
				bool isRow = target.Side is DockSide.Left or DockSide.Right;
				bool isThin = arrangement is null && itemIds.Count == 1 && _compactOf(itemIds[0])?.GetsThin(isRow) == true;
				double part = target.Kind switch
				{
					DockTargetKind.Item => Math.Clamp(target.Part ?? 0.5, 0.01, 0.99),
					_ when isThin => LeastShare,
					DockTargetKind.Room => Math.Clamp(target.Part ?? 0.5, 0.01, 0.99),
					DockTargetKind.Background => Math.Min(0.9, Math.Min(0.5, EdgePart / PartOfWindow(against, isRow)) * Lent(against, isRow)),
					_ => EdgePart,
				};
				var added = Build(arrangement?.Only(itemIds.Contains), new(), [true]);
				if (added is null)
				{
					var tabs = new DockTabs { ActiveId = activeId };
					tabs.Ids.AddRange(itemIds);
					added = tabs;
				}
				if (target.Kind == DockTargetKind.Window && against is DockSplitNode split && split.IsRow == isRow)
				{
					// The window is already cut this way: one more part at its end. The background makes the room if it has it, or else
					// they all do, in proportion.
					added.Share = SharesIn(split) * part;
					if (KeeperOf(split) is { } keeper && keeper.Share > added.Share * 1.5) keeper.Share -= added.Share;
					else added.Share /= 1 - part;
					split.Insert(target.Side is DockSide.Left or DockSide.Top ? 0 : split.ChildList.Count, added);
				}
				else
				{
					PutBeside(against, added, target.Side, part, 1 - part);
				}
			}
			// What was in the center left it: the room it had opened is the center's again.
			if (hadCenter && IsCenterOpen && Background is { } center && !ShownIn(center).Any()) TakeRoomBeside(center);
			Tidy();
		}

		/// <summary>Brings an item to the front of its tabs.</summary>
		public void Activate(string itemId)
		{
			if (TabsOf(itemId) is not { } tabs || tabs.ActiveId == itemId) return;
			tabs.ActiveId = itemId;
			Changed?.Invoke(this, EventArgs.Empty);
		}

		/// <summary>Moves a tab to where another one of the same tabs is.</summary>
		public void MoveTab(string itemId, string toPlaceOf)
		{
			if (TabsOf(itemId) is { } tabs && DockTabOrder.Move(tabs.Ids, itemId, toPlaceOf)) Changed?.Invoke(this, EventArgs.Empty);
		}

		/// <summary>Shuts an item, and what is tabbed with it, to its title row, or opens it at the size it had.</summary>
		public void SetShut(string itemId, bool isShut)
		{
			if (TabsOf(itemId) is not { } tabs || tabs.IsShut == isShut || tabs is DockBackground) return;
			tabs.IsShut = isShut;
			Changed?.Invoke(this, EventArgs.Empty);
		}

		// -- PLACES --

		/// <summary>Works out where everything goes in a window of this size. Nothing is changed.</summary>
		public DockArrangement Arrange(double width, double height, DockMetrics metrics) =>
			DockArranger.Arrange(this, new DockRect(0, 0, width, height), metrics);

		/// <summary>Where the item would land if it were docked there, for a guide to show before the user lets go. Null if it
		/// cannot dock there. Nothing is changed.</summary>
		public DockRect? Preview(string itemId, DockTarget target, double width, double height, DockMetrics metrics) =>
			Preview([itemId], target, width, height, metrics);

		/// <summary>The same for several items that go there together: the room of all of them.</summary>
		public DockRect? Preview(IReadOnlyList<string> itemIds, DockTarget target, double width, double height, DockMetrics metrics, DockNodeState? arrangement = null)
		{
			if (!CanDock(itemIds, target, arrangement)) return null;
			var tryOut = new DockTree(id => itemIds.Contains(id) || _shows(id), compactOf: _compactOf, leastOf: _leastOf, isCenterOpen: _isCenterOpen)
			{
				Root = Build(Save(), new(), new()),
			};
			tryOut.Move(itemIds, itemIds[0], target, arrangement);
			var rects = tryOut.Arrange(width, height, metrics).Cells.Where(c => c.Tabs.Ids.Any(itemIds.Contains)).Select(c => c.Rect).ToList();
			double left = rects.Min(r => r.X), top = rects.Min(r => r.Y);
			return new DockRect(left, top, rects.Max(r => r.X + r.Width) - left, rects.Max(r => r.Y + r.Height) - top);
		}

		/// <summary>Starts dragging a line of the arrangement on screen now. Make a new one for every press.</summary>
		public DockLineDrag BeginDrag(DockLine line) => new(this, line);

		/// <summary>The snap sizes of every item that shows in this part.</summary>
		internal IEnumerable<DockSnaps> SnapsIn(DockNode node) => Leaves(node).OfType<DockTabs>().SelectMany(ShownIn).Select(_snapsOf).Distinct();

		internal void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

		// -- SAVING --

		/// <summary>The arrangement as data to store, or null while the tree is empty.</summary>
		public DockNodeState? Save() => Root is null ? null : ToState(Root);

		/// <summary>
		/// Replaces the arrangement with a saved one. Items that have a place now but none in the saved one stay as near as they
		/// can to what is beside them now. Damaged parts are dropped rather than thrown, and nothing usable changes nothing.
		/// </summary>
		public void Load(DockNodeState? state)
		{
			if (Replace(state, Save())) Changed?.Invoke(this, EventArgs.Empty);
		}

		/// <summary>
		/// The arrangement the app starts with and <see cref="DockLayoutSet.Reset"/> goes back to. An empty tree takes it now. Otherwise only the
		/// items missing from the tree are added, where this has them, so it works before and after <see cref="Load"/>, and an item new
		/// in this version of the app finds its place in an old saved arrangement. Raises nothing: it is not the user's change.
		/// </summary>
		public void SetDefault(DockNodeState state)
		{
			_default = state ?? throw new ArgumentNullException(nameof(state));
			Replace(Save() ?? state, state);
		}

		/// <summary><see cref="SetDefault"/>'s arrangement with only these items in it, or null if there is none.</summary>
		internal DockNodeState? DefaultOnly(Func<string, bool> which) => _default?.Only(which);

		private bool Replace(DockNodeState? state, DockNodeState? missingFrom)
		{
			if (state is null || Build(state, new(), _hasBackground ? [] : [true]) is not { } root) return false;
			Root = root;
			Tidy();
			if (missingFrom is not null && Build(missingFrom, new(), new()) is { } from) AddMissing(from);
			GiveBackLeftOut(Root);
			return true;
		}

		// Room that was left out and that no item came back for goes to the background, as it does while an item is only hidden. Without
		// this the other parts would share it, and a side would come back wider than it was left.
		private static void GiveBackLeftOut(DockNode? node)
		{
			if (node is not DockSplitNode split) return;
			if (split.LeftOut > 0 && KeeperOf(split) is { } keeper) keeper.Share += split.LeftOut;
			split.LeftOut = 0;
			foreach (var child in split.ChildList) GiveBackLeftOut(child);
		}

		/// <summary>Replaces the whole arrangement. Raises nothing.</summary>
		internal void Put(DockNodeState state) => Replace(state, null);

		/// <summary>Takes an item's place away. Raises nothing.</summary>
		internal void Remove(string itemId)
		{
			TakeOut(itemId);
			Tidy();
		}

		private static DockNodeState ToState(DockNode node) => node switch
		{
			DockSplitNode split => new DockNodeState
			{
				Kind = split.IsRow ? DockNodeKind.Row : DockNodeKind.Column,
				Share = split.Share,
				Children = split.ChildList.Select(ToState).ToList(),
				LeftOutShare = KeeperOf(split) is null ? null : 0,
			},
			DockBackground center => DockNodeState.Background(center.Share) with
			{
				ItemIds = center.Ids.Count == 0 ? null : center.Ids.ToList(),
				ActiveId = center.Ids.Count == 0 ? null : center.ActiveId,
			},
			DockTabs tabs => new DockNodeState
			{
				Kind = DockNodeKind.Tabs,
				Share = tabs.Share,
				ItemIds = tabs.Ids.ToList(),
				ActiveId = tabs.ActiveId,
				IsShut = tabs.IsShut,
				IsSmall = tabs.IsSmall,
				IsRoom = tabs.IsRoom,
			},
			_ => throw new ArgumentException("Not a part of a tree.", nameof(node)),
		};

		// Data to nodes, dropping what makes no sense: a settings file can be edited by hand or written by another version. Each id,
		// and the background, is taken once. ids and backgrounds hold what has been seen.
		private static DockNode? Build(DockNodeState? state, HashSet<string> ids, HashSet<bool> backgrounds)
		{
			if (state is null) return null;
			DockNode node;
			switch (state.Kind)
			{
				case DockNodeKind.Background when backgrounds.Add(true):
					var center = new DockBackground { ActiveId = state.ActiveId ?? "" };
					center.Ids.AddRange((state.ItemIds ?? new()).Where(id => !string.IsNullOrWhiteSpace(id) && ids.Add(id)));
					node = center;
					break;
				case DockNodeKind.Tabs:
					var tabs = new DockTabs { ActiveId = state.ActiveId ?? "", IsShut = state.IsShut, IsSmall = state.IsSmall, IsRoom = state.IsRoom };
					tabs.Ids.AddRange((state.ItemIds ?? new()).Where(id => !string.IsNullOrWhiteSpace(id) && ids.Add(id)));
					if (tabs.Ids.Count == 0 && !tabs.IsRoom) return null;
					if (!tabs.Ids.Contains(tabs.ActiveId)) tabs.ActiveId = tabs.Ids.FirstOrDefault() ?? "";
					node = tabs;
					break;
				case DockNodeKind.Row or DockNodeKind.Column:
					var split = new DockSplitNode(state.Kind == DockNodeKind.Row);
					foreach (var child in state.Children ?? new())
					{
						if (Build(child, ids, backgrounds) is { } built) split.Insert(split.ChildList.Count, built);
					}
					if (split.ChildList.Count == 0) return null;
					if (state.LeftOutShare is { } leftOut && double.IsFinite(leftOut) && leftOut > 0 && KeeperOf(split) is not null) split.LeftOut = leftOut;
					node = split;
					break;
				default:
					return null;
			}
			node.Share = double.IsFinite(state.Share) && state.Share > 0 ? state.Share : 1;
			return node;
		}

		// -- THE INSIDE --

		internal DockBackground? Background => Leaves(Root).OfType<DockBackground>().FirstOrDefault();

		// The tabs and the center, in order.
		private static IEnumerable<DockNode> Leaves(DockNode? node) => node switch
		{
			null => Enumerable.Empty<DockNode>(),
			DockSplitNode split => split.ChildList.SelectMany(Leaves),
			_ => new[] { node },
		};

		/// <summary>True if any of it takes room now.</summary>
		internal bool Shows(DockNode node) => Leaves(node).Any(l => l is DockBackground || IsOpenRoom(l) || l is DockTabs tabs && ShownIn(tabs).Any());

		/// <summary>The parts of a split that take room now.</summary>
		internal List<DockNode> ShownParts(DockSplitNode split) => split.ChildList.Where(Shows).ToList();

		private List<DockNode> ShownOrAll(DockSplitNode split) => ShownParts(split) is { Count: > 0 } shown ? shown : split.ChildList;

		// The part of a split that holds the background, which gets the room of the ones that do not show. Null = none does.
		private static DockNode? KeeperOf(DockSplitNode split) => split.ChildList.FirstOrDefault(c => Leaves(c).Any(l => l is DockBackground));

		/// <summary>The parts of a split that do not show, when their room goes to the one with the background.</summary>
		internal List<DockNode> AbsentIn(DockSplitNode split) =>
			KeeperOf(split) is null ? new() : split.ChildList.Where(c => !Shows(c)).ToList();

		/// <summary>The share a part that shows takes now: its own, and for the one with the background the absent ones' too.</summary>
		internal double ShareNow(DockSplitNode split, DockNode part) =>
			part.Share + (KeeperOf(split) == part ? SharesOf(AbsentIn(split)) : 0);

		// What the parts that show share between them now.
		private double SharesIn(DockSplitNode split) => SharesOf(KeeperOf(split) is null ? ShownOrAll(split) : split.ChildList);

		// How much more room a part has now than its own share gives it.
		private double Lent(DockNode part, bool isRow) =>
			part.Parent is { } split && split.IsRow == isRow ? ShareNow(split, part) / part.Share : 1;

		private static double SharesOf(IEnumerable<DockNode> nodes) => nodes.Sum(n => n.Share);

		// How much of the window's width (or height) a part takes, going by the shares alone.
		private double PartOfWindow(DockNode node, bool isRow)
		{
			double part = 1;
			for (var n = node; n.Parent is { } split; n = split)
			{
				if (split.IsRow != isRow) continue;
				part *= KeeperOf(split) is null ? n.Share / SharesOf(ShownOrAll(split).Append(n).Distinct()) : ShareNow(split, n) / SharesIn(split);
			}
			return part;
		}

		private void TakeOut(string itemId)
		{
			if (TabsOf(itemId) is not { } tabs) return;
			var at = tabs.Ids.IndexOf(itemId);
			tabs.Ids.RemoveAt(at);
			if (tabs.ActiveId == itemId && tabs.Ids.Count > 0) tabs.ActiveId = tabs.Ids[Math.Min(at, tabs.Ids.Count - 1)];
			if (tabs.Ids.Count == 0) tabs.IsShut = tabs.IsSmall = false; // an open room is neither
		}

		// Puts a new part beside another, cutting up the room that one had by the two shares given.
		private void PutBeside(DockNode against, DockNode added, DockSide side, double addedPart, double againstPart)
		{
			bool isRow = side is DockSide.Left or DockSide.Right;
			bool first = side is DockSide.Left or DockSide.Top;
			var room = against.Share;
			if (against.Parent is { } parent && parent.IsRow == isRow)
			{
				added.Share = room * addedPart;
				against.Share = room * againstPart;
				parent.LeftOut = Math.Max(0, parent.LeftOut - (added.Share + against.Share - room)); // it is back in the room it left
				parent.Insert(parent.ChildList.IndexOf(against) + (first ? 0 : 1), added);
				return;
			}
			var split = new DockSplitNode(isRow);
			Swap(against, split);
			split.Share = room;
			added.Share = addedPart;
			against.Share = againstPart;
			split.Insert(0, against);
			split.Insert(first ? 0 : 1, added);
		}

		private void Swap(DockNode old, DockNode with)
		{
			with.Parent = old.Parent;
			if (old.Parent is { } parent) parent.ChildList[parent.ChildList.IndexOf(old)] = with;
			else Root = with;
			old.Parent = null;
		}

		// Takes out empty tabs, splits of one, and a split inside another that cuts the same way.
		private void Tidy(bool joinRooms = true)
		{
			Root = Root is null ? null : Tidied(Root, joinRooms);
			if (Root is not null) Root.Parent = null;
		}

		private DockNode? Tidied(DockNode node, bool joinRooms)
		{
			if (node is DockTabs tabs) return IsNothing(tabs) ? null : tabs;
			if (node is not DockSplitNode split) return node;

			var gone = split.ChildList.Where(IsNothing).ToList();
			if (KeeperOf(split) is { } keeper) keeper.Share += SharesOf(gone);
			var parts = split.ChildList.Select(c => Tidied(c, joinRooms)).OfType<DockNode>().ToList();
			split.ChildList.Clear();
			foreach (var part in parts)
			{
				if (part is DockSplitNode inner && inner.IsRow == split.IsRow)
				{
					// Its parts join this split, sharing out the room it had.
					var each = inner.Share / (SharesIn(inner) + inner.LeftOut);
					split.LeftOut += inner.LeftOut * each;
					foreach (var child in inner.ChildList.ToList())
					{
						child.Share *= each;
						split.Insert(split.ChildList.Count, child);
					}
				}
				else
				{
					split.Insert(split.ChildList.Count, part);
				}
			}
			if (joinRooms) JoinRooms(split);
			if (split.ChildList.Count > 1) return split;
			if (split.ChildList.Count == 0) return null;
			split.ChildList[0].Share = split.Share;
			return split.ChildList[0];
		}

		// Gives every item (and the background) that another arrangement has and this one lacks a place like the one it has there.
		private void AddMissing(DockNode from)
		{
			foreach (var leaf in Leaves(from).ToList())
			{
				if (leaf is DockBackground center)
				{
					if (Background is null) AddLike(leaf, new DockBackground());
					if (Background is not { } here) continue;
					here.Ids.AddRange(center.Ids.Where(id => !Contains(id)));
					if (!here.Ids.Contains(here.ActiveId)) here.ActiveId = here.Ids.Contains(center.ActiveId) ? center.ActiveId : "";
					continue;
				}
				var tabs = (DockTabs)leaf;
				foreach (var id in tabs.Ids)
				{
					if (Contains(id)) continue;
					if (tabs.Ids.Select(TabsOf).FirstOrDefault(t => t is not null) is { } together)
					{
						together.Ids.Add(id);
						continue;
					}
					var added = new DockTabs { ActiveId = id, IsShut = tabs.IsShut, IsSmall = tabs.IsSmall };
					added.Ids.Add(id);
					AddLike(leaf, added);
				}
			}
			Tidy();
		}

		// Finds the nearest thing beside "like" in its own arrangement that is here too, and goes on the same side of it with
		// the same proportion. From the inside out, so a stack is kept together if any of it is here.
		private void AddLike(DockNode like, DockNode added)
		{
			for (var n = like; n.Parent is { } split; n = split)
			{
				var at = split.ChildList.IndexOf(n);
				foreach (var beside in split.ChildList.Where(c => c != n).OrderBy(c => Math.Abs(split.ChildList.IndexOf(c) - at)))
				{
					if (AllHere(Leaves(beside).Select(Here).OfType<DockNode>().ToList()) is not { } here) continue;
					bool first = at < split.ChildList.IndexOf(beside);
					PutBeside(here, added, (split.IsRow, first) switch
					{
						(true, true) => DockSide.Left,
						(true, false) => DockSide.Right,
						(false, true) => DockSide.Top,
						_ => DockSide.Bottom,
					}, n.Share / beside.Share, 1);
					return;
				}
			}
			PutBeside(Root!, added, DockSide.Right, EdgePart, 1 - EdgePart); // nothing in common: at the edge
		}

		// The smallest part that holds all of these, so what sat along a whole group goes along all of it again. Null for none.
		private static DockNode? AllHere(List<DockNode> leaves)
		{
			var part = leaves.FirstOrDefault();
			while (part is not null && !leaves.All(Leaves(part).Contains)) part = part.Parent;
			return part;
		}

		private DockNode? Here(DockNode leaf) => leaf is DockTabs tabs and not DockBackground
			? tabs.Ids.Select(TabsOf).FirstOrDefault(t => t is not null)
			: Background;
	}
}
