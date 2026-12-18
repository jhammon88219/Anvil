using Anvil.Models;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>
	/// Models/Theme/AcrylicLayers (2026-12-18): the colors that make AcrylicStandInBrush look like WinUI's acrylic. The
	/// expected numbers are worked out by hand from WinUI's recipe, not read back from the code.
	/// </summary>
	public class AcrylicLayersTests
	{
		[Fact]
		public void The_loading_screens_tint_gives_the_same_two_layers_as_WinUI()
		{
			var layers = AcrylicLayers.For(new AcrylicColor(255, 0x08, 0x0A, 0x0E), 0.78);
			Assert.Equal(new AcrylicColor(213, 18, 23, 32), layers.Luminosity);   // lifted to 12.5% bright, 84% strong
			Assert.Equal(new AcrylicColor(178, 0x08, 0x0A, 0x0E), layers.Tint);    // 78% eased to 70%
		}

		[Fact]
		public void White_is_held_off_full_brightness_and_its_tint_is_thinned_most()
		{
			var layers = AcrylicLayers.For(new AcrylicColor(255, 255, 255, 255), 0.5);
			Assert.Equal(new AcrylicColor(151, 246, 246, 246), layers.Luminosity);
			Assert.Equal(new AcrylicColor(57, 255, 255, 255), layers.Tint);
		}

		[Fact]
		public void A_strong_color_keeps_its_hue_and_a_full_tint_never_passes_opaque()
		{
			var layers = AcrylicLayers.For(new AcrylicColor(255, 0, 0, 200), 1);
			Assert.Equal(new AcrylicColor(255, 0, 0, 200), layers.Luminosity);
			Assert.Equal(new AcrylicColor(230, 0, 0, 200), layers.Tint);           // 90%, the most WinUI allows
		}
	}
}
