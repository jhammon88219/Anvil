using System;
using System.Collections.Generic;

namespace DragDock
{
	/// <summary>A width or height, in px or as a part of the window.</summary>
	/// <param name="Value">How many px, or which part of 1.</param>
	/// <param name="IsPartOfWindow">True = a part of the window, so it follows the window's size.</param>
	public readonly record struct DockSize(double Value, bool IsPartOfWindow)
	{
		/// <summary>This many of the units the app gives <see cref="DockTree.Arrange"/> (logical px).</summary>
		public static DockSize Px(double px) => new(px, false);

		/// <summary>This part of the window's width or height: 0.25 = a quarter.</summary>
		public static DockSize Part(double part) => new(part, true);

		internal double In(double window) => IsPartOfWindow ? Value * window : Value;
	}

	/// <summary>
	/// The sizes a docked item takes hold at while the user drags a line beside it. Every size in between still works: these only
	/// catch the line when it comes near.
	/// </summary>
	/// <remarks>
	/// <para>
	/// THE APP PICKS THEM: <see cref="DockLayout.Snaps"/> for every item, and <see cref="DockItem.Snaps"/> for one that needs its own.
	/// Neither is saved, so an app can change them at any time, also from a setting of its own.
	/// </para>
	/// <para>
	/// BOTH SIDES OF THE LINE count, and the nearest size wins. A stack side by side with something else takes the widths of every item
	/// in it. Heights include the title row. The least sizes come first: a snap under one only reaches the least.
	/// </para>
	/// </remarks>
	/// <example><code>layout.Snaps = new DockSnaps { Widths = [DockSize.Px(388), DockSize.Part(0.25)], Heights = [DockSize.Part(0.5)] };</code></example>
	public sealed class DockSnaps
	{
		/// <summary>No snapping.</summary>
		public static DockSnaps None { get; } = new();

		/// <summary>The widths, in any order. Empty = widths do not snap.</summary>
		public IReadOnlyList<DockSize> Widths { get; init; } = Array.Empty<DockSize>();

		/// <summary>The heights, in any order. Empty = heights do not snap.</summary>
		public IReadOnlyList<DockSize> Heights { get; init; } = Array.Empty<DockSize>();

		/// <summary>How near the line must come, in the same units as <see cref="DockSize.Px"/>.</summary>
		public double Distance { get; init; } = 10;
	}
}
