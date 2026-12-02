using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Anvil.Models;
using Anvil.Services;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>
	/// Radar cutover phase 5 (docs/radar-cutover-plan.md): MapService.SetRadarOnPageAsync. While V2 is the radar engine the
	/// page gets no radar command, and handing the radar back tells the page the whole loop again from the mirror.
	/// </summary>
	public class RadarV2EngineSwitchTests
	{
		private sealed class PageRecorder : IMapView
		{
			public readonly List<string> Scripts = new();

			public Task<string> RunScriptAsync(string javaScript)
			{
				Scripts.Add(javaScript);
				return Task.FromResult("");
			}

			// The function each script calls ("radarAddFrame", ...), in order.
			public List<string> Calls() => Scripts.Select(s =>
			{
				var start = s.IndexOf("window.") + "window.".Length;
				var end = s.IndexOfAny(new[] { '(', ' ', '&' }, start);
				return s[start..end];
			}).ToList();
		}

		private static (MapService Service, PageRecorder Page) Rig()
		{
			var page = new PageRecorder();
			var service = new MapService();
			service.Attach(page);
			return (service, page);
		}

		private static readonly RadarSite Site = new("KTLX", "Oklahoma City", 35.333, -97.278);

		[Fact]
		public async Task Taking_the_radar_away_empties_the_page_and_holds_back_every_radar_command()
		{
			var (service, page) = Rig();
			await service.SetRadarOnPageAsync(false);
			Assert.Equal(new[] { "setRadarInspect", "clearLevel2Radar" }, page.Calls());
			page.Scripts.Clear();

			await service.BeginRadarLoopAsync(Site, 3);
			await service.AddRadarFrameAsync("https://radarlevel2/a", 0);
			await service.ShowRadarFrameAsync(0);
			await service.SetRadarProductAsync(1, "velocity");
			await service.PrefetchRadarVelocityAsync();
			await service.ComputeStormMotionAsync(new[] { "https://radarlevel2/a" });
			await service.WatchRadarPaintAsync(0);
			await service.SetRadarInspectAsync(true);

			Assert.Empty(page.Scripts);
			Assert.False(service.RadarOnPage);
			// The mirror still follows every call.
			Assert.Equal("https://radarlevel2/a", service.Radar.ShownUrl);
			Assert.Equal("velocity", service.Radar.PaneProducts[1]);
			Assert.True(service.Radar.Inspecting);
		}

		[Fact]
		public async Task Handing_the_radar_back_replays_the_loop_in_V1s_order()
		{
			var (service, page) = Rig();
			await service.SetRadarOnPageAsync(false);
			await service.BeginRadarLoopAsync(Site, 3);
			await service.SetRadarProductAsync(0, "velocity");
			await service.SetRadarOpacityAsync(0.8);
			await service.AddRadarFrameAsync("https://radarlevel2/c", 2);
			await service.AddRadarFrameAsync("https://radarlevel2/a", 0);
			await service.ShowRadarFrameAsync(2);
			await service.PrefetchRadarVelocityAsync();
			await service.ComputeStormMotionAsync(new[] { "https://radarlevel2/c", "https://radarlevel2/c2" });
			await service.SetRadarInspectAsync(true);
			page.Scripts.Clear();

			await service.SetRadarOnPageAsync(true, paintWatch: 2);

			Assert.True(service.RadarOnPage);
			Assert.Equal(new[]
			{
				"radarBeginLoop",
				"setRadarProduct", "setRadarProduct", "setRadarProduct", "setRadarProduct",
				"setRadarOpacity",
				"radarAddFrame", "radarAddFrame", // index 1 was never added: not sent
				"radarShowFrame",
				"prefetchRadarVelocity",
				"computeStormMotion",
				"setRadarInspect",
				"watchRadarPaint",
			}, page.Calls());
			Assert.Equal("window.radarAddFrame('https://radarlevel2/a',0);", page.Scripts[6]);
			Assert.Equal("window.radarAddFrame('https://radarlevel2/c',2);", page.Scripts[7]);
		}

		[Fact]
		public async Task An_external_motion_is_replayed_as_handed_over_not_worked_out_again()
		{
			var (service, page) = Rig();
			await service.SetRadarOnPageAsync(false);
			await service.BeginRadarLoopAsync(Site, 1);
			await service.ComputeStormMotionAsync(new[] { "https://radarlevel2/a" });
			await service.SetStormMotionAsync(12.5, 240, "NVW", 9, 6000, "Bunkers R");
			page.Scripts.Clear();

			await service.SetRadarOnPageAsync(true);

			var calls = page.Calls();
			Assert.Contains("setStormMotion", calls);
			Assert.DoesNotContain("computeStormMotion", calls);
		}

		[Fact]
		public async Task A_later_ask_for_the_radars_own_motion_replaces_an_external_one()
		{
			var (service, _) = Rig();
			await service.BeginRadarLoopAsync(Site, 1);
			await service.SetStormMotionAsync(12.5, 240, "NVW", 9, 6000, "");
			Assert.NotNull(service.Radar.ExternalStormMotion);
			await service.ComputeStormMotionAsync(new[] { "https://radarlevel2/a" });
			Assert.Null(service.Radar.ExternalStormMotion);
		}

		[Fact]
		public async Task A_new_loop_forgets_the_external_motion()
		{
			var (service, _) = Rig();
			await service.BeginRadarLoopAsync(Site, 1);
			await service.SetStormMotionAsync(12.5, 240, "NVW", 9, 6000, "");
			await service.BeginRadarLoopAsync(Site, 1);
			Assert.Null(service.Radar.ExternalStormMotion);
		}

		[Fact]
		public async Task Handing_back_with_no_loop_only_empties_the_page()
		{
			var (service, page) = Rig();
			await service.SetRadarOnPageAsync(false);
			page.Scripts.Clear();
			await service.SetRadarOnPageAsync(true);
			Assert.Equal(new[] { "clearLevel2Radar" }, page.Calls());
		}

		[Fact]
		public async Task A_repeat_switch_does_nothing()
		{
			var (service, page) = Rig();
			await service.SetRadarOnPageAsync(true);
			Assert.Empty(page.Scripts);
		}
	}
}
