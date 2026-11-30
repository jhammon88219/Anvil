namespace NativeMaps.Core.Styles
{
	/// <summary>
	/// The names of the label fonts every map has built in (Noto Sans, under the SIL Open Font License). They use the
	/// same "Family Face" naming as MapLibre styles. Other fonts are added by registering a font file under a new name.
	/// </summary>
	public static class LabelFonts
	{
		public const string NotoSansRegular = "Noto Sans Regular";

		public const string NotoSansMedium = "Noto Sans Medium";

		public const string NotoSansItalic = "Noto Sans Italic";

		/// <summary>The font used when a style names none, or one that is not registered.</summary>
		public const string Default = NotoSansRegular;
	}
}
