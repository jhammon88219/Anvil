using NativeMaps.Core.Mvt;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Styles.StyleLayers;
using NativeMaps.Tests.Fixtures;

namespace NativeMaps.Tests.Styles
{
	public class ColorRgbaTests
	{
		[Theory]
		[InlineData("#ffffff", 1, 1, 1, 1)]
		[InlineData("#000", 0, 0, 0, 1)]
		[InlineData("#80deea", 128 / 255f, 222 / 255f, 234 / 255f, 1)]
		[InlineData("ff000080", 1, 0, 0, 128 / 255f)]
		public void ParsesHex(string hex, float r, float g, float b, float a)
		{
			var color = ColorRgba.FromHex(hex);

			Assert.Equal(r, color.R, 5);
			Assert.Equal(g, color.G, 5);
			Assert.Equal(b, color.B, 5);
			Assert.Equal(a, color.A, 5);
		}

		[Theory]
		[InlineData("#12345")]
		[InlineData("#gggggg")]
		[InlineData("")]
		public void RejectsBadHex(string hex)
		{
			Assert.ThrowsAny<FormatException>(() => ColorRgba.FromHex(hex));
		}
	}

	public class ZoomValueTests
	{
		[Fact]
		public void AConstantIsTheSameAtEveryZoom()
		{
			ZoomValue value = 2.5;

			Assert.True(value.IsConstant);
			Assert.Equal(2.5, value.Evaluate(0));
			Assert.Equal(2.5, value.Evaluate(18));
		}

		[Fact]
		public void LinearStopsInterpolateAndHoldAtTheEnds()
		{
			var value = ZoomValue.Linear((6, 0), (11, 1));

			Assert.Equal(0, value.Evaluate(2));
			Assert.Equal(0, value.Evaluate(6));
			Assert.Equal(0.4, value.Evaluate(8), 9);
			Assert.Equal(1, value.Evaluate(11));
			Assert.Equal(1, value.Evaluate(20));
		}

		[Fact]
		public void ExponentialStopsGrowSlowlyThenFast()
		{
			var value = ZoomValue.Exponential(2, (0, 0), (2, 3));

			// t = (2^1 - 1) / (2^2 - 1) = 1/3 at zoom 1, not the linear 1/2.
			Assert.Equal(1, value.Evaluate(1), 9);
			Assert.Equal(3, value.Evaluate(2), 9);
		}

		[Fact]
		public void FindsTheRightPairOfStops()
		{
			var value = ZoomValue.Linear((0, 0), (10, 10), (20, 0));

			Assert.Equal(5, value.Evaluate(5), 9);
			Assert.Equal(5, value.Evaluate(15), 9);
		}

		[Fact]
		public void RejectsUnorderedStops()
		{
			Assert.Throws<ArgumentException>(() => ZoomValue.Linear((5, 0), (5, 1)));
			Assert.Throws<ArgumentException>(() => ZoomValue.Linear());
		}
	}

	public class FeatureFilterTests
	{
		private static MvtFeature Feature(MvtGeometryType type, params (string, object)[] properties)
		{
			var builder = new MvtTileBuilder();
			builder.Layer("layer").Feature(type, type == MvtGeometryType.Point ? GeometryCommands.Point(1, 1) : GeometryCommands.Line((0, 0), (1, 1)), 1, properties);
			return MvtTile.Parse(builder.Build()).Layers[0].Features[0];
		}

		private static readonly MvtFeature Highway = Feature(MvtGeometryType.LineString, ("kind", "highway"), ("kind_detail", 2), ("is_link", true));

		[Fact]
		public void HasAndIs()
		{
			Assert.True(FeatureFilter.Has("kind").Matches(Highway));
			Assert.False(FeatureFilter.Has("name").Matches(Highway));
			Assert.True(FeatureFilter.Is("kind", "highway").Matches(Highway));
			Assert.False(FeatureFilter.Is("kind", "minor_road").Matches(Highway));
			Assert.True(FeatureFilter.Is("is_link", true).Matches(Highway));
		}

		[Fact]
		public void NumbersMatchWhateverTheirEncoding()
		{
			// kind_detail is stored as an int; the filter asks with a double.
			Assert.True(FeatureFilter.Is("kind_detail", 2).Matches(Highway));
			Assert.False(FeatureFilter.Is("kind", 2).Matches(Highway));
		}

		[Fact]
		public void IsAnyOf()
		{
			Assert.True(FeatureFilter.IsAnyOf("kind", "major_road", "highway").Matches(Highway));
			Assert.False(FeatureFilter.IsAnyOf("kind", "park", "wood").Matches(Highway));
		}

		[Theory]
		[InlineData(Comparison.Less, 3, true)]
		[InlineData(Comparison.Less, 2, false)]
		[InlineData(Comparison.LessOrEqual, 2, true)]
		[InlineData(Comparison.Greater, 1, true)]
		[InlineData(Comparison.Greater, 2, false)]
		[InlineData(Comparison.GreaterOrEqual, 2, true)]
		public void Compare(Comparison comparison, double value, bool expected)
		{
			Assert.Equal(expected, FeatureFilter.Compare("kind_detail", comparison, value).Matches(Highway));
		}

		[Fact]
		public void CompareNeverMatchesAMissingOrTextProperty()
		{
			Assert.False(FeatureFilter.Compare("population", Comparison.Greater, 0).Matches(Highway));
			Assert.False(FeatureFilter.Compare("kind", Comparison.Greater, 0).Matches(Highway));
		}

		[Fact]
		public void CombineWithAllAnyNot()
		{
			var notLink = FeatureFilter.Not(FeatureFilter.Has("is_link"));

			Assert.False(FeatureFilter.All(FeatureFilter.Is("kind", "highway"), notLink).Matches(Highway));
			Assert.True(FeatureFilter.Any(FeatureFilter.Is("kind", "minor_road"), FeatureFilter.Has("is_link")).Matches(Highway));
			Assert.True(FeatureFilter.All().Matches(Highway));
			Assert.False(FeatureFilter.Any().Matches(Highway));
		}

		[Fact]
		public void GeometryIs()
		{
			Assert.True(FeatureFilter.GeometryIs(MvtGeometryType.LineString).Matches(Highway));
			Assert.False(FeatureFilter.GeometryIs(MvtGeometryType.Polygon).Matches(Highway));
		}
	}

	public class MapStyleTests
	{
		[Fact]
		public void RejectsDuplicateLayerIds()
		{
			var color = ColorRgba.FromHex("#fff");

			Assert.Throws<ArgumentException>(() => new MapStyle("dup", [new BackgroundStyleLayer("a", color), new BackgroundStyleLayer("a", color)]));
		}

		[Fact]
		public void StyleLayersHaveAZoomRange()
		{
			var layer = new BackgroundStyleLayer("b", ColorRgba.FromHex("#fff")) { MinZoom = 9, MaxZoom = 14 };

			Assert.False(layer.IsVisibleAt(8.9));
			Assert.True(layer.IsVisibleAt(9));
			Assert.True(layer.IsVisibleAt(13.99));
			Assert.False(layer.IsVisibleAt(14));
		}

		[Fact]
		public void ACasingIsAsWideAsItsGapPlusBothEdges()
		{
			var casing = new LineStyleLayer("c", "s", "roads", ColorRgba.FromHex("#000"), 1.5) { GapWidth = 10 };
			var plain = new LineStyleLayer("p", "s", "roads", ColorRgba.FromHex("#000"), 1.5);

			Assert.Equal(13, casing.OuterWidthAt(12));
			Assert.Equal(1.5, plain.OuterWidthAt(12));
		}
	}
}
