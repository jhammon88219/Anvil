using System.Collections.Generic;
using System.Threading.Tasks;
using Anvil.Services;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>
	/// Speed work after the radar cutover (2026-12-02): a site click awaits MapService.SetSelectedRadarSiteAsync before its
	/// load starts. While the native map is the radar engine, the hidden page still hears the selection, but the click
	/// does not wait for it.
	/// </summary>
	public class RadarSiteSelectionPageTests
	{
		// A page that takes each script and answers only when told to, like a throttled hidden WebView.
		private sealed class SlowPage : IMapView
		{
			public readonly List<string> Scripts = new();
			public readonly TaskCompletionSource<string> Answer = new();

			public Task<string> RunScriptAsync(string javaScript)
			{
				Scripts.Add(javaScript);
				return Answer.Task;
			}
		}

		[Fact]
		public async Task With_the_native_map_driving_the_selection_does_not_wait_for_the_page()
		{
			var page = new SlowPage();
			var service = new MapService();
			service.Attach(page);
			page.Answer.SetResult(""); // the switch itself still talks to the page
			await service.SetRadarOnPageAsync(false);

			var slow = new SlowPage();
			service.Attach(slow);
			var selecting = service.SetSelectedRadarSiteAsync("KTLX");

			Assert.True(selecting.IsCompleted);
			Assert.Contains(slow.Scripts, s => s.Contains("setSelectedRadarSite") && s.Contains("KTLX"));
		}

		[Fact]
		public void With_the_page_driving_the_selection_waits_for_the_page_as_before()
		{
			var page = new SlowPage();
			var service = new MapService();
			service.Attach(page);

			var selecting = service.SetSelectedRadarSiteAsync("KTLX");

			Assert.False(selecting.IsCompleted);
			page.Answer.SetResult("");
			Assert.True(selecting.IsCompleted);
		}
	}
}
