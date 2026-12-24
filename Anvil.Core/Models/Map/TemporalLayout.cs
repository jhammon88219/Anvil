using System.Collections.Generic;
using Anvil.ViewModels;

namespace Anvil.Models
{
	/// <summary>
	/// How the user left the sections of one mode combo (NowCast, ForeCast, the two together, or PastCast). Plain data,
	/// saved in AppSettings.TemporalLayouts; MapViewModel takes and applies them (MapViewModel.TemporalLayouts.cs).
	/// </summary>
	/// <remarks>Only what the combo itself shows is in it. An older file's pane and height keys are ignored.</remarks>
	public sealed record TemporalLayout
	{
		/// <summary>Where each of the combo's sections is: docked (and in which place, how big), floating (and where) or hidden.</summary>
		public DragDock.DockLayoutState? Sections { get; init; }
	}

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

		/// <summary>A mode's name on screen.</summary>
		public static string Name(TemporalMode mode) => mode switch
		{
			TemporalMode.Past => "PastCast",
			TemporalMode.Now => "NowCast",
			_ => "ForeCast",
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
