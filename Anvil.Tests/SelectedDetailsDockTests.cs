using Anvil.Models;
using Anvil.Services;
using Anvil.ViewModels;
using DragDock;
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
			Assert.True(vm.HasSectionsOnScreen(TemporalMode.Now));
			return vm;
		}

		[Fact]
		public void Docked_it_shows_the_text_unless_it_is_shut_or_behind_another_tab()
		{
			var vm = NowCastRunning();
			var tree = vm.DockLayout.Tree;
			var section = vm.NowCastSelectedDetailsDock;
			Assert.True(vm.IsSelectedDetailsOnScreen);
			tree.SetShut(section.Id, true); // alone it never shuts: it gets as low as a strip (2026-12-29)
			Assert.True(vm.IsSelectedDetailsOnScreen);
			tree.SetShut(section.Id, false);

			vm.DockLayout.Dock(vm.WarningCardsDock, DockTarget.Item(section.Id, DockSide.Center));
			Assert.False(vm.IsSelectedDetailsOnScreen);
			tree.Activate(section.Id);
			Assert.True(vm.IsSelectedDetailsOnScreen);
			tree.SetShut(section.Id, true); // tabs together do
			Assert.False(vm.IsSelectedDetailsOnScreen);
		}

		[Fact]
		public void The_loading_screen_takes_the_docked_text_away_but_not_a_floating_one()
		{
			var vm = NowCastRunning();
			vm.OnLoadingScreenChanged(true);
			Assert.False(vm.IsSelectedDetailsOnScreen);
			vm.NowCastSelectedDetailsDock.Float();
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
		public void A_click_opens_a_shut_section_and_brings_one_behind_a_tab_to_the_front()
		{
			var vm = NowCastRunning();
			vm.DockLayout.Dock(vm.WarningCardsDock, DockTarget.Item(vm.NowCastSelectedDetailsDock.Id, DockSide.Center));
			vm.ShowDetails(Clicked());
			Assert.True(vm.IsSelectedDetailsOnScreen);

			vm.DockLayout.Tree.SetShut(vm.NowCastSelectedDetailsDock.Id, true);
			Assert.False(vm.IsSelectedDetailsOnScreen);
			vm.ShowDetails(Clicked());
			Assert.True(vm.IsSelectedDetailsOnScreen);
		}

		[Fact]
		public void A_click_brings_a_section_behind_a_tab_of_a_floating_window_to_the_front()
		{
			var vm = NowCastRunning();
			vm.DockLayout.Float(new DockGroup([vm.WarningCardsDock, vm.NowCastSelectedDetailsDock], vm.WarningCardsDock));
			Assert.False(vm.IsSelectedDetailsOnScreen);
			vm.ShowDetails(Clicked());
			Assert.True(vm.IsSelectedDetailsOnScreen);
			Assert.Equal(2, vm.DockLayout.GroupOf(vm.WarningCardsDock).Items.Count); // still together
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
