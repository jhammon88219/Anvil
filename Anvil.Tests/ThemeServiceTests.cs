using System.Collections.Generic;
using Anvil.Models;
using Anvil.Services;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>
	/// Services/Theme/ThemeService (2026-12-04): the CHOICE (System or a fixed theme) is saved, the DRAWN theme follows
	/// Windows when the choice is System, and the backdrop is saved with an unknown id read as None. The basemap's side
	/// of a theme change is MapViewModel's (AppearanceSettingsTests).
	/// </summary>
	public class ThemeServiceTests
	{
		private static readonly AppTheme Dark = new("anvil-dark", "Anvil Dark", ThemeBase.Dark, "dataVizBlack", "#000000");
		private static readonly AppTheme Day = new("anvil-light", "Anvil Light", ThemeBase.Light, "dataVizlight", "#ffffff");

		private static ThemeService New(AppSettings settings)
		{
			var settingsService = TemporalPanePersistenceTests.Null<ISettingsService>.Create(new() { ["get_Settings"] = _ => settings });
			var themes = TemporalPanePersistenceTests.Null<IThemeProvider>.Create(new()
			{
				["GetThemes"] = _ => (IReadOnlyList<AppTheme>)new[] { Dark, Day },
				["get_Default"] = _ => Dark,
			});
			return new ThemeService(themes, settingsService);
		}

		[Fact]
		public void A_fresh_install_follows_Windows_and_saves_the_choice_not_the_drawn_theme()
		{
			var settings = new AppSettings();
			var theme = New(settings);
			Assert.True(theme.SelectedChoice.FollowsSystem);
			Assert.Same(Dark, theme.DrawnTheme);   // dark until the view reports Windows' mode

			theme.SystemBase = ThemeBase.Light;
			Assert.Same(Day, theme.DrawnTheme);
			Assert.True(New(settings).SelectedChoice.FollowsSystem); // the next launch is still System
		}

		[Fact]
		public void A_fixed_theme_ignores_Windows_and_is_saved_by_id()
		{
			var settings = new AppSettings();
			var theme = New(settings);
			theme.ChooseFixed(Day);
			Assert.Equal(Day.Id, settings.ThemeId);

			theme.SystemBase = ThemeBase.Dark;
			theme.SystemBase = ThemeBase.Light;
			Assert.Same(Day, theme.DrawnTheme);
			Assert.Same(Day, New(settings).DrawnTheme);
		}

		[Fact]
		public void A_new_choice_always_tells_listeners_and_a_flip_only_when_the_theme_changes()
		{
			var theme = New(new AppSettings { ThemeId = Dark.Id });
			var seen = new List<DrawnThemeChangedEventArgs>();
			theme.DrawnThemeChanged += (_, e) => seen.Add(e);

			theme.SelectedChoice = theme.Choices[0];   // System on a dark Windows: same drawn theme, still a choice
			theme.SystemBase = ThemeBase.Dark;         // no change
			theme.SystemBase = ThemeBase.Light;        // a real flip

			Assert.Equal(2, seen.Count);
			Assert.True(seen[0].ByChoice);
			Assert.Same(Dark, seen[0].Theme);
			Assert.False(seen[1].ByChoice);
			Assert.Same(Dark, seen[1].Previous);
			Assert.Same(Day, seen[1].Theme);
		}

		[Fact]
		public void Restore_defaults_is_System_and_no_backdrop()
		{
			var settings = new AppSettings { ThemeId = Day.Id, BackdropId = "mica" };
			var theme = New(settings);
			Assert.Equal(BackdropKind.Mica, theme.SelectedBackdrop.Kind);

			theme.RestoreDefaults();
			Assert.True(theme.SelectedChoice.FollowsSystem);
			Assert.Same(BackdropChoice.None, theme.SelectedBackdrop);
			Assert.Equal("none", settings.BackdropId);
		}

		[Fact]
		public void A_picked_backdrop_is_saved_and_an_unknown_one_is_None()
		{
			var settings = new AppSettings();
			New(settings).SelectedBackdrop = BackdropChoice.Resolve("acrylic");
			Assert.Equal(BackdropKind.Acrylic, New(settings).SelectedBackdrop.Kind);
			Assert.Same(BackdropChoice.None, New(new AppSettings { BackdropId = "removed" }).SelectedBackdrop);
		}

		[Fact]
		public void Water_tint_is_saved_in_whole_percents_clamped_and_restored_to_40()
		{
			var settings = new AppSettings();
			var theme = New(settings);
			Assert.Equal(40, theme.WaterTint);

			theme.WaterTint = 72.6;
			Assert.Equal(73, settings.BackdropWaterTint);
			Assert.Equal("73%", theme.WaterTintText);
			theme.WaterTint = 150;
			Assert.Equal(100, theme.WaterTint);
			Assert.Equal(0, New(new AppSettings { BackdropWaterTint = -5 }).WaterTint);

			theme.RestoreDefaults();
			Assert.Equal(ThemeService.DefaultWaterTint, settings.BackdropWaterTint);
		}

		[Fact]
		public void Backdrop_hint_warns_only_with_a_backdrop_and_transparency_effects_off()
		{
			var theme = New(new AppSettings());
			theme.TransparencyEffectsOn = false;
			Assert.False(theme.ShowsTransparencyWarning);   // None: nothing to warn about
			Assert.Equal(SettingsText.HintOf("theme.backdrop"), theme.BackdropHint);

			theme.SelectedBackdrop = BackdropChoice.Resolve("mica");
			Assert.True(theme.HasBackdrop);
			Assert.True(theme.ShowsTransparencyWarning);
			Assert.Equal(SettingsText.HintOffOf("theme.backdrop"), theme.BackdropHint);

			theme.TransparencyEffectsOn = true;
			Assert.False(theme.ShowsTransparencyWarning);
		}

		[Fact]
		public void Backdrop_shows_only_when_picked_and_transparency_effects_are_on()
		{
			var theme = New(new AppSettings());
			var told = 0;
			theme.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(theme.ShowsBackdrop)) { told++; } };
			Assert.False(theme.ShowsBackdrop);   // None

			theme.SelectedBackdrop = BackdropChoice.Resolve("mica");
			Assert.True(theme.ShowsBackdrop);
			theme.TransparencyEffectsOn = false;
			Assert.False(theme.ShowsBackdrop);
			Assert.True(theme.HasBackdrop);      // the pick is kept for when they come back on
			theme.TransparencyEffectsOn = true;
			Assert.True(theme.ShowsBackdrop);
			Assert.Equal(3, told);               // the map redraws on each of these
		}
	}
}
