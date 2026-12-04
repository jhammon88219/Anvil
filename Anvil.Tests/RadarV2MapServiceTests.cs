using System.Collections.Generic;
using System.Threading.Tasks;
using Anvil.Models;
using Anvil.Services;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>
	/// MapService's radar calls with radar engine V2 as the only radar engine (V1's page archived 2026-12-04): every call
	/// updates the mirror V2 draws from, and no radar command reaches a page.
	/// </summary>
	public class RadarV2MapServiceTests
	{
		private sealed class PageRecorder : IMapView
		{
			public readonly List<string> Scripts = new();

			public Task<string> RunScriptAsync(string javaScript)
			{
				Scripts.Add(javaScript);
				return Task.FromResult("");
			}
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
		public async Task Radar_calls_update_the_mirror_and_send_no_page_command()
		{
			var (service, page) = Rig();

			await service.BeginRadarLoopAsync(Site, 3);
			await service.AddRadarFrameAsync("https://radarlevel2/a", 0);
			await service.ShowRadarFrameAsync(0);
			await service.SetRadarProductAsync(1, "velocity");
			await service.PrefetchRadarVelocityAsync();
			await service.ComputeStormMotionAsync(new[] { "https://radarlevel2/a" });
			await service.WatchRadarPaintAsync(0);
			await service.SetRadarInspectAsync(true);
			await service.SetSelectedRadarSiteAsync("KTLX");

			Assert.Empty(page.Scripts);
			Assert.Equal("https://radarlevel2/a", service.Radar.ShownUrl);
			Assert.Equal("velocity", service.Radar.PaneProducts[1]);
			Assert.True(service.Radar.Inspecting);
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
		public async Task A_selection_is_done_at_once()
		{
			var service = new MapService();
			var selecting = service.SetSelectedRadarSiteAsync("KTLX");
			Assert.True(selecting.IsCompleted);
			await selecting;
		}
	}
}
