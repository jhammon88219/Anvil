namespace DragDock
{
	/// <summary>
	/// A floating window's outer frame on the screen, in physical pixels (the units Windows positions windows in).
	/// </summary>
	/// <remarks>
	/// The WinUI side writes this as the user moves or sizes a floating window, and reads it back to reopen the window
	/// in the same spot. Core never interprets the numbers: checking that the spot is still on a screen is the WinUI
	/// side's job, because only it can see the monitors.
	/// </remarks>
	public sealed record DockItemBounds(int X, int Y, int Width, int Height);
}
