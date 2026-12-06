using Anvil.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Anvil.Controls.Backdrops
{
	/// <summary>
	/// The backdrop behind the map: one element per material, each built by x:Load the first time its material is picked
	/// and only shown or hidden after that (see the XAML header for why an element is never removed).
	/// </summary>
	public sealed partial class WaterBackdropHost : UserControl
	{
		public WaterBackdropHost()
		{
			InitializeComponent();
		}

		/// <summary>The material behind the map (the theme service's pick); None hides every element.</summary>
		public BackdropKind Kind
		{
			get => (BackdropKind)GetValue(KindProperty);
			set => SetValue(KindProperty, value);
		}

		public static readonly DependencyProperty KindProperty =
			DependencyProperty.Register(nameof(Kind), typeof(BackdropKind), typeof(WaterBackdropHost), new PropertyMetadata(BackdropKind.None));

		// x:Load helpers: true for the picked material, and true for good once its element is built (its field is set), so
		// x:Load never removes an element again. Removing one crashed the app; see the XAML header.
		public bool MicaBuilt(BackdropKind kind) => kind == BackdropKind.Mica || SystemBackdropElementMica is not null;

		public bool MicaAltBuilt(BackdropKind kind) => kind == BackdropKind.MicaAlt || SystemBackdropElementMicaAlt is not null;

		public bool AcrylicBuilt(BackdropKind kind) => kind == BackdropKind.Acrylic || SystemBackdropElementAcrylic is not null;

		// Visibility helpers: only the picked material's element shows.
		public Visibility MicaVisibility(BackdropKind kind) => VisibleWhen(kind == BackdropKind.Mica);

		public Visibility MicaAltVisibility(BackdropKind kind) => VisibleWhen(kind == BackdropKind.MicaAlt);

		public Visibility AcrylicVisibility(BackdropKind kind) => VisibleWhen(kind == BackdropKind.Acrylic);

		private static Visibility VisibleWhen(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;

		/// <summary>
		/// DIAGNOSIS (2026-12-05, backdrop switching): the backdrop drawn now, or null with None. MainWindow logs how Windows
		/// draws it when the window gains or loses focus. Remove once switching is fixed.
		/// </summary>
		public WaterBackdrop? Shown => Kind switch
		{
			BackdropKind.Mica => SystemBackdropElementMica?.SystemBackdrop as WaterBackdrop,
			BackdropKind.MicaAlt => SystemBackdropElementMicaAlt?.SystemBackdrop as WaterBackdrop,
			BackdropKind.Acrylic => SystemBackdropElementAcrylic?.SystemBackdrop as WaterBackdrop,
			_ => null,
		};
	}
}
