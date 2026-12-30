namespace DragDock
{
	/// <summary>
	/// The room a section's view has, and how big the whole section is with it. An app picks what a view shows by either: by the section's
	/// size where that is what it was drawn for (and what the section snaps to, <see cref="DockSnaps"/>), by the view's own where something
	/// has to fit.
	/// </summary>
	/// <remarks>
	/// The section's size is counted from the view's: with its title row or its grip, but never its tabs. So one with tabs, or one that has
	/// a floating window to itself, shows the same as an ordinary section whose view is as big.
	/// </remarks>
	/// <param name="Shape">The form the section has now.</param>
	/// <param name="Width">How wide the view is.</param>
	/// <param name="Height">How high.</param>
	public readonly record struct DockViewSize(DockShape Shape, double Width, double Height)
	{
		/// <summary>What the title row takes, with the frame's line over it.</summary>
		public const double TitleRoom = 32;

		/// <summary>What the grip of a strip or a column takes, from the frame's outside to the view.</summary>
		public const double GripRoom = 24;

		/// <summary>What the frame's line takes at a side that has neither.</summary>
		public const double LineRoom = 1;

		/// <summary>It has no title row, and its grip is at the left end.</summary>
		public bool IsStrip => Shape == DockShape.Strip;

		/// <summary>How wide the whole section is.</summary>
		public double SectionWidth => Width + RoomAcross(Shape);

		/// <summary>How high.</summary>
		public double SectionHeight => Height + RoomDown(Shape);

		/// <summary>The view of a whole section of this size.</summary>
		public static DockViewSize In(DockShape shape, double sectionWidth, double sectionHeight) =>
			new(shape, sectionWidth - RoomAcross(shape), sectionHeight - RoomDown(shape));

		/// <summary>How high a section with a title row has to be for its view to be this high.</summary>
		public static double SectionHeightFor(double viewHeight) => viewHeight + RoomDown(DockShape.Section);

		private static double RoomAcross(DockShape shape) => (shape == DockShape.Strip ? GripRoom : LineRoom) + LineRoom;

		private static double RoomDown(DockShape shape) => shape switch
		{
			DockShape.Section => TitleRoom,
			DockShape.Column => GripRoom,
			_ => LineRoom,
		} + LineRoom;
	}
}
