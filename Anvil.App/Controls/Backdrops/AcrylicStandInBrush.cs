using System;
using Anvil.Models;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Effects;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Anvil.Controls.Backdrops
{
	/// <summary>
	/// A copy of WinUI's in-app AcrylicBrush that keeps blurring when Windows' transparency effects are off. Declared in
	/// XAML like the real one, with the same <see cref="TintColor"/> and <see cref="TintOpacity"/>.
	/// </summary>
	/// <remarks>
	/// WHY IT EXISTS: with transparency effects off, WinUI's AcrylicBrush itself switches to its FallbackColor; no
	/// property turns that off. The blur underneath (a compositor backdrop brush through an effect) is not stopped by the
	/// setting, so this brush builds the same layers without the switch.
	/// LAYERS, bottom to top, as in WinUI's AcrylicBrush.cpp: what is behind the element, blurred; a color that sets its
	/// brightness; the tint; a faint grain. The colors are worked out in Core (<see cref="AcrylicLayers"/>). The grain is
	/// Assets/AcrylicNoise.png, our own picture, not Microsoft's.
	/// Important: use it only where the blur does a job (the loading screen hides the map). The user turned transparency
	/// off in Windows, so menus and other chrome keep WinUI's plain look.
	/// Important: everything made in OnConnected is closed in OnDisconnected, on the UI thread; never leave these to the
	/// garbage collector (docs/bugs.md S39).
	/// </remarks>
	public sealed partial class AcrylicStandInBrush : XamlCompositionBrushBase
	{
		private static readonly Uri NoiseUri = new("ms-appx:///Assets/AcrylicNoise.png");

		private LoadedImageSurface? _noiseSurface;
		private CompositionSurfaceBrush? _noiseBrush;
		private CompositionBackdropBrush? _backdropBrush;
		private CompositionEffectFactory? _effectFactory;

		/// <summary>As AcrylicBrush.TintColor. Read when the brush is first drawn; set it in XAML.</summary>
		public Color TintColor
		{
			get => (Color)GetValue(TintColorProperty);
			set => SetValue(TintColorProperty, value);
		}

		public static readonly DependencyProperty TintColorProperty =
			DependencyProperty.Register(nameof(TintColor), typeof(Color), typeof(AcrylicStandInBrush),
				new PropertyMetadata(Color.FromArgb(255, 0, 0, 0)));

		/// <summary>As AcrylicBrush.TintOpacity, 0 to 1. Read when the brush is first drawn; set it in XAML.</summary>
		public double TintOpacity
		{
			get => (double)GetValue(TintOpacityProperty);
			set => SetValue(TintOpacityProperty, value);
		}

		public static readonly DependencyProperty TintOpacityProperty =
			DependencyProperty.Register(nameof(TintOpacity), typeof(double), typeof(AcrylicStandInBrush),
				new PropertyMetadata(1.0));

		protected override void OnConnected()
		{
			if (CompositionBrush is not null) { return; }
			var compositor = CompositionTarget.GetCompositorForCurrentThread();
			var tint = TintColor;
			var layers = AcrylicLayers.For(new AcrylicColor(tint.A, tint.R, tint.G, tint.B), TintOpacity);

			using var blur = new GaussianBlurEffect
			{
				// Hard: the picture's edge pixels carry on past the edge, so the rim doesn't fade to black.
				BorderMode = EffectBorderMode.Hard,
				BlurAmount = AcrylicLayers.BlurAmount,
				Source = new CompositionEffectSourceParameter("Backdrop"),
			};
			using var luminosityColor = new ColorSourceEffect { Color = ToColor(layers.Luminosity) };
			using var tintColor = new ColorSourceEffect { Color = ToColor(layers.Tint) };
			// Important: the two mode names are SWAPPED in the Windows effect library (WinUI's source says so too):
			// "Color" sets the brightness and "Luminosity" sets the color. Don't put them right.
			using var brightened = new BlendEffect { Mode = BlendEffectMode.Color, Background = blur, Foreground = luminosityColor };
			using var tinted = new BlendEffect { Mode = BlendEffectMode.Luminosity, Background = brightened, Foreground = tintColor };
			using var noiseTiled = new BorderEffect
			{
				ExtendX = CanvasEdgeBehavior.Wrap,
				ExtendY = CanvasEdgeBehavior.Wrap,
				Source = new CompositionEffectSourceParameter("Noise"),
			};
			using var noiseFaint = new OpacityEffect { Opacity = AcrylicLayers.NoiseOpacity, Source = noiseTiled };
			using var acrylic = new CompositeEffect { Mode = CanvasComposite.SourceOver, Sources = { tinted, noiseFaint } };

			_effectFactory = compositor.CreateEffectFactory(acrylic);
			_backdropBrush = compositor.CreateBackdropBrush();
			_noiseSurface = LoadedImageSurface.StartLoadFromUri(NoiseUri);
			_noiseBrush = compositor.CreateSurfaceBrush(_noiseSurface);
			_noiseBrush.Stretch = CompositionStretch.None;

			var brush = _effectFactory.CreateBrush();
			brush.SetSourceParameter("Backdrop", _backdropBrush);
			brush.SetSourceParameter("Noise", _noiseBrush);
			CompositionBrush = brush;
		}

		protected override void OnDisconnected()
		{
			var brush = CompositionBrush;
			CompositionBrush = null;
			brush?.Dispose();
			_noiseBrush?.Dispose();
			_noiseSurface?.Dispose();
			_backdropBrush?.Dispose();
			_effectFactory?.Dispose();
			_noiseBrush = null;
			_noiseSurface = null;
			_backdropBrush = null;
			_effectFactory = null;
		}

		private static Color ToColor(AcrylicColor color) => Color.FromArgb(color.A, color.R, color.G, color.B);
	}
}
