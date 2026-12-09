namespace Anvil.Models
{
	/// <summary>
	/// One entry in Settings -> Appearance -> Theme: what the user CHOSE, which is not always what is DRAWN.
	/// </summary>
	/// <remarks>
	/// Two values, kept apart on purpose (2026-12-04). The CHOICE is saved (<c>AppSettings.ThemeId</c>) and is either
	/// "System" or one fixed <see cref="AppTheme"/>. The DRAWN theme is <c>MapViewModel.SelectedTheme</c>: the fixed
	/// theme, or, for System, the theme whose <see cref="ThemeBase"/> matches Windows right now. Saving only the drawn
	/// theme would lose "System" on the next launch, and anything that needs light or dark (the window backdrop, the
	/// WinUI palette, the map) reads the DRAWN theme, never this.
	/// </remarks>
	/// <param name="Id">Persisted id: <see cref="SystemId"/> or the fixed theme's <see cref="AppTheme.Id"/>.</param>
	/// <param name="DisplayName">The picker's row text.</param>
	/// <param name="Fixed">The theme this choice always draws; null for System.</param>
	public sealed record ThemeChoice(string Id, string DisplayName, AppTheme? Fixed)
	{
		/// <summary>The persisted id of the System choice. An empty saved id means System too (the default).</summary>
		public const string SystemId = "system";

		/// <summary>True for System: the drawn theme follows Windows light or dark, live.</summary>
		public bool FollowsSystem => Fixed is null;
	}
}
