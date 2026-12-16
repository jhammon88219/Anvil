using System;

namespace Anvil.Models
{
	/// <summary>
	/// Where the user left one of the separate windows (Settings, Atlas...): its VISIBLE frame in screen pixels while not
	/// maximized, and whether it was maximized. Saved per window id in <c>AppSettings.WindowPlacements</c>; written and
	/// read by the app's WindowManager.
	/// </summary>
	/// <remarks>Never saved minimized: a window that was minimized reopens at the size it had before.</remarks>
	public sealed record SavedWindowPlacement(int X, int Y, int Width, int Height, bool IsMaximized)
	{
		/// <summary>The strip along the top that you drag a window by, in pixels.</summary>
		public const int TitleBandHeight = 32;

		// How much of that strip must be on the screen to grab it.
		private const int MinGrabWidth = 120;

		// Smaller than this is a broken or hand-edited value, not a size anyone picked.
		private const int MinSize = 100;

		/// <summary>True when the window can be grabbed by its title strip on a screen with these edges (pixels). False means
		/// opening it there would lose it: the screen is gone, or its resolution shrank.</summary>
		public bool IsReachableOn(int left, int top, int right, int bottom)
		{
			if (Width < MinSize || Height < MinSize) { return false; }
			var shownWidth = Math.Min(X + Width, right) - Math.Max(X, left);
			return shownWidth >= Math.Min(Width, MinGrabWidth) && Y >= top && Y + TitleBandHeight <= bottom;
		}
	}
}
