// ===== PAINT RULES MORE THAN ONE OVERLAY SHARES =====

using Microsoft.UI.Xaml;

namespace Anvil.Map
{
	/// <summary>Paint rules shared by several overlays.</summary>
	public static class MapOverlayPaint
	{
		/// <summary>Whether the app is in its light theme, for the overlay colours that follow it (the page's theme CSS).</summary>
		public static bool IsLightTheme(FrameworkElement host) => host.ActualTheme == ElementTheme.Light;
	}
}
