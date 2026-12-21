namespace DragDock.WinUI
{
	/// <summary>
	/// DOCK TRACE (bolt-on, 2026-12-21): step-by-step lines for the crash inside Window.Close when docking. The library
	/// only raises the lines; the app decides where they go. To unhook: delete this file, every DockTrace line the build
	/// then names, and the app's sink.
	/// </summary>
	public static class DockTrace
	{
		/// <summary>Where the lines go. Null = off. Must write at once: the app can end on the next statement.</summary>
		public static Action<string>? Sink { get; set; }

		internal static void Write(string line) => Sink?.Invoke(line);
	}
}
