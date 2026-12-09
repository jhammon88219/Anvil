// ===== PAINT RULES MORE THAN ONE OVERLAY SHARES =====

using System.Collections.Generic;
using Microsoft.UI.Xaml;

namespace Anvil.Map
{
	/// <summary>Paint rules shared by several overlays.</summary>
	public static class MapOverlayPaint
	{
		/// <summary>MapLibre's line-dasharray [2, 2]: the storm cells' past track and the outlook's previous issuance.</summary>
		public static readonly IReadOnlyList<float> Dashes2x2 = new float[] { 2, 2 };

		/// <summary>Whether the app is in its light theme, for the overlay colours that follow it (the page's theme CSS).</summary>
		public static bool IsLightTheme(FrameworkElement host) => host.ActualTheme == ElementTheme.Light;
	}
}
