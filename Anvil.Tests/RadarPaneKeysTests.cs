using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Anvil.Models;
using Anvil.Services;
using Anvil.ViewModels;
using Xunit;
using static Anvil.Tests.TemporalPanePersistenceTests;

namespace Anvil.Tests
{
	/// <summary>
	/// Product and tilt by key (1 to 7, Up / Down) and the Radar menu's pane lines: which pane they act on, when they do
	/// nothing, and the home / favorites split of the menu's site lines. A replay (fake archive, no map) stands in for a
	/// loaded radar, as in LoopGateCountTests.
	/// </summary>
	public class RadarPaneKeysTests
	{
		private static readonly RadarSite Ktlx = new("KTLX", "Norman", 35.333, -97.278);
		private static readonly RadarSite Kinx = new("KINX", "Tulsa", 36.175, -95.564);

		private static readonly string[] Keys = { "2024/05/07/KTLX/KTLX20240507_033006_V06",
			"2024/05/07/KTLX/KTLX20240507_033512_V06", "2024/05/07/KTLX/KTLX20240507_034018_V06" };

		private static RadarVolume Volume(string key) =>
			new("https://radarlevel2/x.V06", Ktlx, Level2RadarService.ParseVolumeTime(key)!.Value,
				"VCP 212", new[] { 0.5f, 0.9f, 1.3f });

		private static (RadarViewModel Radar, RadarPaneKeysViewModel Keys) New()
		{
			var settings = new AppSettings();
			var svc = Null<ISettingsService>.Create(new() { ["get_Settings"] = _ => settings });
			var archive = Null<ILevel2RadarService>.Create(new()
			{
				["GetKeysForWindowAsync"] = _ => Task.FromResult<IReadOnlyList<string>>(Keys),
				["EnsureCachedAsync"] = a => Task.FromResult<RadarVolume?>(Volume((string)a![1]!)),
			});
			var map = Null<IMapService>.Create();
			var radar = new RadarViewModel(map, Null<IRadarSiteProvider>.Create(), archive, svc,
				Null<IRadarNwsStatusService>.Create(), null);
			var model = new ShortRangeViewModel(map, null, Null<IDispatcher>.Create(),
				Microsoft.Extensions.Logging.Abstractions.NullLogger<ShortRangeViewModel>.Instance, () => null);
			return (radar, new RadarPaneKeysViewModel(radar, model));
		}

		private static async Task<(RadarViewModel Radar, RadarPaneKeysViewModel Keys)> Loaded()
		{
			var (radar, keys) = New();
			radar.IsPastEventMode = true;
			radar.SelectedRadarOption = new RadarOption("KTLX", Ktlx);
			radar.PastEventDate = new DateTimeOffset(2024, 5, 6, 0, 0, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2024, 5, 6)));
			radar.PastEventTime = new TimeSpan(22, 30, 0);
			radar.PastEventDurationIndex = 0; // 30 min
			Assert.True(await radar.LoadSelectedPastEventAsync());
			for (var i = 0; i < 3; i++) radar.OnRadarFrameReady(i, hasData: true);
			radar.SetBuildProgress(3, 3, new[] { true, true, true }, new[] { true, true, true });
			radar.LoopGate.ViewReady();
			Assert.True(radar.IsTransportEnabled);
			Assert.True(radar.CanPickTilt);
			return (radar, keys);
		}

		[Fact]
		public void With_no_site_the_keys_do_nothing_and_the_menu_says_why()
		{
			var (radar, keys) = New();
			Assert.False(keys.PickProduct(2));
			Assert.False(keys.StepTilt(1));
			Assert.Equal(0, radar.Pane0.ProductIndex);
			Assert.Equal("Pick a radar site first.", keys.PanesNote);
			Assert.Equal(string.Empty, keys.TargetNote);
		}

		[Fact]
		public async Task A_number_picks_that_product_on_the_last_clicked_pane_only()
		{
			var (radar, keys) = await Loaded();
			radar.PaneLayout = PaneLayout.Quad;
			keys.Target(2);
			var others = new[] { 0, 1, 3 }.Select(i => radar.Panes[i].ProductIndex).ToArray();

			Assert.True(keys.PickProduct(7));

			Assert.Equal("SW", radar.Pane2.ShortLabel);
			Assert.Equal(others, new[] { 0, 1, 3 }.Select(i => radar.Panes[i].ProductIndex).ToArray());
			Assert.False(keys.PickProduct(8));
			Assert.Equal("product and tilt on Pane 3", keys.TargetNote);
		}

		[Fact]
		public async Task Up_and_down_step_the_tilt_and_stop_at_the_ends()
		{
			var (radar, keys) = await Loaded();
			Assert.True(keys.StepTilt(-1));
			Assert.Equal(0, radar.Pane0.TiltIndex);

			var top = radar.RadarTiltOptions.Count - 1;
			for (var i = 0; i <= top + 1; i++) { keys.StepTilt(1); }
			Assert.Equal(top, radar.Pane0.TiltIndex);
			Assert.Equal(0, radar.RadarTiltIndex); // the loop itself stays at the base tilt
		}

		[Fact]
		public async Task Tilts_are_separate_until_the_link_is_closed_then_one_pick_moves_them_all()
		{
			var (radar, keys) = await Loaded();
			radar.PaneLayout = PaneLayout.Quad;
			keys.Target(1);
			keys.StepTilt(1);
			Assert.Equal(new[] { 0, 1, 0, 0 }, radar.Panes.Select(p => p.TiltIndex));

			keys.AreTiltsLinked = true; // every pane takes the marked pane's tilt
			Assert.Equal(new[] { 1, 1, 1, 1 }, radar.Panes.Select(p => p.TiltIndex));
			Assert.Equal("product on Pane 2, tilt on all", keys.TargetNote);
			radar.Pane3.TiltIndex = 2;
			Assert.Equal(new[] { 2, 2, 2, 2 }, radar.Panes.Select(p => p.TiltIndex));

			keys.AreTiltsLinked = false;
			radar.Pane0.TiltIndex = 0;
			Assert.Equal(new[] { 0, 2, 2, 2 }, radar.Panes.Select(p => p.TiltIndex));
		}

		[Fact]
		public async Task A_pane_that_leaves_the_layout_hands_the_keys_back_to_pane_one()
		{
			var (radar, keys) = await Loaded();
			keys.Target(3); // not up: ignored
			Assert.Equal(0, keys.TargetPane);

			radar.PaneLayout = PaneLayout.Quad;
			keys.Target(3);
			Assert.Equal(3, keys.TargetPane);
			Assert.Equal(string.Empty, keys.PanesNote);

			// The note's words don't change, but the menu's lines grey and un-grey on its event.
			Assert.PropertyChanged(keys, nameof(keys.PanesNote), () => radar.PaneLayout = PaneLayout.TwoAcross);
			Assert.Equal(0, keys.TargetPane);
			Assert.True(keys.CanPickProduct(1));
			Assert.False(keys.CanPickProduct(2));
			Assert.Equal(string.Empty, keys.PanesNote);
		}

		[Fact]
		public void The_number_shown_on_a_product_is_its_place_in_the_list()
		{
			var (radar, _) = New();
			Assert.Equal(Enumerable.Range(1, radar.RadarProductOptions.Count).Select(n => n.ToString()),
				radar.RadarProductOptions.Select(o => o.Key));
		}

		[Fact]
		public void Home_is_listed_apart_from_the_favorites_and_never_twice()
		{
			var settings = new AppSettings { HomeSiteId = "KTLX", FavoriteSiteIds = new() { "KTLX", "KINX" } };
			var svc = Null<ISettingsService>.Create(new() { ["get_Settings"] = _ => settings });
			var sites = Null<IRadarSiteProvider>.Create(new() { ["GetSites"] = _ => (IReadOnlyList<RadarSite>)new[] { Ktlx, Kinx } });
			var map = Null<IMapService>.Create();
			var radar = new RadarViewModel(map, sites, Null<ILevel2RadarService>.Create(), svc, Null<IRadarNwsStatusService>.Create(), null);
			var vm = new RadarSiteFavoritesViewModel(radar, svc, map);

			Assert.Equal("KTLX", Assert.Single(vm.HomeSites).Id);
			Assert.Equal("KINX", Assert.Single(vm.FavoriteSites).Id);
			Assert.True(vm.CanOpenFavorites);
			Assert.Equal(string.Empty, vm.SitesNote);

			radar.IsPastEventMode = true; // no site picks in a replay
			Assert.False(vm.CanOpenFavorites);
			Assert.Equal("Site picks are off in PastCast.", vm.SitesNote);
			radar.IsPastEventMode = false;

			vm.ClearHome(); // KTLX is starred too, so it joins the favorites
			Assert.False(vm.HasHomeListed);
			Assert.Equal(new[] { "KTLX", "KINX" }, vm.FavoriteSites.Select(r => r.Id));
		}
	}
}
