using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Anvil.Models;
using Anvil.Services;
using Anvil.ViewModels;
using DragDock;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>
	/// The Layers sections as DragDock items, one per mode, and where every section starts.
	/// </summary>
	public class LayersDockTests
	{
		private static MapViewModel Running(params TemporalMode[] modes)
		{
			var vm = TemporalSessionTests.New(new AppSettings());
			vm.RestoreTemporalSession();
			foreach (var mode in modes) vm.ToggleTemporalMode(mode);
			return vm;
		}

		[Fact]
		public void Out_of_the_box_the_map_has_the_middle_and_each_mode_its_side()
		{
			var vm = Running(TemporalMode.Now, TemporalMode.Fore);
			var room = vm.DockLayout.Tree.Arrange(2000, 1000, new DockMetrics(388, 88, 24, 14, 100, 100)).Background!.Value;
			Assert.Equal(400, room.X, 20.0);                  // a fifth of the window each
			Assert.Equal(1600, room.X + room.Width, 20.0);

			vm.ToggleTemporalMode(TemporalMode.Fore);         // its side is the map's again, and NowCast's stays as wide
			room = vm.DockLayout.Tree.Arrange(2000, 1000, new DockMetrics(388, 88, 24, 14, 100, 100)).Background!.Value;
			Assert.Equal(400, room.X, 20.0);
			Assert.Equal(2000, room.X + room.Width, 1.0);
		}

		[Fact]
		public void Every_section_has_a_default_place()
		{
			var vm = TemporalSessionTests.New(new AppSettings());
			Assert.Equal(10, vm.DockLayout.Items.Count);
			var ids = new HashSet<string>();
			void Walk(DockNodeState node)
			{
				foreach (var id in node.ItemIds ?? []) Assert.True(ids.Add(id), id);
				foreach (var child in node.Children ?? []) Walk(child);
			}
			Walk(vm.DockLayout.Tree.Save()!);
			Assert.Equal(ids.Order(), vm.DockLayout.Items.Select(i => i.Id).Order());
		}

		[Fact]
		public void Each_list_is_there_only_while_its_mode_runs()
		{
			var vm = Running(TemporalMode.Now);
			Assert.True(vm.NowCastLayersDock.IsAvailable);
			Assert.False(vm.ForeCastLayersDock.IsAvailable || vm.PastCastLayersDock.IsAvailable);
			vm.ToggleTemporalMode(TemporalMode.Past);
			Assert.True(vm.PastCastLayersDock.IsAvailable);
			Assert.False(vm.NowCastLayersDock.IsAvailable);
		}

		[Fact]
		public void Opening_a_layer_tells_the_other_copy_once()
		{
			var vm = Running(TemporalMode.Now);
			var keys = new List<string>();
			vm.SectionExpandedChanged += (_, key) => keys.Add(key);
			vm.SetSectionExpanded("now/watches", true);
			vm.SetSectionExpanded("now/watches", true);       // the other copy following along: nothing new
			Assert.Equal(new[] { "now/watches" }, keys);
		}

		[Fact]
		public async Task A_launch_with_nothing_docked_goes_straight_on_to_the_next()
		{
			var settings = new AppSettings { StartupResume = false, StartupMode = "nowfore" };
			var before = TemporalSessionTests.New(settings);
			before.WarningCardsDock.Float();
			before.NowCastSelectedDetailsDock.Float();
			before.NowCastLayersDock.Float();
			before.NowCastActivityDock.Float();

			var vm = TemporalSessionTests.New(settings);
			vm.LaunchLoopStarting = () => false;
			vm.PaneShownTimeoutMs = 60_000;                   // a floating section draws in its own window, so nothing may wait for it
			vm.RestoreTemporalSession(deferPanes: true);
			await vm.ShowLaunchPanesAsync().WaitAsync(System.TimeSpan.FromSeconds(5));
			Assert.False(vm.HasSectionsOnScreen(TemporalMode.Now));
			Assert.True(vm.HasSectionsOnScreen(TemporalMode.Fore));
		}
	}
}
