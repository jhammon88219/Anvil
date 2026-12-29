using System;
using System.Linq;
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
			vm.DockLayout.Tree.Arrange(2400, 1000, new DockMetrics(390, 96, 32, 6, 100, 100)).Background!.Value;

		// Every section gets as low as a strip and never shuts alone (2026-12-29), but two as tabs do, with another section in their column.
		private static void ShutAsTabs(MapViewModel vm, DockItem front, DockItem behind)
		{
			vm.DockLayout.Dock(behind, DockTarget.Item(front.Id, DockSide.Center));
			vm.DockLayout.Tree.Activate(front.Id);
			Assert.True(vm.DockLayout.Tree.IsOpen(front.Id));
			vm.DockLayout.Tree.SetShut(front.Id, true);
			Assert.False(vm.DockLayout.Tree.IsOpen(front.Id));
		}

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
			ShutAsTabs(vm, vm.NowCastSelectedDetailsDock, vm.WarningCardsDock);
			vm.DockLayout.Dock(vm.ForeCastActivityDock, DockTarget.Window(DockSide.Bottom));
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
			Assert.Equal(vm.NowCastSelectedDetailsDock.Id, vm.DockLayout.Tree.ActiveIn(vm.DockLayout.Tree.TabsOf(vm.WarningCardsDock.Id)!));
			Assert.False(vm.DockLayout.Tree.IsOpen(vm.NowCastSelectedDetailsDock.Id));
			Assert.Equal(together, RoomLeft(vm));
		}

		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public void A_section_moved_into_ForeCasts_column_leaves_NowCasts_widths_alone(bool withRightSide)
		{
			var vm = Running(new AppSettings(), TemporalMode.Now);
			if (withRightSide) vm.DockLayout.Dock(vm.NowCastLayersDock, DockTarget.Window(DockSide.Right));
			var alone = RoomLeft(vm);

			vm.ToggleTemporalMode(TemporalMode.Fore);
			vm.DockLayout.Dock(vm.NowCastSelectedDetailsDock, DockTarget.Item(vm.ForeCastLayersDock.Id, DockSide.Bottom));
			vm.ToggleTemporalMode(TemporalMode.Fore);
			var again = RoomLeft(vm);
			Assert.Equal(alone.X, again.X, 3);
			Assert.Equal(alone.Width, again.Width, 3);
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
			vm.DockLayout.Dock(vm.NowCastSelectedDetailsDock, DockTarget.Item(vm.ForeCastLayersDock.Id, DockSide.Bottom));
			ShutAsTabs(vm, vm.ForeCastLayersDock, vm.ForeCastActivityDock);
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

		// -- THE RADAR CONSOLE, one section for every mode --

		private static readonly RadarOption Ktlx = new("KTLX", new RadarSite("KTLX", "Norman", 35.333, -97.278));

		[Fact]
		public void The_radar_console_shows_only_while_a_site_or_a_model_plays_and_says_whose()
		{
			var vm = Running(new AppSettings(), TemporalMode.Now, TemporalMode.Fore);
			var full = RoomLeft(vm);
			Assert.False(vm.RadarConsoleDock.IsAvailable);

			vm.Radar.SelectedRadarOption = Ktlx;
			Assert.True(vm.RadarConsoleDock.IsAvailable);
			Assert.Equal("NowCast", vm.RadarConsoleDock.Group);
			Assert.Equal(1000 - 40 - 6, full.Height, 3);              // the map tools alone under the map are a strip
			Assert.Equal(1000 - 40 - 6, RoomLeft(vm).Height, 3);      // and stay one with the console, a strip too, beside them

			vm.ShortRange.IsShown = true;
			Assert.Equal((true, "ForeCast"), (vm.RadarConsoleDock.IsAvailable, vm.RadarConsoleDock.Group));
			vm.ShortRange.IsComparing = true;                         // radar's console runs, and the model follows it
			Assert.Equal("NowCast", vm.RadarConsoleDock.Group);

			vm.ShortRange.IsShown = false;
			vm.Radar.SelectedRadarOption = null;
			Assert.False(vm.RadarConsoleDock.IsAvailable);
			Assert.Equal(full, RoomLeft(vm));
			vm.Radar.IsPastEventMode = true;
			Assert.Equal("PastCast", vm.RadarConsoleDock.Group);
		}

		[Fact]
		public void Each_combo_remembers_its_own_radar_console()
		{
			var vm = Running(new AppSettings(), TemporalMode.Now);
			vm.DockLayout.Dock(vm.RadarConsoleDock, DockTarget.Item(vm.NowCastLayersDock.Id, DockSide.Bottom));
			vm.ToggleTemporalMode(TemporalMode.Fore);
			vm.RadarConsoleDock.Hide();
			vm.ToggleTemporalMode(TemporalMode.Fore);
			Assert.True(vm.RadarConsoleDock.IsVisible);
			vm.ToggleTemporalMode(TemporalMode.Fore);
			Assert.False(vm.RadarConsoleDock.IsVisible);
			vm.ResetTemporalLayout();
			Assert.True(vm.RadarConsoleDock.IsDocked);
		}

		[Fact]
		public void A_layout_saved_before_the_radar_console_gets_it_under_the_map()
		{
			var s = new AppSettings();
			var vm = Running(s, TemporalMode.Now);
			vm.DockLayout.Dock(vm.NowCastLayersDock, DockTarget.Window(DockSide.Right));
			var id = MapViewModel.RadarConsoleDockId;
			var old = s.DockLayout!;
			s.DockLayout = new DockLayoutState(old.Version, old.Items.Where(i => i.Key != id).ToDictionary(i => i.Key, i => i.Value))
			{
				Tree = Without(old.Tree!, id),
				Floats = old.Floats,
			};
			var again = Running(s);
			again.Radar.SelectedRadarOption = Ktlx;
			Assert.Equal(1000 - 40 - 6, RoomLeft(again).Height, 3);
			again.MapToolsDock.Hide();                                // so it is the console that holds that place
			Assert.Equal(1000 - 40 - 6, RoomLeft(again).Height, 3);
			again.RadarConsoleDock.Hide();
			Assert.Equal(1000, RoomLeft(again).Height, 3);
		}

		// -- PRODUCTS AND TILTS, and MAP TOOLS: every mode's too --

		private static DockRect PlaceOf(MapViewModel vm, DockItem section) =>
			vm.DockLayout.Tree.Arrange(2400, 1000, new DockMetrics(390, 96, 32, 6, 100, 100)).Cells.Single(c => c.ItemIds.Contains(section.Id)).Rect;

		[Fact]
		public void Products_and_tilts_is_there_whenever_a_pane_draws_something()
		{
			var vm = Running(new AppSettings(), TemporalMode.Now, TemporalMode.Fore);
			Assert.False(vm.ProductsAndTiltsDock.IsAvailable);
			vm.Radar.SelectedRadarOption = Ktlx;
			Assert.Equal((true, "NowCast"), (vm.ProductsAndTiltsDock.IsAvailable, vm.ProductsAndTiltsDock.Group));
			vm.ShortRange.IsShown = true;
			Assert.Equal((true, "ForeCast"), (vm.ProductsAndTiltsDock.IsAvailable, vm.ProductsAndTiltsDock.Group));
			var row = Assert.Single(vm.ProductsAndTilts.Panes, p => p.IsRowShown); // the model is over the whole map: one row, nothing to pick
			Assert.True(row.IsModel && !row.CanPickProduct && !row.CanPickTilt);
			Assert.Equal("HRRR", row.What);
			Assert.Equal(1, vm.ProductsAndTilts.RowCount);
		}

		[Fact]
		public void Compared_with_radar_the_model_is_only_the_second_panes()
		{
			var vm = Running(new AppSettings(), TemporalMode.Now, TemporalMode.Fore);
			vm.Radar.SelectedRadarOption = Ktlx;
			vm.ShortRange.IsShown = true;
			vm.ShortRange.IsComparing = true;
			Assert.Equal([("Pane 1", "Ref", false), ("Pane 2", "HRRR", true)],
				vm.ProductsAndTilts.Panes.Where(p => p.IsRowShown).Select(p => (p.Name, p.What, p.IsModel)));
			Assert.Equal(2, vm.ProductsAndTilts.RowCount);
		}

		[Fact]
		public void Map_tools_are_always_there_and_dock_float_and_hide_like_any_section()
		{
			var vm = TemporalSessionTests.New(new AppSettings());
			Assert.True(vm.MapToolsDock.IsAvailable && vm.MapToolsDock.IsDocked);
			Assert.Equal("", vm.MapToolsDock.Group);

			vm = Running(new AppSettings(), TemporalMode.Now);
			vm.Radar.SelectedRadarOption = Ktlx;
			foreach (var section in new[] { vm.MapToolsDock, vm.ProductsAndTiltsDock })
			{
				vm.DockLayout.Dock(section, DockTarget.Window(DockSide.Right));
				Assert.True(PlaceOf(vm, section).X > RoomLeft(vm).X);
				vm.DockLayout.Dock(section, DockTarget.Item(vm.NowCastLayersDock.Id, DockSide.Bottom));
				Assert.Equal(PlaceOf(vm, vm.NowCastLayersDock).X, PlaceOf(vm, section).X);
				section.Float();
				Assert.True(section.IsFloating);
				section.Hide();
				Assert.False(section.IsVisible);
				vm.ToggleTemporalMode(TemporalMode.Fore);             // each combo has its own copy
				section.Show();
				vm.ToggleTemporalMode(TemporalMode.Fore);
				Assert.False(section.IsVisible);
			}
			vm.ResetTemporalLayout();
			Assert.True(vm.MapToolsDock.IsDocked && vm.ProductsAndTiltsDock.IsDocked);
		}

		[Fact]
		public void A_layout_saved_before_the_two_new_sections_gets_them_at_their_places()
		{
			var s = new AppSettings();
			var vm = Running(s, TemporalMode.Now);
			vm.DockLayout.Dock(vm.NowCastLayersDock, DockTarget.Window(DockSide.Right));
			string[] ids = [MapViewModel.ProductsAndTiltsDockId, MapViewModel.MapToolsDockId];
			var old = s.DockLayout!;
			s.DockLayout = new DockLayoutState(old.Version, old.Items.Where(i => !ids.Contains(i.Key)).ToDictionary(i => i.Key, i => i.Value))
			{
				Tree = ids.Aggregate(old.Tree!, Without),
				Floats = old.Floats,
			};
			var again = Running(s);
			again.Radar.SelectedRadarOption = Ktlx;
			var tools = PlaceOf(again, again.MapToolsDock);
			var console = PlaceOf(again, again.RadarConsoleDock);
			Assert.True(tools.Y == console.Y && tools.X < console.X);
			var products = PlaceOf(again, again.ProductsAndTiltsDock);
			var cards = PlaceOf(again, again.WarningCardsDock);
			Assert.True(products.X == cards.X && products.Y < cards.Y);
		}

		[Fact]
		public void Map_tools_is_a_strip_a_column_or_a_section_by_where_it_is_dropped()
		{
			var vm = Running(new AppSettings(), TemporalMode.Now);
			DockCell Drop(DockTarget target)
			{
				Assert.True(vm.DockLayout.Dock(vm.MapToolsDock, target));
				return vm.DockLayout.Tree.Arrange(2400, 1000, new DockMetrics(390, 96, 32, 6, 100, 100)).Cells.Single(c => c.ItemIds.Contains(vm.MapToolsDock.Id));
			}

			var above = Drop(DockTarget.Background(DockSide.Top));
			Assert.Equal((40, DockShape.Strip), (Math.Round(above.Rect.Height, 3), above.Shape));
			var beside = Drop(DockTarget.Background(DockSide.Right));
			Assert.Equal((40, DockShape.Column), (Math.Round(beside.Rect.Width, 3), beside.Shape));
			Assert.Equal(DockShape.Section, Drop(DockTarget.Item(vm.NowCastLayersDock.Id, DockSide.Bottom) with { Part = 0.3 }).Shape);
		}

		[Fact]
		public void The_radar_console_starts_as_a_strip_and_is_never_a_column()
		{
			var vm = Running(new AppSettings(), TemporalMode.Now);
			vm.Radar.SelectedRadarOption = Ktlx;
			DockCell Cell(double height = 1000) => vm.DockLayout.Tree.Arrange(2400, height, new DockMetrics(390, 96, 32, 6, 100, 100)).Cells
				.Single(c => c.ItemIds.Contains(vm.RadarConsoleDock.Id));

			foreach (var height in new[] { 1000, 2000 })
				Assert.Equal((40, DockShape.Strip), (Math.Round(Cell(height).Rect.Height, 3), Cell(height).Shape));
			Assert.True(vm.DockLayout.Dock(vm.RadarConsoleDock, DockTarget.Background(DockSide.Right)));
			Assert.True(Cell().Rect.Width >= 390);
			Assert.Equal(DockShape.Section, Cell().Shape);
		}

		[Theory]
		[InlineData(TemporalMode.Now)]
		[InlineData(TemporalMode.Past)]
		[InlineData(TemporalMode.Fore)]
		public void Activity_starts_as_a_strip_and_is_never_a_column(TemporalMode mode)
		{
			var vm = Running(new AppSettings(), mode);
			var section = mode == TemporalMode.Now ? vm.NowCastActivityDock : mode == TemporalMode.Past ? vm.PastCastActivityDock : vm.ForeCastActivityDock;
			DockCell Cell(double height = 1000) => vm.DockLayout.Tree.Arrange(2400, height, new DockMetrics(390, 96, 32, 6, 100, 100)).Cells
				.Single(c => c.ItemIds.Contains(section.Id));

			foreach (var height in new[] { 1000, 2000 })
				Assert.Equal((40, DockShape.Strip), (Math.Round(Cell(height).Rect.Height, 3), Cell(height).Shape));
			Assert.True(vm.DockLayout.Dock(section, DockTarget.Background(DockSide.Right)));
			Assert.True(Cell().Rect.Width >= 390);
			Assert.Equal(DockShape.Section, Cell().Shape);
		}

		[Fact]
		public void Products_and_tilts_starts_as_cards_and_gets_as_low_as_a_strip()
		{
			var vm = Running(new AppSettings(), TemporalMode.Now);
			vm.Radar.SelectedRadarOption = Ktlx;
			DockCell Cell() => vm.DockLayout.Tree.Arrange(2400, 1000, new DockMetrics(390, 96, 32, 6, 100, 100)).Cells
				.Single(c => c.ItemIds.Contains(vm.ProductsAndTiltsDock.Id));

			Assert.Equal(DockShape.Section, Cell().Shape);
			Assert.True(Cell().Rect.Height >= 218, $"{Cell().Rect.Height}");
			Assert.True(vm.DockLayout.Dock(vm.ProductsAndTiltsDock, DockTarget.Background(DockSide.Top)));
			Assert.Equal((40, DockShape.Strip), (Math.Round(Cell().Rect.Height, 3), Cell().Shape));
			Assert.True(vm.DockLayout.Dock(vm.ProductsAndTiltsDock, DockTarget.Background(DockSide.Right)));
			Assert.True(Cell().Rect.Width >= 390);
			Assert.Equal(DockShape.Section, Cell().Shape);
		}

		[Fact]
		public void Warning_cards_start_as_cards_and_get_as_low_as_a_strip()
		{
			var vm = Running(new AppSettings(), TemporalMode.Now);
			DockCell Cell() => vm.DockLayout.Tree.Arrange(2400, 1000, new DockMetrics(390, 96, 32, 6, 100, 100)).Cells
				.Single(c => c.ItemIds.Contains(vm.WarningCardsDock.Id));

			Assert.Equal(DockShape.Section, Cell().Shape);
			Assert.True(Cell().Rect.Height >= 219, $"{Cell().Rect.Height}");
			Assert.True(vm.DockLayout.Dock(vm.WarningCardsDock, DockTarget.Background(DockSide.Bottom)));
			Assert.Equal((40, DockShape.Strip), (Math.Round(Cell().Rect.Height, 3), Cell().Shape));
			Assert.True(vm.DockLayout.Dock(vm.WarningCardsDock, DockTarget.Background(DockSide.Right)));
			Assert.True(Cell().Rect.Width >= 390);                   // never a column
		}

		[Theory]
		[InlineData(TemporalMode.Now)]
		[InlineData(TemporalMode.Past)]
		public void Selected_details_starts_with_its_text_and_gets_as_low_as_a_strip(TemporalMode mode)
		{
			var vm = Running(new AppSettings(), mode);
			var section = mode == TemporalMode.Now ? vm.NowCastSelectedDetailsDock : vm.PastCastSelectedDetailsDock;
			DockCell Cell() => vm.DockLayout.Tree.Arrange(2400, 1000, new DockMetrics(390, 96, 32, 6, 100, 100)).Cells
				.Single(c => c.ItemIds.Contains(section.Id));

			Assert.Equal(DockShape.Section, Cell().Shape);
			Assert.True(Cell().Rect.Height >= 150, $"{Cell().Rect.Height}");
			Assert.True(vm.DockLayout.Dock(section, DockTarget.Background(DockSide.Bottom)));
			Assert.Equal((40, DockShape.Strip), (Math.Round(Cell().Rect.Height, 3), Cell().Shape));
			Assert.True(vm.DockLayout.Dock(section, DockTarget.Background(DockSide.Right)));
			Assert.True(Cell().Rect.Width >= 390);                   // never a column
		}

		private static DockNodeState Without(DockNodeState node, string id) => node with
		{
			ItemIds = node.ItemIds?.Where(i => i != id).ToList(),
			Children = node.Children?.Select(c => Without(c, id)).Where(c => c.Kind != DockNodeKind.Tabs || c.ItemIds!.Count > 0).ToList(),
		};

		// -- NAMED LAYOUTS (one name covers every combo) --

		private static string Names(MapViewModel vm) => string.Join(" ", vm.NamedLayouts.Rows.Select(r => r.IsCurrent ? $"[{r.Name}]" : r.Name));

		private static AppSettings ThroughTheFile(AppSettings s) => JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(s))!;

		[Fact]
		public void One_name_covers_every_combo()
		{
			var vm = Running(new AppSettings(), TemporalMode.Now);
			vm.NamedLayouts.SaveAs("Chase day");
			vm.WarningCardsDock.Float();
			vm.ToggleTemporalMode(TemporalMode.Fore);
			vm.ForeCastLayersDock.Hide();
			Assert.Equal("Default [Chase day]", Names(vm));

			vm.NamedLayouts.Pick(vm.NamedLayouts.Rows[0]);            // Default never saw the two together: as it is
			vm.ToggleTemporalMode(TemporalMode.Fore);
			Assert.True(vm.WarningCardsDock.IsDocked);
			vm.NamedLayouts.Pick(vm.NamedLayouts.Rows[1]);
			Assert.True(vm.WarningCardsDock.IsFloating);
			vm.ToggleTemporalMode(TemporalMode.Fore);
			Assert.False(vm.ForeCastLayersDock.IsVisible);
		}

		[Fact]
		public void Layouts_from_before_the_names_become_Default()
		{
			var s = new AppSettings();
			var vm = Running(s, TemporalMode.Now);
			vm.WarningCardsDock.Float();
			vm.ToggleTemporalMode(TemporalMode.Fore);
			vm.WarningCardsDock.Hide();
			s.NamedLayouts = null;

			var again = Running(ThroughTheFile(s));
			Assert.Equal("[Default]", Names(again));
			Assert.True(again.NamedLayouts.IsAutoSaved && !again.NamedLayouts.HasChanges);
			Assert.False(again.WarningCardsDock.IsVisible);
			again.ToggleTemporalMode(TemporalMode.Fore);
			Assert.True(again.WarningCardsDock.IsFloating);
		}

		[Fact]
		public void Every_named_layout_comes_back_from_the_settings_file()
		{
			var s = new AppSettings();
			var vm = Running(s, TemporalMode.Now);
			vm.NamedLayouts.SaveAs("Chase day");
			vm.WarningCardsDock.Hide();
			vm.NamedLayouts.Pick(vm.NamedLayouts.Rows[0]);
			vm.NowCastLayersDock.Hide();

			var again = Running(ThroughTheFile(s));
			Assert.Equal("[Default] Chase day", Names(again));
			Assert.True(again.WarningCardsDock.IsVisible && !again.NowCastLayersDock.IsVisible);
			again.NamedLayouts.Pick(again.NamedLayouts.Numbered(2)!);
			Assert.True(!again.WarningCardsDock.IsVisible && again.NowCastLayersDock.IsVisible);
			Assert.Null(again.NamedLayouts.Numbered(3));
		}

		[Fact]
		public void Unsaved_changes_are_still_there_and_still_unsaved_after_a_restart()
		{
			var s = new AppSettings();
			var vm = Running(s, TemporalMode.Now, TemporalMode.Fore);
			vm.ToggleTemporalMode(TemporalMode.Fore);
			vm.NamedLayouts.IsAutoSaved = false;
			vm.ToggleTemporalMode(TemporalMode.Fore);                 // changing mode is no change
			Assert.False(vm.NamedLayouts.HasChanges);
			Assert.False(Running(ThroughTheFile(s)).NamedLayouts.HasChanges);
			vm.WarningCardsDock.Hide();
			Assert.True(vm.NamedLayouts.HasChanges);
			Assert.True(vm.NamedLayouts.Rows[0].IsChanged);

			var again = Running(ThroughTheFile(s));
			Assert.True(again.NamedLayouts.HasChanges && !again.NamedLayouts.IsAutoSaved);
			Assert.False(again.WarningCardsDock.IsVisible);
			again.NamedLayouts.GoBack();
			Assert.True(again.WarningCardsDock.IsVisible && !again.NamedLayouts.HasChanges);
		}
	}
}
