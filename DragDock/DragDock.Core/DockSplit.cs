namespace DragDock
{
	/// <summary>
	/// The sizes behind a handle between two docked sections (DragDock.WinUI's DockSplitter): the section above it grows by
	/// what the one below gives up, and the other way round, as in Visual Studio. Heights are of a section's CONTENT, without
	/// its title row, which always shows. A height of 0 = shut to the title row.
	/// </summary>
	public static class DockSplit
	{
		/// <summary>Where a section dragged to a height stops: shut under half of its least height, or from its least up to
		/// the most there is room for.</summary>
		/// <param name="wanted">The height the pointer asks for. It can be below zero.</param>
		/// <param name="least">The smallest height worth showing.</param>
		/// <param name="most">The most there is room for (<see cref="Most"/>).</param>
		public static double Stop(double wanted, double least, double most) =>
			wanted < least / 2 ? 0 : Math.Clamp(wanted, least, Math.Max(least, most));

		/// <summary>The most a section can grow to: what it has, what its neighbour can give before it is at its least, and
		/// then what the rest of the pane can.</summary>
		public static double Most(double height, double neighbour, double neighbourLeast, double rest, double restLeast) =>
			height + Math.Max(0, neighbour - neighbourLeast) + Math.Max(0, rest - restLeast);

		/// <summary>The neighbour's height once the dragged section has changed. It gives until it is at its least (the rest of
		/// the pane gives the remainder), so only its own handle ever shuts it. A shut one stays shut.</summary>
		/// <param name="neighbour">Its height before the drag.</param>
		/// <param name="least">The smallest height worth showing.</param>
		/// <param name="change">How much the dragged section has grown since the drag began (negative = shrunk).</param>
		public static double Yield(double neighbour, double least, double change) =>
			neighbour <= 0 ? 0 : Math.Max(Math.Min(neighbour, least), neighbour - change);
	}
}
