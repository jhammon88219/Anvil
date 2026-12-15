namespace NativeMaps.WinUI
{
	/// <summary>
	/// TEMPORARY (2026-12-15, Anvil's docs/bugs.md U18, "watches glitch while zooming"): one line per drawn frame and per
	/// tile cache event, for an app to write to a file. Nothing is written or counted while <see cref="Sink"/> is null.
	/// To remove it: delete this file and every line the compiler then complains about (all marked "zoom trace").
	/// </summary>
	public static class MapTrace
	{
		/// <summary>Where the lines go; null (the default) = tracing is off. Called on the UI thread, so it must be quick.</summary>
		public static Action<string>? Sink { get; set; }
	}
}
