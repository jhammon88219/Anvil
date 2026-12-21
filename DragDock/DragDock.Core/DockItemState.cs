namespace DragDock
{
	/// <summary>Where a dock item is right now.</summary>
	/// <remarks>The numbers are saved in an app's settings (see <see cref="DockLayoutState"/>), so never renumber them.</remarks>
	public enum DockItemState
	{
		/// <summary>In its home slot inside the app's window.</summary>
		Docked = 0,

		/// <summary>In its own floating window.</summary>
		Floating = 1,

		/// <summary>Not shown anywhere. Showing it again puts it back where it was (docked or floating).</summary>
		Hidden = 2,
	}
}
