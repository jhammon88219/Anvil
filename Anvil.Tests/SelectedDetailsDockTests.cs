using Anvil.Models;
using Anvil.Services;
using Anvil.ViewModels;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>
	/// The Selected Details section as a DragDock item (docked, floating, hidden): where a clicked warning's text can show
	/// (<see cref="MapViewModel.CanPaneShowDetails"/>; false = the map's card has to), and what brings it back.
	/// </summary>
	public class SelectedDetailsDockTests
	{
		private static MapViewModel NowCastRunning(AppSettings? settings = null)
		{
			var vm = TemporalSessionTests.New(settings ?? new AppSettings());
			vm.ToggleTemporalMode(TemporalMode.Now);
			Assert.True(vm.IsNowPaneShown);
			return vm;
		}

		[Fact]
		public void Docked_it_shows_the_text_only_while_its_pane_is_open()
		{
			var vm = NowCastRunning();
			Assert.True(vm.CanPaneShowDetails);
			vm.SetPaneMinimized(TemporalMode.Now, true);
			Assert.False(vm.CanPaneShowDetails);
		}

		[Fact]
		public void Floating_it_shows_the_text_whatever_the_pane_does()
		{
			var vm = NowCastRunning();
			vm.NowCastSelectedDetailsDock.Float();
			vm.SetPaneMinimized(TemporalMode.Now, true);
			Assert.True(vm.CanPaneShowDetails);
		}

		[Fact]
		public void Hidden_it_shows_nothing_until_the_text_is_sent_to_it()
		{
			var vm = NowCastRunning();
			vm.NowCastSelectedDetailsDock.Hide();
			Assert.False(vm.CanPaneShowDetails);
			Assert.False(vm.IsSelectedDetailsVisible);

			vm.OpenDetailsPane();
			Assert.True(vm.CanPaneShowDetails);
			Assert.True(vm.NowCastSelectedDetailsDock.IsDocked);
		}

		[Fact]
		public void Sending_the_text_to_a_floating_section_leaves_a_minimized_pane_alone()
		{
			var vm = NowCastRunning();
			vm.NowCastSelectedDetailsDock.Float();
			vm.SetPaneMinimized(TemporalMode.Now, true);
			vm.OpenDetailsPane();
			Assert.True(vm.IsNowPaneMinimized);
		}

		[Fact]
		public void The_view_menu_item_hides_only_the_running_modes_section()
		{
			var vm = NowCastRunning();
			var raised = 0;
			vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.IsSelectedDetailsVisible)) raised++; };
			vm.IsSelectedDetailsVisible = false;
			Assert.Equal(1, raised);
			Assert.False(vm.NowCastSelectedDetailsDock.IsVisible);
			Assert.True(vm.PastCastSelectedDetailsDock.IsVisible);
		}

		[Fact]
		public void A_floating_section_goes_away_with_its_mode_but_stays_floating()
		{
			var vm = NowCastRunning();
			vm.NowCastSelectedDetailsDock.Float();
			vm.ToggleTemporalMode(TemporalMode.Now);
			Assert.False(vm.IsNowCast);
			Assert.False(vm.NowCastSelectedDetailsDock.IsAvailable);
			Assert.False(vm.CanPaneShowDetails);
			Assert.True(vm.NowCastSelectedDetailsDock.IsFloating);
		}

		[Fact]
		public void Where_it_was_left_is_saved()
		{
			var settings = new AppSettings();
			NowCastRunning(settings).NowCastSelectedDetailsDock.Hide();
			Assert.False(TemporalSessionTests.New(settings).NowCastSelectedDetailsDock.IsVisible);
		}
	}
}
