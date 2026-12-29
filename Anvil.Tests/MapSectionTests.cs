using System.Linq;
using Anvil.Models;
using Anvil.Services;
using Anvil.ViewModels;
using DragDock;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>The map as a section (MapViewModel.MapDock): the switch, what each mode combo remembers of it, and the loading screen.</summary>
	public class MapSectionTests
	{
		private static MapViewModel Running(AppSettings settings, params TemporalMode[] modes)
		{
			var vm = TemporalSessionTests.New(settings);
			vm.RestoreTemporalSession();
			foreach (var mode in modes) vm.ToggleTemporalMode(mode);
			return vm;
		}

		private static DockArrangement Arranged(MapViewModel vm) => vm.DockLayout.Tree.Arrange(2400, 1000, new DockMetrics(390, 96, 32, 6, 100, 100));

		[Fact]
		public void The_map_starts_as_the_background_and_becomes_a_section_where_it_was()
		{
			var vm = Running(new AppSettings(), TemporalMode.Now);
			Assert.False(vm.MapDock.IsVisible);
			var room = Arranged(vm).Background!.Value;
			vm.MapDock.IsVisible = true;
			var cell = Arranged(vm).Cells.Single(c => c.ItemIds.Contains(MapViewModel.MapDockId));
			Assert.True(cell.IsCenter);
			Assert.Equal(room, cell.Rect);
		}

		[Fact]
		public void Each_combo_remembers_its_own_and_so_does_the_next_start()
		{
			var s = new AppSettings();
			var vm = Running(s, TemporalMode.Now);
			vm.MapDock.Show();
			vm.DockLayout.Dock(vm.MapDock, DockTarget.Item(MapViewModel.NowCastLayersDockId, DockSide.Center));

			vm.ToggleTemporalMode(TemporalMode.Fore);     // the first visit is as it is on screen
			Assert.True(vm.MapDock.IsVisible);
			vm.MapDock.Hide();
			vm.ToggleTemporalMode(TemporalMode.Fore);
			Assert.True(vm.MapDock.IsVisible);
			Assert.False(vm.DockLayout.Tree.IsInCenter(MapViewModel.MapDockId));

			var next = TemporalSessionTests.New(s);
			next.RestoreTemporalSession();
			Assert.True(next.MapDock.IsVisible);
			Assert.Equal(vm.DockLayout.Tree.TabsOf(MapViewModel.MapDockId)!.ItemIds, next.DockLayout.Tree.TabsOf(MapViewModel.MapDockId)!.ItemIds);
			next.ToggleTemporalMode(TemporalMode.Fore);
			Assert.False(next.MapDock.IsVisible);
		}

		[Fact]
		public void The_loading_screen_covers_only_the_map_while_that_is_a_section()
		{
			var vm = Running(new AppSettings(), TemporalMode.Past);
			vm.MapDock.Show();
			vm.DockLayout.PutInCenter(vm.PastCastLayersDock);
			Assert.False(vm.DockLayout.IsOpen(vm.MapDock));

			vm.OnLoadingScreenChanged(true);
			Assert.True(vm.AreSectionsShown);
			Assert.True(vm.DockLayout.IsOpen(vm.MapDock)); // or the screen would be behind the layers

			vm.MapDock.Hide();                              // switched while it loads
			Assert.False(vm.AreSectionsShown);
			vm.MapDock.Show();
			Assert.True(vm.AreSectionsShown);
			vm.MapDock.Hide();
			vm.OnLoadingScreenChanged(false);
			Assert.True(vm.AreSectionsShown);
		}

		[Fact]
		public void A_loading_screen_leaves_the_map_the_background()
		{
			var vm = Running(new AppSettings(), TemporalMode.Past);
			vm.OnLoadingScreenChanged(true);
			Assert.False(vm.MapDock.IsVisible || vm.AreSectionsShown);
		}

		[Fact]
		public void Clicked_text_shows_even_if_its_section_waits_in_the_center()
		{
			var vm = Running(new AppSettings(), TemporalMode.Now);
			vm.MapDock.Show();
			vm.DockLayout.PutInCenter(vm.NowCastSelectedDetailsDock);
			vm.MapDock.Hide();
			Assert.False(vm.IsSelectedDetailsOnScreen);
			vm.DockLayout.Open(vm.NowCastSelectedDetailsDock);
			Assert.True(vm.NowCastSelectedDetailsDock.IsFloating && vm.IsSelectedDetailsOnScreen);
		}
	}
}
