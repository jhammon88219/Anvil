using System.Collections.Generic;
using System.Linq;

namespace Anvil.Models
{
	/// <summary>Which Windows material a backdrop is. The app maps it to a WinUI SystemBackdrop at the edge.</summary>
	public enum BackdropKind
	{
		None,
		Mica,
		MicaAlt,
		Acrylic
	}

	/// <summary>
	/// One entry in Settings → Appearance → Backdrop: the Windows material drawn behind chosen surfaces.
	/// </summary>
	/// <remarks>
	/// ⚠️ ONE SURFACE for now (the user's call, 2026-12-04): the main window, behind the map. The map covers it fully,
	/// so a backdrop changes nothing on screen until NativeMaps can draw see-through water. That is intended: the
	/// backdrop is meant to become the water.
	/// ⚠️ A backdrop has no light or dark of its own. Windows draws it from the theme on the window's content, which is
	/// the DRAWN theme (see <see cref="ThemeChoice"/>), so a System flip carries the backdrop with it.
	/// Custom backdrops are a later feature; the picker shows a greyed placeholder row for them.
	/// </remarks>
	public sealed record BackdropChoice(string Id, string DisplayName, BackdropKind Kind)
	{
		public static readonly BackdropChoice None = new("none", "None", BackdropKind.None);

		/// <summary>Every backdrop this build offers, in picker order. None is first and is the default.</summary>
		public static readonly IReadOnlyList<BackdropChoice> All = new[]
		{
			None,
			new BackdropChoice("mica", "Mica", BackdropKind.Mica),
			new BackdropChoice("micaAlt", "Mica Alt", BackdropKind.MicaAlt),
			new BackdropChoice("acrylic", "Acrylic", BackdropKind.Acrylic),
		};

		/// <summary>The backdrop with this id; None for an empty or unknown id (written by another build).</summary>
		public static BackdropChoice Resolve(string? id) => All.FirstOrDefault(b => b.Id == id) ?? None;
	}
}
