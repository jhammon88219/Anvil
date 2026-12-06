using Anvil.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Anvil.Controls.Backdrops
{
	/// <summary>
	/// The backdrop behind the map: one element per material, the picked one built by x:Load and the others not built at
	/// all (see the XAML header for why a pick builds a new element instead of changing one).
	/// </summary>
	public sealed partial class WaterBackdropHost : UserControl
	{
		public WaterBackdropHost()
		{
			InitializeComponent();
		}

		/// <summary>The material behind the map (the theme service's pick); None builds nothing.</summary>
		public BackdropKind Kind
		{
			get => (BackdropKind)GetValue(KindProperty);
			set => SetValue(KindProperty, value);
		}

		public static readonly DependencyProperty KindProperty =
			DependencyProperty.Register(nameof(Kind), typeof(BackdropKind), typeof(WaterBackdropHost), new PropertyMetadata(BackdropKind.None));

		// x:Load helpers: which element is built.
		public bool ShowsMica(BackdropKind kind) => kind == BackdropKind.Mica;

		public bool ShowsMicaAlt(BackdropKind kind) => kind == BackdropKind.MicaAlt;

		public bool ShowsAcrylic(BackdropKind kind) => kind == BackdropKind.Acrylic;

		/// <summary>
		/// DIAGNOSIS (2026-12-05, backdrop switching): the backdrop drawn now, or null with None. MainWindow logs how Windows
		/// draws it when the window gains or loses focus. Remove once switching is fixed.
		/// </summary>
		public WaterBackdrop? Shown =>
			(SystemBackdropElementMica ?? SystemBackdropElementMicaAlt ?? SystemBackdropElementAcrylic)?.SystemBackdrop as WaterBackdrop;
	}
}
