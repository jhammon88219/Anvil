using System.Collections.Generic;
using Anvil.ViewModels;

namespace Anvil.Models
{
	/// <summary>
	/// How the user left the sections and panes of one mode combo (NowCast, ForeCast, the two together, or PastCast). Plain data,
	/// saved in AppSettings.TemporalLayouts; MapViewModel takes and applies them (MapViewModel.TemporalLayouts.cs).
	/// </summary>
	/// <remarks>Only what the combo itself shows is in it. A new one, as made here, holds the normal heights.</remarks>
	public sealed record TemporalLayout
	{
		/// <summary>Where each of the combo's sections is: docked, floating (and where) or hidden.</summary>
		public DragDock.DockLayoutState? Sections { get; init; }

		/// <summary>The combo's panes, by mode name. One that is missing shows at full width.</summary>
		public Dictionary<string, TemporalPaneState>? Panes { get; init; }

		public double WarningCardsHeight { get; init; }
		public bool WarningCardsCollapsed { get; init; }
		public double SelectedDetailsHeight { get; init; } = Services.AppSettings.SelectedDetailsDefaultHeight;
		public bool SelectedDetailsCollapsed { get; init; }
	}

	/// <summary>One pane in a <see cref="TemporalLayout"/>.</summary>
	/// <param name="Hidden">The user hid it from the View menu.</param>
	/// <param name="Minimized">It is shrunk to its key column.</param>
	public sealed record TemporalPaneState(bool Hidden, bool Minimized);

	/// <summary>The names the layouts are saved under, one per mode combo. Never rename them.</summary>
	public static class TemporalLayoutKeys
	{
		public const string Past = "past";
		public const string Now = "now";
		public const string Fore = "fore";
		public const string NowFore = "nowfore";

		/// <summary>The combo these modes make; null = no mode runs, so there is nothing to lay out. PastCast excludes the others.</summary>
		public static string? For(bool past, bool now, bool fore) =>
			past ? Past : now && fore ? NowFore : now ? Now : fore ? Fore : null;

		/// <summary>The modes of a combo.</summary>
		public static IReadOnlyList<TemporalMode> Modes(string key) => key switch
		{
			Past => [TemporalMode.Past],
			Now => [TemporalMode.Now],
			Fore => [TemporalMode.Fore],
			NowFore => [TemporalMode.Now, TemporalMode.Fore],
			_ => [],
		};

		/// <summary>The combo's name on screen.</summary>
		public static string Name(string key) => key switch
		{
			Past => "PastCast",
			Now => "NowCast",
			Fore => "ForeCast",
			NowFore => "NowCast + ForeCast",
			_ => "",
		};
	}
}
