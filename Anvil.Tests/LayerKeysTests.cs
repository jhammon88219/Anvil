using Anvil.Models;
using DragDock;
using Xunit;
using static Anvil.Models.LayerKeysForm;

namespace Anvil.Tests
{
	/// <summary>What a Layers section shows at each size (canvas row 27). NowCast has 7 layers, PastCast 9, ForeCast 2.</summary>
	public class LayerKeysTests
	{
		// A whole section of this size, and a whole strip.
		private static LayerKeysLayout Section(int layers, double height, double width = 380) =>
			LayerKeysLayout.For(DockViewSize.In(DockShape.Section, width, height), layers);

		private static LayerKeysLayout Strip(int layers, double width, double height = 40) =>
			LayerKeysLayout.For(DockViewSize.In(DockShape.Strip, width, height), layers);

		[Theory]
		[InlineData(7, 70, Icons, 7)]
		[InlineData(7, 100, Icons, 7)]
		[InlineData(7, 102, Names, 4)]
		[InlineData(7, 101.4, Names, 4)] // a share that comes out a hair small
		[InlineData(7, 180, Names, 4)]
		[InlineData(7, 182, List, 1)]
		[InlineData(7, 900, List, 1)]
		[InlineData(9, 70, Icons, 9)]
		[InlineData(9, 132, Icons, 9)]
		[InlineData(9, 134, Names, 4)]
		[InlineData(9, 182, List, 1)]
		[InlineData(2, 70, FullNames, 2)]
		[InlineData(2, 104, FullNames, 2)]
		[InlineData(2, 106, List, 1)]
		public void In_a_side_it_gets_more_with_height(int layers, double height, LayerKeysForm form, int across) =>
			Assert.Equal(new LayerKeysLayout(form, across), Section(layers, height));

		[Theory]
		[InlineData(7, 380, Icons)]
		[InlineData(9, 380, Icons)]
		[InlineData(2, 380, FullNames)]
		[InlineData(7, 700, Names)]
		[InlineData(9, 1136, Names)]
		[InlineData(7, 1136, FullNames)]
		public void A_strip_is_one_row_of_keys_and_width_gives_them_names(int layers, double width, LayerKeysForm form) =>
			Assert.Equal(new LayerKeysLayout(form, layers), Strip(layers, width));

		[Fact]
		public void A_strip_is_never_the_list_however_high() => Assert.Equal(Icons, Strip(7, 380, 500).Form);

		[Fact]
		public void Rows_of_names_never_run_out_of_the_section()
		{
			foreach (var layers in new[] { 2, 7, 9 })
				for (var width = 60.0; width < 1400; width += 7)
					for (var height = 1.0; height < 200; height += 3)
					{
						var layout = LayerKeysLayout.For(new DockViewSize(DockShape.Section, width, height), layers);
						if (layout.Form != Names || layout.Across == layers) continue;
						var rows = (layers + layout.Across - 1) / layout.Across;
						Assert.True(rows * 32 - 4 <= height, $"{layers} layers, {width} by {height}: {rows} rows");
						Assert.True((width - 30 + 4) / layout.Across - 4 >= 83, $"{layers} layers, {width} wide: {layout.Across} across");
					}
		}

		[Fact]
		public void Part_ticked_is_partly_shown()
		{
			Assert.Equal(LayerKeyState.Shown, LayerKeysLayout.StateOf(true));
			Assert.Equal(LayerKeyState.PartlyShown, LayerKeysLayout.StateOf(null));
			Assert.Equal(LayerKeyState.Hidden, LayerKeysLayout.StateOf(false));
		}

		[Fact]
		public void Every_layer_has_a_name_short_enough_for_a_key()
		{
			foreach (var id in LayerOrder.Default)
				Assert.InRange(LayerKeysLayout.ShortName(id, id == LayerOrder.Tropical ? "Tropical" : "Warnings").Length, 4, 8);
			Assert.Equal("Radar", LayerKeysLayout.ShortName(LayerOrder.Radar, "Radar"));
			Assert.Equal("Meso", LayerKeysLayout.ShortName(LayerOrder.Discussions, "Meso Disc"));
		}

		[Fact]
		public void Every_modes_layers_can_get_as_low_as_a_strip_but_are_never_a_column()
		{
			var map = PastCastTimeframeLoadTests.NewMap();
			foreach (var dock in new[] { map.NowCastLayersDock, map.PastCastLayersDock, map.ForeCastLayersDock })
			{
				var compact = dock.Compact!;
				Assert.Equal((40, 70, 0), (compact.Thickness, compact.TitleFromHeight, compact.TitleFromWidth));
				Assert.NotNull(dock.Snaps);
			}
		}
	}
}
