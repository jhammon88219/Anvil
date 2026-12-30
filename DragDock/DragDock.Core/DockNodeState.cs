using System;
using System.Collections.Generic;
using System.Linq;

namespace DragDock
{
	/// <summary>What a <see cref="DockNodeState"/> is. The numbers are saved: never change them.</summary>
	public enum DockNodeKind
	{
		Background = 0,
		Tabs = 1,
		Row = 2,
		Column = 3,
	}

	/// <summary>
	/// A <see cref="DockTree"/> or a part of one as plain data: what an app saves, and how it writes down the arrangement it starts with.
	/// </summary>
	/// <example>
	/// Two items stacked on the left of the background, a fifth of the window wide:
	/// <code>DockNodeState.Row(DockNodeState.Column(1, DockNodeState.Tabs(1, "a"), DockNodeState.Tabs(1, "b")), DockNodeState.Background(4))</code>
	/// </example>
	/// <remarks>One type for every kind, not one each: a saved type name the app does not know would fail its whole settings file.</remarks>
	public sealed record DockNodeState
	{
		/// <summary>What it is. The properties below that do not belong to the kind are ignored.</summary>
		public DockNodeKind Kind { get; init; }

		/// <summary><see cref="DockNode.Share"/>.</summary>
		public double Share { get; init; } = 1;

		/// <summary>A row's or column's parts.</summary>
		public List<DockNodeState>? Children { get; init; }

		/// <summary>The ids of a set of tabs, and of the background's (<see cref="DockBackground"/>). Null = none.</summary>
		public List<string>? ItemIds { get; init; }

		/// <summary><see cref="DockTabs.ActiveId"/>.</summary>
		public string? ActiveId { get; init; }

		/// <summary><see cref="DockTabs.IsShut"/>.</summary>
		public bool IsShut { get; init; }

		/// <summary><see cref="DockTabs.IsSmall"/>.</summary>
		public bool IsSmall { get; init; }

		/// <summary><see cref="DockTabs.IsRoom"/>. Such a set of tabs may have no items.</summary>
		public bool IsRoom { get; init; }

		/// <summary>In a row or column that holds the background: the shares of parts it had that are not in <see cref="Children"/>, as
		/// their items are not this arrangement's. <see cref="DockTree.Load"/> gives that room to those items if they are still there, and
		/// to the background if not. Null = not noted, as in one saved by an older version.</summary>
		public double? LeftOutShare { get; init; }

		/// <summary>The background, with this share.</summary>
		public static DockNodeState Background(double share = 1) => new() { Kind = DockNodeKind.Background, Share = share };

		/// <summary>The background, with these items in the center, the first in front. They show while the app's own is a section too.</summary>
		public static DockNodeState Background(double share, params string[] itemIds) =>
			itemIds.Length == 0 ? Background(share) : Background(share) with { ItemIds = itemIds.ToList(), ActiveId = itemIds[0] };

		/// <summary>One item, or several as tabs with the first in front.</summary>
		public static DockNodeState Tabs(double share, params string[] itemIds) =>
			new() { Kind = DockNodeKind.Tabs, Share = share, ItemIds = itemIds.ToList(), ActiveId = itemIds.FirstOrDefault() };

		/// <summary>Parts side by side, left to right.</summary>
		public static DockNodeState Row(params DockNodeState[] children) => Row(1, children);

		/// <summary>Parts side by side, left to right, with this share.</summary>
		public static DockNodeState Row(double share, params DockNodeState[] children) =>
			new() { Kind = DockNodeKind.Row, Share = share, Children = children.ToList() };

		/// <summary>Parts one above the other, top to bottom, with this share.</summary>
		public static DockNodeState Column(double share, params DockNodeState[] children) =>
			new() { Kind = DockNodeKind.Column, Share = share, Children = children.ToList() };

		/// <summary>The ids of every item in it, in order.</summary>
		internal IEnumerable<string> AllIds =>
			Kind is DockNodeKind.Tabs or DockNodeKind.Background ? ItemIds ?? [] : (Children ?? new()).Where(c => c is not null).SelectMany(c => c.AllIds);

		/// <summary>True for the background, and a part that has it inside.</summary>
		internal bool HoldsBackground => Kind switch
		{
			DockNodeKind.Background => true,
			DockNodeKind.Tabs => false,
			_ => (Children ?? new()).Any(c => c is { HoldsBackground: true }),
		};

		// The one in front once only these are left: the same one, or the first if that is not among them.
		private string? FrontOf(List<string> left) => ActiveId is not null && left.Contains(ActiveId) ? ActiveId : left.FirstOrDefault();

		/// <summary>The same arrangement with only these items in it, or null if nothing is left.</summary>
		internal DockNodeState? Only(Func<string, bool> keep)
		{
			switch (Kind)
			{
				case DockNodeKind.Background:
					if (ItemIds is null) return this;
					var center = ItemIds.Where(keep).ToList();
					return this with { ItemIds = center.Count > 0 ? center : null, ActiveId = FrontOf(center) };
				case DockNodeKind.Tabs:
					var ids = (ItemIds ?? new()).Where(keep).ToList();
					return ids.Count == 0 && !IsRoom ? null : this with { ItemIds = ids, ActiveId = FrontOf(ids) };
				default:
					var children = new List<DockNodeState>();
					double leftOut = 0;
					foreach (var child in (Children ?? new()).OfType<DockNodeState>())
					{
						if (child.Only(keep) is { } kept) children.Add(kept);
						else leftOut += child.Share;
					}
					if (children.Count == 0) return null;
					return this with { Children = children, LeftOutShare = leftOut > 0 && HoldsBackground ? (LeftOutShare ?? 0) + leftOut : LeftOutShare };
			}
		}
	}
}
