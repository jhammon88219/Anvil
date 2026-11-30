using System;
using System.Linq;
using System.Text.Json;
using Anvil.Models;
using Anvil.Services;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>
	/// The native map's range rings and range ruler (ports of radar-scope.js and radar-ruler.js), and the mirror that
	/// takes their settings and the page's reported reach.
	/// </summary>
	public class RadarScopeTests
	{
		// KTLX, with a NEXRAD's 460 km reflectivity and 300 km velocity reach.
		private static readonly MapScopeMirror.Reach Ktlx = new(35.333, -97.278, 460_000, 300_000);

		[Fact]
		public void TheDistanceRingsStepWithTheReach_AndRunToANexradsFullReach()
		{
			Assert.Equal(100, RadarScope.DistanceStep(0, 460_000, "km"));
			Assert.Equal(25, RadarScope.DistanceStep(0, 89_000, "km"));          // a TDWR's upper tilt
			Assert.Equal(40, RadarScope.DistanceStep(40, 460_000, "km"));        // a fixed spacing wins
			Assert.Equal(new[] { 100_000.0, 200_000, 300_000, 400_000 }, RadarScope.DistanceRadii(0, 460_000, "km"));
		}

		[Fact]
		public void ARingIsAt_ItsRangeFromTheSite_InTheGatesProjection()
		{
			var (lon, lat) = RadarScope.SiteToLngLat(Ktlx.SiteLatitude, Ktlx.SiteLongitude, 111_320, 0);
			Assert.Equal(Ktlx.SiteLongitude, lon, 9);
			Assert.Equal(Ktlx.SiteLatitude + 1, lat, 9);                          // due north: one degree per 111,320 m
			Assert.Equal(90, RadarScope.BearingFromSite(Ktlx, Ktlx.SiteLongitude + 1, Ktlx.SiteLatitude));
		}

		[Fact]
		public void TheRingsGeoJsonHasTheOutlineVelocityDistanceRingsAndOneLabelEach_TheOuterOneMarked()
		{
			var json = RadarScope.RingsGeoJson(Ktlx, new MapScopeMirror.RingChoice(true, true, true, true, 0, true),
				MapScopeMirror.DefaultLook with { Bearing = 90 }, "km");

			using var document = JsonDocument.Parse(json);
			var features = document.RootElement.GetProperty("features").EnumerateArray()
				.Select(f => f.GetProperty("properties")).ToList();
			Assert.Equal(1, features.Count(p => p.GetProperty("k").GetString() == "refl"));
			Assert.Equal(1, features.Count(p => p.GetProperty("k").GetString() == "vel"));
			Assert.Equal(4, features.Count(p => p.GetProperty("k").GetString() == "dist"));
			var labels = features.Where(p => p.GetProperty("k").GetString() == "label").ToList();
			Assert.Equal(new[] { "100 km", "200 km", "300 km", "400 km" }, labels.Select(p => p.GetProperty("label").GetString()));
			Assert.Equal(new[] { false, false, false, false }, labels.Select(p => p.GetProperty("outer").GetBoolean())); // 400 is 60 km short of the ring
		}

		[Fact]
		public void TheRulerRunsFromTheSiteToTheRing_TheBeadStartingHalfway()
		{
			var ruler = new RangeRuler();
			ruler.GeoJson(Ktlx, "km", 1000);

			Assert.Equal(230_000, ruler.BeadMeters, 6);
			var chip = ruler.Chip(Ktlx, "km");
			Assert.Equal("230 km (143 mi) · 045°", chip.Main);
			Assert.Equal("230 km (143 mi) to the ring", chip.Sub);
			Assert.Equal("ring 460 km (286 mi)", chip.Faint);
		}

		[Fact]
		public void TheKnobTakesOnlyTheBearing_TheBeadTakesBoth_AndNeverPastTheRing()
		{
			var ruler = new RangeRuler();
			ruler.GeoJson(Ktlx, "km", 1000);

			var (eastLon, eastLat) = RadarScope.SiteToLngLat(Ktlx.SiteLatitude, Ktlx.SiteLongitude, 50_000, Math.PI / 2);
			ruler.DragKnob(Ktlx, eastLon, eastLat);
			Assert.Equal("090°", RangeRuler.Bearing(ruler.Azimuth));
			Assert.Equal(230_000, ruler.BeadMeters, 6);                          // the measurement is kept

			var (farLon, farLat) = RadarScope.SiteToLngLat(Ktlx.SiteLatitude, Ktlx.SiteLongitude, 600_000, Math.PI);
			ruler.DragBead(Ktlx, farLon, farLat);
			ruler.GeoJson(Ktlx, "km", 1000);
			Assert.Equal("180°", RangeRuler.Bearing(ruler.Azimuth));
			Assert.Equal(460_000, ruler.BeadMeters, 6);                          // clamped to where the data stops
		}

		[Fact]
		public void FromYourLocationTheSpokeRunsToTheRingsFarSide_AndTheChipSaysWhereTheSiteIs()
		{
			var ruler = new RangeRuler();
			// 100 km due south of the site, pointing north: the far crossing is 100 + 460 km away.
			var (lon, lat) = RadarScope.SiteToLngLat(Ktlx.SiteLatitude, Ktlx.SiteLongitude, 100_000, Math.PI);
			ruler.SetAnchor(new MapScopeMirror.RulerAnchor(true, true, lon, lat));
			var (knobLon, knobLat) = RadarScope.SiteToLngLat(Ktlx.SiteLatitude, Ktlx.SiteLongitude, 50_000, 0);
			ruler.DragKnob(Ktlx, knobLon, knobLat);

			var spoke = ruler.Spoke(Ktlx);
			Assert.True(spoke.Hits);
			Assert.Equal(560_000, spoke.Length, 0);
			Assert.StartsWith("site 100 km (62 mi) · 000° from you", ruler.Chip(Ktlx, "km").Faint);
		}

		[Fact]
		public void TheStyleIsClampedAndMalformedValuesKeepTheCurrentOnes()
		{
			var mirror = new MapScopeMirror();
			mirror.SetStyle("""{"refl":{"color":"#123456","op":5,"w":0.1,"line":"zigzag"},"label":{"size":99,"axes":3,"font":"italic"},"bearing":-90,"knob":100}""");

			var look = mirror.Look;
			Assert.Equal("#123456", look.Refl.Color);
			Assert.Equal(1, look.Refl.Opacity);
			Assert.Equal(0.5, look.Refl.Width);
			Assert.Equal("solid", look.Refl.Line);
			Assert.Equal(24, look.Label.Size);
			Assert.Equal(1, look.Label.Axes);
			Assert.Equal("italic", look.Label.Font);
			Assert.Equal(270, look.Bearing);
			Assert.Equal(48, look.Knob);

			mirror.SetReach(0, 0, 35, -97);
			Assert.Equal(0, mirror.DisplayedReach.Reflectivity);
		}
	}
}
