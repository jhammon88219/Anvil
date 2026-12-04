using System;
using System.Collections.Generic;
using System.ComponentModel;
using Anvil.Models;

namespace Anvil.Services
{
	/// <summary>
	/// Owns the app's look: what the user CHOSE (System or a fixed theme), the theme actually DRAWN, Windows' light or
	/// dark, and the backdrop behind the map. Saves the choice and the backdrop; never saves the drawn theme.
	/// </summary>
	/// <remarks>
	/// ⚠️ Two values, never one: <see cref="SelectedChoice"/> is what is saved (<c>AppSettings.ThemeId</c>);
	/// <see cref="DrawnTheme"/> is what everything light-or-dark reads. With System chosen the drawn theme follows
	/// <see cref="SystemBase"/>, which the VIEW sets (Core has no Windows dependency).
	/// The BASEMAP is not here: it is map state (MapViewModel), which reacts to <see cref="DrawnThemeChanged"/>.
	/// </remarks>
	public interface IThemeService : INotifyPropertyChanged
	{
		/// <summary>Every fixed theme, in picker order.</summary>
		IReadOnlyList<AppTheme> Themes { get; }

		/// <summary>Settings → Appearance → Theme's rows: System first, then one per fixed theme.</summary>
		IReadOnlyList<ThemeChoice> Choices { get; }

		/// <summary>What the user chose (saved). Setting it draws its theme and raises <see cref="DrawnThemeChanged"/>
		/// with <c>ByChoice</c>, even when the drawn theme stays the same.</summary>
		ThemeChoice SelectedChoice { get; set; }

		/// <summary>The theme being drawn now (never saved). Null only when there are no themes at all.</summary>
		AppTheme? DrawnTheme { get; }

		/// <summary>Windows' app mode as the view reads it; default Dark until the view reports. With System chosen a
		/// change here redraws.</summary>
		ThemeBase SystemBase { get; set; }

		/// <summary>Backdrop picker rows.</summary>
		IReadOnlyList<BackdropChoice> Backdrops { get; }

		/// <summary>The backdrop behind the map (saved as <c>AppSettings.BackdropId</c>).</summary>
		BackdropChoice SelectedBackdrop { get; set; }

		/// <summary>Picks the choice for this fixed theme (no-op for a theme not in the list).</summary>
		void ChooseFixed(AppTheme theme);

		/// <summary>Theme's Restore defaults for the parts this service owns: System and no backdrop.</summary>
		void RestoreDefaults();

		/// <summary>Raised after a new choice (always) or a Windows flip that changes the drawn theme.</summary>
		event EventHandler<DrawnThemeChangedEventArgs>? DrawnThemeChanged;
	}

	/// <summary>The drawn theme moved from <see cref="Previous"/> to <see cref="Theme"/>. <see cref="ByChoice"/> is true
	/// when the user picked a choice (which ends a Basemap override), false for a Windows flip (which keeps it).</summary>
	public sealed class DrawnThemeChangedEventArgs : EventArgs
	{
		public DrawnThemeChangedEventArgs(AppTheme? previous, AppTheme? theme, bool byChoice)
		{
			Previous = previous;
			Theme = theme;
			ByChoice = byChoice;
		}

		public AppTheme? Previous { get; }
		public AppTheme? Theme { get; }
		public bool ByChoice { get; }
	}
}
