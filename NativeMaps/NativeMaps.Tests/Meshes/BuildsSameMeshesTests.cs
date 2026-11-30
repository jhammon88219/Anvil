using NativeMaps.Core.Meshes;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Styles.StyleLayers;

namespace NativeMaps.Tests.Meshes
{
	// When a map's style changes, a source's meshes are kept if they are still right; these say when that is.
	public class BuildsSameMeshesTests
	{
		private static readonly FeatureFilter Rivers = FeatureFilter.Is("kind", "river");
		private static readonly FillStyleLayer Water = new("water", "base", "water", ColorRgba.FromHex("#00f"));
		private static readonly LineStyleLayer River = new("river", "base", "water", ColorRgba.FromHex("#00f"), 2) { Filter = Rivers };
		private static readonly FillStyleLayer Alert = new("alert", "overlay", "features", ColorRgba.FromHex("#f00"));

		private static MapStyle Style(params StyleLayer[] layers) => new("test", layers);

		[Fact]
		public void ColourWidthAndOpacityChangesKeepTheMeshes()
		{
			var before = Style(Water, River);
			var after = Style(Water with { Color = ColorRgba.FromHex("#0ff"), Opacity = 0.5 }, River with { Width = 6 });

			Assert.True(TileMeshBuilder.BuildsSameMeshes(before, after, "base"));
		}

		[Fact]
		public void AnotherSourcesLayersAddedAfterwardsKeepTheMeshes()
		{
			Assert.True(TileMeshBuilder.BuildsSameMeshes(Style(Water, River), Style(Water, River, Alert), "base"));
			Assert.False(TileMeshBuilder.BuildsSameMeshes(Style(Water, River), Style(Water, River, Alert), "overlay"));
		}

		[Fact]
		public void ALayerInsertedBeforeShiftsThePositions_SoTheMeshesAreRebuilt()
		{
			Assert.False(TileMeshBuilder.BuildsSameMeshes(Style(Water, River), Style(Alert, Water, River), "base"));
		}

		[Fact]
		public void OnlyAFilterChanged_KeepsTheLayout_SoTheCacheCanBeRestyledInPlace()
		{
			var before = Style(Water, River);
			var after = Style(Water, River with { Filter = FeatureFilter.Is("kind", "canal") });

			Assert.True(TileMeshBuilder.HasSameLayout(before, after, "base"));
			Assert.False(TileMeshBuilder.HasSameLayout(before, Style(Alert, Water, River), "base"));
			Assert.False(TileMeshBuilder.HasSameLayout(before, Style(Water), "base"));
		}

		[Fact]
		public void ADifferentFilterOrSourceLayerRebuilds()
		{
			var before = Style(Water, River);

			Assert.False(TileMeshBuilder.BuildsSameMeshes(before, Style(Water, River with { Filter = FeatureFilter.Is("kind", "river") }), "base"));
			Assert.False(TileMeshBuilder.BuildsSameMeshes(before, Style(Water, River with { SourceLayer = "roads" }), "base"));
		}
	}
}
