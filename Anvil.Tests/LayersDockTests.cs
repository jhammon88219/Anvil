using System.Collections.Generic;
using System.Threading.Tasks;
using Anvil.Models;
using Anvil.Services;
using Anvil.ViewModels;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>
	/// The Layers sections as DragDock items, one per pane, and the rule that a pane with nothing docked goes away.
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
		public void ForeCasts_pane_goes_when_its_layers_leave_and_comes_back_when_they_dock()
		{
			var vm = Running(TemporalMode.Now, TemporalMode.Fore);
			vm.ForeCastLayersDock.Float();
			Assert.False(vm.IsForePaneShown || vm.IsForePaneOpen);
			Assert.True(vm.IsForePaneEmpty);
			Assert.True(vm.IsForeCast);                       // the mode runs on
			Assert.False(vm.IsForePaneHidden);                // gone because it is empty, not because the user hid it
			Assert.True(vm.IsNowPaneShown);                   // each pane on its own

			vm.ForeCastLayersDock.Dock();
			Assert.True(vm.IsForePaneShown);
			Assert.False(vm.IsForePaneEmpty);
		}

		[Fact]
		public void NowCasts_pane_stays_until_its_last_section_leaves()
		{
			var vm = Running(TemporalMode.Now);
			vm.NowCastLayersDock.Float();
			vm.WarningCardsDock.Hide();
			Assert.True(vm.IsNowPaneShown);
			vm.NowCastSelectedDetailsDock.Float();
			Assert.False(vm.IsNowPaneShown);

			vm.WarningCardsDock.IsVisible = true;             // View, Warning Cards
			Assert.True(vm.IsNowPaneShown);
		}

		[Fact]
		public void PastCasts_pane_stays_with_its_casting_card()
		{
			var vm = Running(TemporalMode.Past);
			vm.PastCastLayersDock.Hide();
			vm.PastCastSelectedDetailsDock.Hide();
			Assert.True(vm.IsPastPaneShown);
		}

		[Fact]
		public void The_view_menus_pane_item_brings_an_empty_pane_back_with_its_layers()
		{
			var vm = Running(TemporalMode.Fore);
			vm.ForeCastLayersDock.Hide();
			vm.TogglePane(TemporalMode.Fore);
			Assert.True(vm.IsForePaneShown && vm.ForeCastLayersDock.IsDocked);

			// Hidden by the user AND empty: one pick still brings it back.
			vm.TogglePane(TemporalMode.Fore);
			Assert.True(vm.IsForePaneHidden);
			vm.ForeCastLayersDock.Float();
			Assert.False(vm.IsForePaneEmpty);                 // the user hid it: no drop areas where it was
			vm.TogglePane(TemporalMode.Fore);
			Assert.True(vm.IsForePaneShown);
			Assert.False(vm.IsForePaneHidden);
		}

		[Fact]
		public void Selected_details_docking_into_an_empty_pane_finds_the_pane_already_up()
		{
			// The map's outline asks IsSelectedDetailsOnScreen as it hears of the change, so the pane must be back by then.
			var vm = Running(TemporalMode.Now);
			vm.NowCastLayersDock.Hide();
			vm.WarningCardsDock.Hide();
			vm.NowCastSelectedDetailsDock.Hide();
			var seen = new List<bool>();
			vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.IsSelectedDetailsVisible)) seen.Add(vm.IsSelectedDetailsOnScreen); };
			vm.IsSelectedDetailsVisible = true;
			Assert.Equal(new[] { true }, seen);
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
		public async Task A_launch_with_an_empty_pane_goes_straight_on_to_the_next()
		{
			var settings = new AppSettings { StartupResume = false, StartupMode = "nowfore" };
			var before = TemporalSessionTests.New(settings);
			before.WarningCardsDock.Float();
			before.NowCastSelectedDetailsDock.Float();
			before.NowCastLayersDock.Float();

			var vm = TemporalSessionTests.New(settings);
			vm.LaunchLoopStarting = () => false;
			vm.PaneShownTimeoutMs = 60_000;                   // an empty pane never draws, so nothing may wait for it
			vm.RestoreTemporalSession(deferPanes: true);
			await vm.ShowLaunchPanesAsync().WaitAsync(System.TimeSpan.FromSeconds(5));
			Assert.False(vm.IsNowPaneShown);
			Assert.True(vm.IsForePaneShown);
		}
	}
}
