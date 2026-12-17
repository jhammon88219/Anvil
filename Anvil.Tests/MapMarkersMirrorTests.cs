using System.Linq;
using Anvil.Models;
using Anvil.Services;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>
	/// The native map's copy of the page's marker state: radar-sites.js's visibility rules, the status inks, the
	/// isolation coverage distance, and the reticle and pin.
	/// </summary>
	public class MapMarkersMirrorTests
	{
		private const string Sites = """
			[{"id":"KTLX","name":"Oklahoma City","lng":-97.28,"lat":35.33,"research":false,"tdwr":false},
			 {"id":"TOKC","name":"Oklahoma City TDWR","lng":-97.51,"lat":35.28,"research":false,"tdwr":true},
			 {"id":"KCRI","name":"Norman ROC","lng":-97.44,"lat":35.24,"research":true,"tdwr":false},
			 {"id":"KINX","name":"Tulsa","lng":-95.56,"lat":36.18,"research":false,"tdwr":false}]
			""";

		private static MapMarkersMirror Mirror()
		{
			var mirror = new MapMarkersMirror();
			mirror.ShowSites(Sites);
			return mirror;
		}

		private static string[] Shown(MapMarkersMirror m) => m.Keys.Where(k => k.IsShown).Select(k => k.Id).ToArray();

		[Fact]
		public void ByDefaultOnlyNexradShows_AndTheOptInNetworksFollowTheirToggles()
		{
			var m = Mirror();
			Assert.Equal(new[] { "KTLX", "KINX" }, Shown(m));

			m.SetTdwrVisible(true);
			m.SetResearchVisible(true);
			m.SetNexradVisible(false);
			Assert.Equal(new[] { "TOKC", "KCRI" }, Shown(m));
		}

		[Fact]
		public void FocusShowsOnlyTheLoadedSite_WhichSkipsEveryDeclutterRuleButNotTheNetworkOrEra()
		{
			var m = Mirror();
			m.SetFocus(true);
			Assert.Equal(new[] { "KTLX", "KINX" }, Shown(m));   // nothing loaded: focus passes everything

			m.SetSelected("KINX");
			Assert.Equal(new[] { "KINX" }, Shown(m));
			Assert.True(m.Keys.Single(k => k.Id == "KINX").IsSelected);

			m.SetFocus(false);
			m.SetFavoritesOnly(true, """["KTLX"]""");
			m.SetCoverage(new[] { "KTLX" });
			Assert.Equal(new[] { "KTLX", "KINX" }, Shown(m));   // KINX is loaded: favorites and coverage let it through

			m.SetOutOfEra("""["KINX"]""");
			Assert.Equal(new[] { "KTLX" }, Shown(m));           // but a site that did not exist then is gone
		}

		[Fact]
		public void TheInkIsTheStatus_AndAnOfflineKeyCannotLoad()
		{
			var m = Mirror();
			var ktlx = m.Keys.Single(k => k.Id == "KTLX");
			Assert.Equal("#7A7F86", ktlx.Ink);                   // nothing checked yet: grey
			Assert.EndsWith("checking availability", ktlx.Tooltip);

			m.SetStatus("""{"offline":["KINX"],"unknown":[],"replayDay":false}""");
			Assert.Equal("#6FDB7F", ktlx.Ink);                   // online NEXRAD: green
			var kinx = m.Keys.Single(k => k.Id == "KINX");
			Assert.Equal("#F07070", kinx.Ink);
			Assert.False(kinx.CanLoad);
			Assert.EndsWith("offline (no recent data)", kinx.Tooltip);

			m.SetOneStatus("KINX", "online");
			Assert.True(kinx.CanLoad);
			Assert.Equal("#7AABFA", m.Keys.Single(k => k.Id == "TOKC").Ink); // TDWR online: blue
		}

		[Fact]
		public void CoverageIsZeroInsideTheRegion_AndTheDistanceToItsEdgeOutside()
		{
			// A one-degree square, 35-36 N, 98-97 W.
			double[][] ring = [[-98, 35], [-97, 35], [-97, 36], [-98, 36], [-98, 35]];

			Assert.Equal(0, MapMarkersMirror.CoverageDistanceMeters(-97.5, 35.5, [ring]));
			// Half a degree east of the east edge at 35.5 N: about 45 km.
			Assert.InRange(MapMarkersMirror.CoverageDistanceMeters(-96.5, 35.5, [ring]), 44_000, 46_500);
		}

		[Fact]
		public void TheReticleAndPinComeAndGo()
		{
			var m = new MapMarkersMirror();
			m.ShowUserLocation(-97.4, 35.2, "Norman");
			m.ShowPlace(-97.5, 35.3, "Moore, OK");
			Assert.Equal("Norman", m.UserLocation!.Label);
			Assert.True(m.Place!.HasLabel);

			Assert.True(m.HasUserLocation);
			Assert.True(m.HasPlace);

			// The map binds visibility to these two, so they must announce the removal themselves.
			var raised = new System.Collections.Generic.List<string?>();
			m.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
			m.ClearUserLocation();
			m.ClearPlace();
			Assert.Null(m.UserLocation);
			Assert.Null(m.Place);
			Assert.False(m.HasUserLocation);
			Assert.False(m.HasPlace);
			Assert.Contains(nameof(m.HasUserLocation), raised);
			Assert.Contains(nameof(m.HasPlace), raised);
		}
	}
}
