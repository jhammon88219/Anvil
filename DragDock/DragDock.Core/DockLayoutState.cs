using System.Collections.Generic;
using System.Linq;

namespace DragDock
{
	/// <summary>
	/// Everything about a <see cref="DockLayout"/> worth keeping between sessions, as plain data an app stores in its own
	/// settings. DragDock never picks a file or a place to save; the app does.
	/// </summary>
	/// <param name="Version">The shape of this data. Bump <see cref="CurrentVersion"/> if the shape ever changes, so old
	/// saved layouts can be recognised and converted.</param>
	/// <param name="Items">Each item's saved state, by item id.</param>
	public sealed record DockLayoutState(int Version, Dictionary<string, DockLayoutItemState> Items)
	{
		/// <summary>The version this build of DragDock writes.</summary>
		public const int CurrentVersion = 1;

		/// <summary>Where the docked items sit (<see cref="DockTree"/>). Null = the app does not use the tree, or saved this before
		/// there was one; loading it then leaves the tree alone.</summary>
		public DockNodeState? Tree { get; init; }

		/// <summary>The floating windows that hold several items (<see cref="DockFloats"/>). Null = none do.</summary>
		public List<DockFloatState>? Floats { get; init; }

		/// <summary>The same with nothing of this item in it.</summary>
		internal DockLayoutState Without(string itemId)
		{
			bool Stays(string id) => id != itemId;
			return this with
			{
				Items = Items.Where(i => Stays(i.Key)).ToDictionary(i => i.Key, i => i.Value),
				Tree = Tree?.Only(Stays),
				Floats = Floats?.OfType<DockFloatState>().Select(f => new DockFloatState
				{
					Tree = f.Tree?.Only(Stays),
					ItemIds = f.ItemIds?.Where(Stays).ToList(),
					ActiveId = f.ActiveId == itemId ? null : f.ActiveId,
				}).ToList(),
			};
		}
	}

	/// <summary>What one floating window holds, saved.</summary>
	public sealed record DockFloatState
	{
		/// <summary><see cref="DockFloat.Tree"/>.</summary>
		public DockNodeState? Tree { get; init; }

		/// <summary>Read only: what was saved before there was a <see cref="Tree"/>, the ids of one set of tabs.</summary>
		public List<string>? ItemIds { get; init; }

		/// <summary><see cref="DockFloat.ActiveId"/>.</summary>
		public string? ActiveId { get; init; }
	}

	/// <summary>One item's saved state.</summary>
	/// <param name="State">Where the item was: docked, floating or hidden.</param>
	/// <param name="ShownState">Where it goes when shown (docked or floating), which matters when it was saved hidden.</param>
	/// <param name="FloatingBounds">Its floating window's last frame, or null if it never floated.</param>
	public sealed record DockLayoutItemState(DockItemState State, DockItemState ShownState, DockItemBounds? FloatingBounds)
	{
		/// <summary><see cref="DockItem.FrozenStyle"/>. Null = none, also in what was saved before there was one.</summary>
		public string? FrozenStyle { get; init; }
	}
}
