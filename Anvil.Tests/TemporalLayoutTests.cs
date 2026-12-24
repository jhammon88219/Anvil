using System.Text.Json;
using Anvil.Models;
using Anvil.Services;
using Anvil.ViewModels;
using DragDock;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>
	/// A layout per mode combo (MapViewModel.TemporalLayouts.cs): each comes back as it was left, the first visit starts from what is
	/// there, and NowCast's sections keep their place while a forecast model has it paused.
	/// </summary>
	public class TemporalLayoutTests
	{
		private static MapViewModel Running(AppSettings settings, params TemporalMode[] modes)
		{
			var vm = TemporalSessionTests.New(settings);
			vm.RestoreTemporalSession();
			foreach (var mode in modes) vm.ToggleTemporalMode(mode);
			return vm;
		}

		// The map's room in a window of a fixed size: it says where the docked sections are, and how big.
		private static DockRect RoomLeft(MapViewModel vm) =>
			vm.DockLayout.Tree.Arrange(2400, 1000, new DockMetrics(388, 88, 24, 14, 100, 100)).Background!.Value;

		[Fact]
		public void Each_combo_comes_back_as_it_was_left()
		{
			var s = new AppSettings();
			var vm = Running(s, TemporalMode.Now);
			vm.WarningCardsDock.Float();
			vm.WarningCardsDock.FloatingBounds = new DockItemBounds(10, 20, 300, 200);
			vm.DockLayout.Dock(vm.NowCastLayersDock, DockTarget.Window(DockSide.Right));
			var alone = RoomLeft(vm);

			vm.ToggleTemporalMode(TemporalMode.Fore);                 // NowCast + ForeCast, first time: as it is
			Assert.True(vm.WarningCardsDock.IsFloating);
			vm.WarningCardsDock.Dock();
			vm.NowCastLayersDock.Hide();
			vm.DockLayout.Tree.SetShut(vm.ForeCastLayersDock.Id, true);
			vm.DockLayout.Dock(vm.NowCastActivityDock, DockTarget.Window(DockSide.Bottom));
			var together = RoomLeft(vm);
			Assert.NotEqual(alone, together);

			vm.ToggleTemporalMode(TemporalMode.Fore);                 // NowCast alone again
			Assert.True(vm.WarningCardsDock.IsFloating);
			Assert.Equal(new DockItemBounds(10, 20, 300, 200), vm.WarningCardsDock.FloatingBounds);
			Assert.True(vm.NowCastLayersDock.IsDocked);
			Assert.Equal(alone, RoomLeft(vm));

			vm.ToggleTemporalMode(TemporalMode.Fore);                 // and the two together
			Assert.True(vm.WarningCardsDock.IsDocked);
			Assert.Equal(DockItemState.Hidden, vm.NowCastLayersDock.State);
			Assert.False(vm.DockLayout.Tree.IsOpen(vm.ForeCastLayersDock.Id));
			Assert.Equal(together, RoomLeft(vm));
		}

		[Fact]
		public void A_hidden_section_stays_hidden_across_modes()
		{
			var vm = Running(new AppSettings(), TemporalMode.Now);
			vm.WarningCardsDock.Hide();
			vm.ToggleTemporalMode(TemporalMode.Past);
			Assert.True(vm.HasSectionsOnScreen(TemporalMode.Past));
			vm.ToggleTemporalMode(TemporalMode.Now);
			Assert.False(vm.WarningCardsDock.IsVisible);
		}

		[Fact]
		public void Another_combos_visit_leaves_a_first_visit_the_last_NowCast_layout()
		{
			// PastCast's layout holds PastCast's sections only, so it cannot carry an old copy of NowCast's back.
			var vm = Running(new AppSettings(), TemporalMode.Now, TemporalMode.Past, TemporalMode.Now);
			vm.WarningCardsDock.Float();
			vm.ToggleTemporalMode(TemporalMode.Past);
			vm.ToggleTemporalMode(TemporalMode.Fore);
			vm.ToggleTemporalMode(TemporalMode.Now);                  // NowCast + ForeCast for the first time
			Assert.True(vm.WarningCardsDock.IsFloating);
		}

		[Fact]
		public void The_layouts_come_back_from_the_settings_file()
		{
			var s = new AppSettings();
			var vm = Running(s, TemporalMode.Now);
			vm.WarningCardsDock.Float();
			vm.ToggleTemporalMode(TemporalMode.Fore);
			vm.WarningCardsDock.Hide();
			vm.ForeCastLayersDock.Hide();

			var file = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(s))!;
			var again = Running(file);
			Assert.True(again.IsNowCast && again.IsForeCast);
			Assert.False(again.WarningCardsDock.IsVisible);
			Assert.False(again.ForeCastLayersDock.IsVisible);
			again.ToggleTemporalMode(TemporalMode.Fore);
			Assert.True(again.WarningCardsDock.IsFloating);
		}

		[Fact]
		public void Restoring_two_modes_is_not_a_visit_to_the_first_alone()
		{
			var s = new AppSettings();
			var vm = Running(s, TemporalMode.Now, TemporalMode.Fore);
			vm.WarningCardsDock.Hide();
			s.TemporalLayouts = new();                                // NowCast alone was never seen

			var again = Running(s);
			Assert.False(again.WarningCardsDock.IsVisible);
			Assert.Empty(s.TemporalLayouts);
			Assert.Equal(TemporalLayoutKeys.NowFore, s.TemporalLayoutKey);
		}

		[Fact]
		public void A_layout_from_before_there_was_one_per_combo_goes_to_the_first_that_runs()
		{
			// Such a file has no places, only docked, floating and hidden: every section then starts in its first place.
			var old = new DockLayout();
			old.Add(MapViewModel.WarningCardsDockId, "Warning Cards", null!, "NowCast").Hide();
			var s = new AppSettings { NowCastOn = true, DockLayout = old.Save() with { Tree = null } };
			var vm = Running(s);
			Assert.False(vm.WarningCardsDock.IsVisible);
			Assert.True(vm.NowCastLayersDock.IsDocked && vm.DockLayout.Tree.IsOpen(vm.NowCastLayersDock.Id));
			Assert.Equal(TemporalLayoutKeys.Now, s.TemporalLayoutKey);
		}

		[Fact]
		public void Everything_off_and_closing_change_no_layout()
		{
			var s = new AppSettings();
			var vm = Running(s, TemporalMode.Now);
			vm.WarningCardsDock.Hide();
			vm.ToggleTemporalMode(TemporalMode.Now);
			Assert.False(vm.CanResetTemporalLayout);
			Assert.Equal(TemporalLayoutKeys.Now, s.TemporalLayoutKey);
			vm.ToggleTemporalMode(TemporalMode.Now);
			vm.Shutdown();
			vm.ToggleTemporalMode(TemporalMode.Fore);
			Assert.Equal(TemporalLayoutKeys.Now, s.TemporalLayoutKey);
		}

		[Fact]
		public void Reset_puts_only_the_running_combo_back()
		{
			var s = new AppSettings();
			var vm = Running(s, TemporalMode.Now);
			vm.WarningCardsDock.Float();
			vm.ToggleTemporalMode(TemporalMode.Fore);
			vm.NowCastLayersDock.Hide();
			vm.DockLayout.Tree.SetShut(vm.ForeCastLayersDock.Id, true);
			vm.DockLayout.Dock(vm.ForeCastActivityDock, DockTarget.Window(DockSide.Left));

			Assert.Equal("NowCast + ForeCast", vm.TemporalLayoutName);
			vm.ResetTemporalLayout();
			Assert.True(vm.WarningCardsDock.IsDocked && vm.NowCastLayersDock.IsDocked);
			Assert.True(vm.HasSectionsOnScreen(TemporalMode.Now) && vm.HasSectionsOnScreen(TemporalMode.Fore));
			Assert.True(vm.DockLayout.Tree.IsOpen(vm.ForeCastLayersDock.Id));
			Assert.Equal(RoomLeft(Running(new AppSettings(), TemporalMode.Now, TemporalMode.Fore)), RoomLeft(vm));

			vm.ToggleTemporalMode(TemporalMode.Fore);
			Assert.True(vm.WarningCardsDock.IsFloating);
		}

		// -- NowCast PAUSED by a forecast model --

		[Fact]
		public void A_drawing_model_keeps_NowCasts_sections_in_place_but_disabled()
		{
			var s = new AppSettings();
			var vm = Running(s, TemporalMode.Now, TemporalMode.Fore);
			vm.WarningCardsDock.Float();
			var changes = 0;
			vm.NowCastLayersDock.AvailabilityChanged += (_, _) => { if (!vm.NowCastLayersDock.IsAvailable) changes++; };

			vm.ShortRange.IsShown = true;
			Assert.False(vm.IsNowCast);
			Assert.True(vm.IsNowCastPaused && vm.HasSectionsOnScreen(TemporalMode.Now));
			Assert.True(vm.WarningCardsDock.IsAvailable && vm.WarningCardsDock.IsFloating);
			Assert.False(vm.WarningCardsDock.IsEnabled || vm.NowCastLayersDock.IsEnabled || vm.NowCastSelectedDetailsDock.IsEnabled);
			Assert.True(vm.ForeCastLayersDock.IsEnabled);
			Assert.Equal(TemporalLayoutKeys.NowFore, s.TemporalLayoutKey);

			vm.ShortRange.IsShown = false;
			Assert.True(vm.IsNowCast && vm.WarningCardsDock.IsEnabled);
			Assert.False(vm.IsNowCastPaused);
			Assert.Equal(0, changes);                                 // it never left, not even for a moment
		}

		[Fact]
		public void PastCast_ends_the_pause()
		{
			var s = new AppSettings();
			var vm = Running(s, TemporalMode.Now, TemporalMode.Fore);
			vm.ShortRange.IsShown = true;
			vm.ToggleTemporalMode(TemporalMode.Past);
			Assert.False(vm.IsNowCastPaused || vm.HasSectionsOnScreen(TemporalMode.Now) || vm.WarningCardsDock.IsAvailable);
			Assert.Equal(TemporalLayoutKeys.Past, s.TemporalLayoutKey);
		}

		[Fact]
		public void Turning_ForeCast_off_while_paused_lands_in_NowCast_alone()
		{
			var s = new AppSettings();
			var vm = Running(s, TemporalMode.Now, TemporalMode.Fore);
			vm.ShortRange.IsShown = true;
			vm.ToggleTemporalMode(TemporalMode.Fore);
			Assert.True(vm.IsNowCast && vm.HasSectionsOnScreen(TemporalMode.Now) && vm.WarningCardsDock.IsEnabled);
			Assert.Equal(TemporalLayoutKeys.Now, s.TemporalLayoutKey);
		}
	}
}
