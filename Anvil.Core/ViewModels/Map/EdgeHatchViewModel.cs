using System.Collections.Generic;
using System.Linq;
using Anvil.Models;
using Anvil.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Anvil.ViewModels
{
	/// <summary>
	/// EDGE-HATCH (experimental bolt-on - grep EDGE-HATCH): the cross-hatch band where the chrome meets the map, in place
	/// of the black cast shadow. Settings -> Edges binds the pickers + sliders; the bands (MainWindow's bottom one, each
	/// TemporalPane's map-side one) bind the read-outs. Every value is ONE AppSettings property (persisted, normalized on
	/// read), so there is no second copy to drift.
	/// </summary>
	public sealed class EdgeHatchViewModel : ObservableObject
	{
		private readonly AppSettings _settings;

		internal EdgeHatchViewModel(AppSettings settings) => _settings = settings;

		public IReadOnlyList<string> StyleLabels => EdgeHatchStyles.Labels;
		public IReadOnlyList<string> PatternLabels => EdgeHatchPatterns.Labels;

		/// <summary>Hatch / Dots, as the picker's index (persisted as a token).</summary>
		public int PatternIndex
		{
			get => EdgeHatchPatterns.IndexOf(_settings.EdgeHatchPattern);
			set
			{
				var token = EdgeHatchPatterns.At(value);
				if (EdgeHatchPatterns.Normalize(_settings.EdgeHatchPattern) == token) { return; }
				_settings.EdgeHatchPattern = token;
				OnPropertyChanged();
				OnPropertyChanged(nameof(IsDots));
				OnPropertyChanged(nameof(SpacingLabel));
				OnPropertyChanged(nameof(WeightLabel));
			}
		}

		/// <summary>The band draws the dot-matrix fade (else the crossing lines).</summary>
		public bool IsDots => EdgeHatchPatterns.Normalize(_settings.EdgeHatchPattern) == EdgeHatchPatterns.Dots;

		/// <summary>The spacing / weight sliders' names follow the pattern: a line's spacing + weight, a dot's pitch + size.</summary>
		public string SpacingLabel => IsDots ? "Dot pitch" : "Line spacing";
		public string WeightLabel => IsDots ? "Dot size" : "Line weight";

		/// <summary>The colour swatches (hex; "" = the bar surface, the "A" chip) and their tooltips.</summary>
		public IReadOnlyList<string> ColorSwatches { get; } = EdgeHatchColors.Presets.Select(p => p.Hex).ToArray();
		public IReadOnlyList<string> ColorNames { get; } = EdgeHatchColors.Presets.Select(p => p.Name).ToArray();

		/// <summary>Thinning / Fading / Both / Black shadow, as the picker's index (persisted as a token).</summary>
		public int StyleIndex
		{
			get => EdgeHatchStyles.IndexOf(_settings.EdgeHatchStyle);
			set
			{
				var token = EdgeHatchStyles.At(value);
				if (EdgeHatchStyles.Normalize(_settings.EdgeHatchStyle) == token) { return; }
				_settings.EdgeHatchStyle = token;
				RaiseStyle();
			}
		}

		/// <summary>A hatch draws (else the black cast shadow does, as before).</summary>
		public bool IsHatch => EdgeHatchStyles.IsHatch(_settings.EdgeHatchStyle);

		/// <summary>The hatch draws on the panes' map-side edges too.</summary>
		public bool IsPaneHatch => IsHatch && OnPanes;

		public bool Thins => EdgeHatchStyles.Thins(_settings.EdgeHatchStyle);
		public bool Fades => EdgeHatchStyles.Fades(_settings.EdgeHatchStyle);

		/// <summary>The lit colour preset; -1 = a custom colour (<see cref="ColorHex"/>).</summary>
		public int ColorIndex
		{
			get => EdgeHatchColors.IndexOf(_settings.EdgeHatchColor);
			set
			{
				if (value >= 0) { SetColor(EdgeHatchColors.FromIndex(value)); }
			}
		}

		/// <summary>The line colour as <c>#RRGGBB</c> ("" = the bar surface) - what the bands draw, and the custom chip's value.</summary>
		public string ColorHex
		{
			get => EdgeHatchColors.Normalize(_settings.EdgeHatchColor);
			set => SetColor(EdgeHatchColors.Normalize(value));
		}

		/// <summary>The lines' opacity, percent.</summary>
		public double Opacity
		{
			get => _settings.EdgeHatchOpacity is double v ? EdgeHatchSizes.Opacity(v)
				: _settings.EdgeHatchColor == "white" ? EdgeHatchColors.RetiredWhiteOpacity : EdgeHatchSizes.DefaultOpacity;
			set
			{
				var v = EdgeHatchSizes.Opacity(value);
				if (_settings.EdgeHatchOpacity == v && v == Opacity) { return; }
				_settings.EdgeHatchOpacity = v;
				OnPropertyChanged();
				OnPropertyChanged(nameof(OpacityText));
				OnPropertyChanged(nameof(LineOpacity));
			}
		}

		/// <summary><see cref="Opacity"/> as 0-1, for the bands.</summary>
		public double LineOpacity => Opacity / 100;

		public string OpacityText => $"{Opacity:0}%";

		private void SetColor(string hex)
		{
			if (_settings.EdgeHatchColor == hex) { return; }
			var opacity = Opacity; // a retired "white" keeps its 35% once the token is rewritten
			_settings.EdgeHatchColor = hex;
			_settings.EdgeHatchOpacity ??= opacity;
			OnPropertyChanged(nameof(ColorIndex));
			OnPropertyChanged(nameof(ColorHex));
		}

		/// <summary>The band's depth into the map, px.</summary>
		public double Width
		{
			get => EdgeHatchSizes.Width(_settings.EdgeHatchWidth);
			set => SetSize(EdgeHatchSizes.Width(value), Width, v => _settings.EdgeHatchWidth = v);
		}

		/// <summary>The gap between lines along the edge, px.</summary>
		public double Spacing
		{
			get => EdgeHatchSizes.Spacing(_settings.EdgeHatchSpacing);
			set => SetSize(EdgeHatchSizes.Spacing(value), Spacing, v => _settings.EdgeHatchSpacing = v);
		}

		/// <summary>The line thickness, px (half-pixel steps).</summary>
		public double Weight
		{
			get => EdgeHatchSizes.Weight(_settings.EdgeHatchWeight);
			set => SetSize(EdgeHatchSizes.Weight(value), Weight, v => _settings.EdgeHatchWeight = v);
		}

		public bool OnPanes
		{
			get => _settings.EdgeHatchOnPanes;
			set
			{
				if (_settings.EdgeHatchOnPanes == value) { return; }
				_settings.EdgeHatchOnPanes = value;
				OnPropertyChanged();
				OnPropertyChanged(nameof(IsPaneHatch));
			}
		}

		public string WidthText => $"{Width:0} px";
		public string SpacingText => $"{Spacing:0} px";
		public string WeightText => $"{Weight:0.0} px";

		// -- THE DEFAULTS - one place, read by RestoreDefaults AND the DEFAULT column (Settings -> Appearance -> Edges), so
		//    the column always says exactly what the button will do. --
		private const string DefaultStyle = EdgeHatchStyles.Both;
		private const string DefaultPattern = EdgeHatchPatterns.Hatch;
		private const string DefaultColor = EdgeHatchColors.Surface;
		private const bool DefaultOnPanes = true;

		public string DefaultPatternText => EdgeHatchPatterns.Labels[EdgeHatchPatterns.IndexOf(DefaultPattern)];
		public string DefaultStyleText => EdgeHatchStyles.Labels[EdgeHatchStyles.IndexOf(DefaultStyle)];
		public string DefaultColorText => EdgeHatchColors.Presets[EdgeHatchColors.IndexOf(DefaultColor)].Name;
		public string DefaultWidthText => $"{EdgeHatchSizes.DefaultWidth:0} px";
		public string DefaultSpacingText => $"{EdgeHatchSizes.DefaultSpacing:0} px";
		public string DefaultWeightText => $"{EdgeHatchSizes.DefaultWeight:0.0} px";
		public string DefaultOpacityText => $"{EdgeHatchSizes.DefaultOpacity:0}%";
		public string DefaultOnPanesText => DefaultOnPanes ? "On" : "Off";

		/// <summary>The section's Restore defaults: the user's picks from the mock-up (the DEFAULT column shows them).</summary>
		public void RestoreDefaults()
		{
			StyleIndex = EdgeHatchStyles.IndexOf(DefaultStyle);
			PatternIndex = EdgeHatchPatterns.IndexOf(DefaultPattern);
			ColorHex = DefaultColor;
			Opacity = EdgeHatchSizes.DefaultOpacity;
			Width = EdgeHatchSizes.DefaultWidth;
			Spacing = EdgeHatchSizes.DefaultSpacing;
			Weight = EdgeHatchSizes.DefaultWeight;
			OnPanes = DefaultOnPanes;
		}

		private void RaiseStyle()
		{
			OnPropertyChanged(nameof(StyleIndex));
			OnPropertyChanged(nameof(IsHatch));
			OnPropertyChanged(nameof(IsPaneHatch));
			OnPropertyChanged(nameof(Thins));
			OnPropertyChanged(nameof(Fades));
		}

		private void SetSize(double value, double current, System.Action<double> write, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
		{
			if (value == current) { return; }
			write(value);
			OnPropertyChanged(name);
			OnPropertyChanged(name + "Text");
		}
	}
}
