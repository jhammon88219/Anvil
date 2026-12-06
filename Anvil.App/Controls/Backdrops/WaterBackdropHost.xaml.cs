using Anvil.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Anvil.Controls.Backdrops
{
	/// <summary>
	/// The backdrop behind the map: one element per material, all built at start-up and only shown or hidden after that
	/// (see the XAML header for why a material is never put on later and an element is never removed).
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
			DependencyProperty.Register(nameof(Kind), typeof(BackdropKind), typeof(WaterBackdropHost),
				new PropertyMetadata(BackdropKind.None, (d, _) => ((WaterBackdropHost)d).ShowPickIfInFront()));

		/// <summary>
		/// The material SHOWN: follows <see cref="Kind"/>, but only while the window is in front (see
		/// <see cref="IsWindowInFront"/>). The elements' visibility follows this, not Kind.
		/// </summary>
		public BackdropKind ShownKind
		{
			get => (BackdropKind)GetValue(ShownKindProperty);
			private set => SetValue(ShownKindProperty, value);
		}

		public static readonly DependencyProperty ShownKindProperty =
			DependencyProperty.Register(nameof(ShownKind), typeof(BackdropKind), typeof(WaterBackdropHost), new PropertyMetadata(BackdropKind.None));

		/// <summary>
		/// EXPERIMENT (2026-12-06, backdrop switching): set by the window as it gains or loses focus. A pick made while the
		/// window is behind (Settings is its own window) is held until the window comes back to the front. Every switch made
		/// from Settings went solid black; AppBase, which switches from a page in its own focused window, works.
		/// </summary>
		public bool IsWindowInFront
		{
			get => _isWindowInFront;
			set
			{
				_isWindowInFront = value;
				ShowPickIfInFront();
			}
		}

		private bool _isWindowInFront = true;

		private void ShowPickIfInFront()
		{
			if (_isWindowInFront) { ShownKind = Kind; }
		}

		// Visibility helpers: only the picked material's element shows.
		public Visibility MicaVisibility(BackdropKind kind) => VisibleWhen(kind == BackdropKind.Mica);

		public Visibility MicaAltVisibility(BackdropKind kind) => VisibleWhen(kind == BackdropKind.MicaAlt);

		public Visibility AcrylicVisibility(BackdropKind kind) => VisibleWhen(kind == BackdropKind.Acrylic);

		private static Visibility VisibleWhen(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;

		/// <summary>
		/// DIAGNOSIS (2026-12-05, backdrop switching): the backdrop drawn now, or null with None. MainWindow logs how Windows
		/// draws it when the window gains or loses focus. Remove once switching is fixed.
		/// </summary>
		public WaterBackdrop? Shown => ShownKind switch
		{
			BackdropKind.Mica => SystemBackdropElementMica.SystemBackdrop as WaterBackdrop,
			BackdropKind.MicaAlt => SystemBackdropElementMicaAlt.SystemBackdrop as WaterBackdrop,
			BackdropKind.Acrylic => SystemBackdropElementAcrylic.SystemBackdrop as WaterBackdrop,
			_ => null,
		};
	}
}
