using Anvil.Models;
using Anvil.Services;
using Anvil.ViewModels;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>
	/// The Selected Details section as a DragDock item (docked, floating, hidden): whether it is on screen
	/// (<see cref="MapViewModel.IsSelectedDetailsOnScreen"/>), and how a click on the map brings it back.
	/// </summary>
	public class SelectedDetailsDockTests
	{
		private static MapPopup Clicked(string title = "TOR") => new(title, "#FF0000", false, []);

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
			Assert.True(vm.IsSelectedDetailsOnScreen);
			vm.SetPaneMinimized(TemporalMode.Now, true);
			Assert.False(vm.IsSelectedDetailsOnScreen);
		}

		[Fact]
		public void Floating_it_shows_the_text_whatever_the_pane_does()
		{
			var vm = NowCastRunning();
			vm.NowCastSelectedDetailsDock.Float();
			vm.SetPaneMinimized(TemporalMode.Now, true);
			Assert.True(vm.IsSelectedDetailsOnScreen);
		}

		[Fact]
		public void A_click_brings_a_hidden_section_back_where_it_was()
		{
			var vm = NowCastRunning();
			vm.NowCastSelectedDetailsDock.Hide();
			Assert.False(vm.IsSelectedDetailsOnScreen);
			vm.ShowDetails(Clicked());
			Assert.True(vm.IsSelectedDetailsOnScreen);
			Assert.True(vm.NowCastSelectedDetailsDock.IsDocked);

			vm.NowCastSelectedDetailsDock.Float();
			vm.NowCastSelectedDetailsDock.Hide();
			vm.ShowDetails(Clicked());
			Assert.True(vm.NowCastSelectedDetailsDock.IsFloating);
		}

		[Fact]
		public void A_click_opens_the_minimized_or_hidden_pane_the_section_is_docked_in()
		{
			var vm = NowCastRunning();
			vm.SetPaneMinimized(TemporalMode.Now, true);
			vm.ShowDetails(Clicked());
			Assert.False(vm.IsNowPaneMinimized);

			vm.TogglePane(TemporalMode.Now);
			Assert.False(vm.IsNowPaneShown);
			vm.ShowDetails(Clicked());
			Assert.True(vm.IsNowPaneShown);
			Assert.True(vm.IsSelectedDetailsOnScreen);
		}

		[Fact]
		public void A_click_leaves_the_pane_alone_while_the_section_floats()
		{
			var vm = NowCastRunning();
			vm.NowCastSelectedDetailsDock.Float();
			vm.SetPaneMinimized(TemporalMode.Now, true);
			vm.ShowDetails(Clicked());
			Assert.True(vm.IsNowPaneMinimized);
		}

		[Fact]
		public void Text_that_arrives_later_brings_nothing_back()
		{
			var vm = NowCastRunning();
			var waiting = Clicked("Getting the text");
			vm.ShowDetails(waiting);
			vm.NowCastSelectedDetailsDock.Hide(); // put away while the text was on its way
			vm.CompleteDetails(waiting, Clicked("The text"));
			Assert.Equal("The text", vm.ClickedDetails!.Title);
			Assert.False(vm.IsSelectedDetailsOnScreen);

			// Another click came in between: the late text is not shown over it.
			vm.ShowDetails(Clicked("Another"));
			vm.CompleteDetails(waiting, Clicked("Late"));
			Assert.Equal("Another", vm.ClickedDetails!.Title);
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
			Assert.False(vm.IsSelectedDetailsOnScreen);
			Assert.True(vm.NowCastSelectedDetailsDock.IsFloating);
		}

		[Fact]
		public void The_text_leaves_the_section_when_it_is_cleared()
		{
			// 2026-12-22 (S50): the section kept showing it. It shows by HasClickedDetails, so that must say so, and be raised.
			var vm = NowCastRunning();
			var seen = new System.Collections.Generic.List<bool>();
			vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.HasClickedDetails)) seen.Add(vm.HasClickedDetails); };
			vm.ShowDetails(Clicked());
			vm.ClearDetails();
			vm.ClearDetails(); // nothing left to clear: nothing raised
			Assert.Equal(new[] { true, false }, seen);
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
