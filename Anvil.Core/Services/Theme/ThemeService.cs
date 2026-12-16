using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using Anvil.Models;

namespace Anvil.Services
{
	/// <summary>
	/// Default <see cref="IThemeService"/>: the theme choice, the drawn theme, Windows' light or dark and the backdrop.
	/// See the interface for the choice-versus-drawn rule.
	/// </summary>
	public sealed class ThemeService : IThemeService
	{
		private readonly ISettingsService _settingsService;

		// Drawn when System can't find a theme on Windows' base (and null when there are no themes at all).
		private readonly AppTheme? _fallbackTheme;

		private ThemeChoice _selectedChoice;
		private AppTheme? _drawnTheme;
		private ThemeBase _systemBase = ThemeBase.Dark;
		private BackdropChoice _selectedBackdrop;
		private bool _transparencyEffectsOn = true;

		public ThemeService(IThemeProvider themeProvider, ISettingsService settingsService)
		{
			_settingsService = settingsService;
			Themes = themeProvider.GetThemes() ?? Array.Empty<AppTheme>();
			_fallbackTheme = themeProvider.Default ?? Themes.FirstOrDefault();
			Choices = new[] { new ThemeChoice(ThemeChoice.SystemId, "System", null) }
				.Concat(Themes.Select(t => new ThemeChoice(t.Id, t.DisplayName, t)))
				.ToList();

			// An empty, "system" or unknown saved id (written by another build) is System. Until the view reports
			// Windows' light or dark (set before the first render), System draws the dark theme.
			var settings = settingsService.Settings;
			_selectedChoice = Choices.FirstOrDefault(c => !c.FollowsSystem && c.Id == settings.ThemeId) ?? Choices[0];
			_drawnTheme = DrawnThemeFor(_selectedChoice);
			_selectedBackdrop = BackdropChoice.Resolve(settings.BackdropId);
		}

		public event PropertyChangedEventHandler? PropertyChanged;
		public event EventHandler<DrawnThemeChangedEventArgs>? DrawnThemeChanged;

		public IReadOnlyList<AppTheme> Themes { get; }

		public IReadOnlyList<ThemeChoice> Choices { get; }

		public ThemeChoice SelectedChoice
		{
			get => _selectedChoice;
			set
			{
				if (value is null || ReferenceEquals(_selectedChoice, value)) { return; }
				_selectedChoice = value;
				_settingsService.Settings.ThemeId = value.Id;   // auto-saves, debounced
				OnPropertyChanged();
				Draw(byChoice: true);
			}
		}

		public AppTheme? DrawnTheme => _drawnTheme;

		public ThemeBase SystemBase
		{
			get => _systemBase;
			set
			{
				if (_systemBase == value) { return; }
				_systemBase = value;
				OnPropertyChanged();
				if (_selectedChoice.FollowsSystem) { Draw(byChoice: false); }
			}
		}

		public IReadOnlyList<BackdropChoice> Backdrops => BackdropChoice.All;

		public BackdropChoice SelectedBackdrop
		{
			get => _selectedBackdrop;
			set
			{
				if (value is null || ReferenceEquals(_selectedBackdrop, value)) { return; }
				_selectedBackdrop = value;
				_settingsService.Settings.BackdropId = value.Id;
				OnPropertyChanged();
				OnPropertyChanged(nameof(HasBackdrop));
				OnPropertyChanged(nameof(ShowsBackdrop));
				OnBackdropHintChanged();
			}
		}

		/// <summary>The Water tint row's DEFAULT, and what Restore defaults puts back.</summary>
		public const int DefaultWaterTint = 40;

		public bool HasBackdrop => _selectedBackdrop.Kind != BackdropKind.None;

		public bool ShowsBackdrop => HasBackdrop && _transparencyEffectsOn;

		public double WaterTint
		{
			get => Math.Clamp(_settingsService.Settings.BackdropWaterTint, 0, 100);
			set
			{
				var percent = (int)Math.Round(Math.Clamp(value, 0, 100));
				if (percent == _settingsService.Settings.BackdropWaterTint) { return; }
				_settingsService.Settings.BackdropWaterTint = percent;   // auto-saves, debounced
				OnPropertyChanged();
				OnPropertyChanged(nameof(WaterTintText));
			}
		}

		public string WaterTintText => $"{WaterTint:0}%";

		public bool TransparencyEffectsOn
		{
			get => _transparencyEffectsOn;
			set
			{
				if (_transparencyEffectsOn == value) { return; }
				_transparencyEffectsOn = value;
				OnPropertyChanged();
				OnPropertyChanged(nameof(ShowsBackdrop));
				OnBackdropHintChanged();
			}
		}

		public bool ShowsTransparencyWarning => HasBackdrop && !_transparencyEffectsOn;

		// The warning's words are the row's HintOff in SettingsText ("theme.backdrop").
		public string BackdropHint => SettingsText.HintFor("theme.backdrop", !ShowsTransparencyWarning);

		public void ChooseFixed(AppTheme theme)
		{
			var choice = Choices.FirstOrDefault(c => c.Fixed is not null && c.Fixed.Id == theme.Id);
			if (choice is not null) { SelectedChoice = choice; }
		}

		public void RestoreDefaults()
		{
			SelectedBackdrop = BackdropChoice.None;
			WaterTint = DefaultWaterTint;
			SelectedChoice = Choices[0];
		}

		// The theme a choice draws: its fixed theme, or for System the first theme on Windows' current base.
		private AppTheme? DrawnThemeFor(ThemeChoice choice) =>
			choice.Fixed ?? Themes.FirstOrDefault(t => t.Base == _systemBase) ?? _fallbackTheme;

		// A new CHOICE always tells listeners (it ends a Basemap override even when the drawn theme is the same);
		// a Windows flip tells them only when the drawn theme really changed.
		private void Draw(bool byChoice)
		{
			var previous = _drawnTheme;
			var theme = DrawnThemeFor(_selectedChoice);
			if (theme is null) { return; }
			var changed = !ReferenceEquals(previous, theme);
			_drawnTheme = theme;
			if (changed) { OnPropertyChanged(nameof(DrawnTheme)); }
			if (changed || byChoice) { DrawnThemeChanged?.Invoke(this, new DrawnThemeChangedEventArgs(previous, theme, byChoice)); }
		}

		private void OnBackdropHintChanged()
		{
			OnPropertyChanged(nameof(ShowsTransparencyWarning));
			OnPropertyChanged(nameof(BackdropHint));
		}

		private void OnPropertyChanged([CallerMemberName] string? name = null) =>
			PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
	}
}
