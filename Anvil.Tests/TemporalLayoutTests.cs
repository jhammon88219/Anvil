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

		[Fact]
		public void Each_combo_comes_back_as_it_was_left()
		{
			var s = new AppSettings();
			var vm = Running(s, TemporalMode.Now);
			vm.WarningCardsDock.Float();
			vm.WarningCardsDock.FloatingBounds = new DockItemBounds(10, 20, 300, 200);
			vm.SelectedDetailsHeight = 111;

			vm.ToggleTemporalMode(TemporalMode.Fore);                 // NowCast + ForeCast, first time: as it is
			Assert.True(vm.WarningCardsDock.IsFloating);
			vm.WarningCardsDock.Dock();
			vm.NowCastLayersDock.Hide();
			vm.SetPaneMinimized(TemporalMode.Fore, true);
			vm.SelectedDetailsHeight = 222;

			vm.ToggleTemporalMode(TemporalMode.Fore);                 // NowCast alone again
			Assert.True(vm.WarningCardsDock.IsFloating);
			Assert.Equal(new DockItemBounds(10, 20, 300, 200), vm.WarningCardsDock.FloatingBounds);
			Assert.True(vm.NowCastLayersDock.IsDocked);
			Assert.Equal(111, vm.SelectedDetailsHeight);

			vm.ToggleTemporalMode(TemporalMode.Fore);                 // and the two together
			Assert.True(vm.WarningCardsDock.IsDocked);
			Assert.Equal(DockItemState.Hidden, vm.NowCastLayersDock.State);
			Assert.True(vm.IsForePaneMinimized);
			Assert.Equal(222, vm.SelectedDetailsHeight);
		}

		[Fact]
		public void A_hidden_section_and_pane_stay_hidden_across_modes()
		{
			var vm = Running(new AppSettings(), TemporalMode.Now);
			vm.WarningCardsDock.Hide();
			vm.TogglePane(TemporalMode.Now);
			vm.ToggleTemporalMode(TemporalMode.Past);
			Assert.True(vm.IsPastPaneShown);
			vm.ToggleTemporalMode(TemporalMode.Now);
			Assert.True(vm.IsNowPaneHidden);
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
			vm.TogglePane(TemporalMode.Fore);

			var file = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(s))!;
			var again = Running(file);
			Assert.True(again.IsNowCast && again.IsForeCast);
			Assert.False(again.WarningCardsDock.IsVisible);
			Assert.True(again.IsForePaneHidden);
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
			var s = new AppSettings { NowCastOn = true, NowCastPaneMinimized = true, SelectedDetailsHeight = 99 };
			var vm = Running(s);
			Assert.True(vm.IsNowPaneMinimized);
			Assert.Equal(99, vm.SelectedDetailsHeight);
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
			vm.TogglePane(TemporalMode.Now);
			vm.SetPaneMinimized(TemporalMode.Fore, true);
			vm.SelectedDetailsCollapsed = true;
			var applied = 0;
			vm.TemporalLayoutApplied += (_, _) => applied++;

			Assert.Equal("NowCast + ForeCast", vm.TemporalLayoutName);
			vm.ResetTemporalLayout();
			Assert.True(vm.WarningCardsDock.IsDocked && vm.NowCastLayersDock.IsDocked);
			Assert.True(vm.IsNowPaneShown && vm.IsForePaneShown);
			Assert.False(vm.IsForePaneMinimized || vm.SelectedDetailsCollapsed);
			Assert.Equal(1, applied);

			vm.ToggleTemporalMode(TemporalMode.Fore);
			Assert.True(vm.WarningCardsDock.IsFloating);
		}

		[Fact]
		public void Views_pane_item_shows_the_pane_of_a_mode_it_turns_on()
		{
			var vm = Running(new AppSettings(), TemporalMode.Now, TemporalMode.Fore);
			vm.TogglePane(TemporalMode.Fore);                         // hidden
			vm.ToggleTemporalMode(TemporalMode.Fore);
			vm.TogglePane(TemporalMode.Fore);                         // asked for by name
			Assert.True(vm.IsForeCast && vm.IsForePaneShown);
		}

		// -- NowCast PAUSED by a forecast model --

		[Fact]
		public void A_drawing_model_keeps_NowCasts_sections_in_place_but_disabled()
		{
			var s = new AppSettings();
			var vm = Running(s, TemporalMode.Now, TemporalMode.Fore);
			vm.WarningCardsDock.Float();
			var paneChanges = 0;
			vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.IsNowPaneShown)) paneChanges++; };

			vm.ShortRange.IsShown = true;
			Assert.False(vm.IsNowCast);
			Assert.True(vm.IsNowCastPaused && vm.IsNowPaneShown);
			Assert.True(vm.WarningCardsDock.IsAvailable && vm.WarningCardsDock.IsFloating);
			Assert.False(vm.WarningCardsDock.IsEnabled || vm.NowCastLayersDock.IsEnabled || vm.NowCastSelectedDetailsDock.IsEnabled);
			Assert.True(vm.ForeCastLayersDock.IsEnabled);
			Assert.Equal(TemporalLayoutKeys.NowFore, s.TemporalLayoutKey);

			vm.ShortRange.IsShown = false;
			Assert.True(vm.IsNowCast && vm.WarningCardsDock.IsEnabled);
			Assert.False(vm.IsNowCastPaused);
			Assert.Equal(0, paneChanges);                             // it never left, not even for a moment
		}

		[Fact]
		public void View_hides_and_shows_a_paused_pane_without_starting_NowCast()
		{
			var vm = Running(new AppSettings(), TemporalMode.Now, TemporalMode.Fore);
			vm.ShortRange.IsShown = true;
			vm.TogglePane(TemporalMode.Now);
			Assert.False(vm.IsNowPaneShown);
			vm.TogglePane(TemporalMode.Now);
			Assert.True(vm.IsNowPaneShown);
			Assert.False(vm.IsNowCast);
		}

		[Fact]
		public void PastCast_ends_the_pause()
		{
			var s = new AppSettings();
			var vm = Running(s, TemporalMode.Now, TemporalMode.Fore);
			vm.ShortRange.IsShown = true;
			vm.ToggleTemporalMode(TemporalMode.Past);
			Assert.False(vm.IsNowCastPaused || vm.IsNowPaneShown || vm.WarningCardsDock.IsAvailable);
			Assert.Equal(TemporalLayoutKeys.Past, s.TemporalLayoutKey);
		}

		[Fact]
		public void Turning_ForeCast_off_while_paused_lands_in_NowCast_alone()
		{
			var s = new AppSettings();
			var vm = Running(s, TemporalMode.Now, TemporalMode.Fore);
			vm.ShortRange.IsShown = true;
			vm.ToggleTemporalMode(TemporalMode.Fore);
			Assert.True(vm.IsNowCast && vm.IsNowPaneShown && vm.WarningCardsDock.IsEnabled);
			Assert.Equal(TemporalLayoutKeys.Now, s.TemporalLayoutKey);
		}
	}
}
