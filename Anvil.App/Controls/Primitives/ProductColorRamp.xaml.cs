using System;
using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Anvil.Converters;
using Anvil.Models;

namespace Anvil.Controls.Primitives
{
	/// <summary>
	/// A radar product's color scale as a thin line that grows when pointed at (see ProductColorRamp.xaml): the ramp, the live
	/// Inspect tick, and a hover hint with the value under the pointer and the product's range. <see cref="ProductComboBox"/> draws
	/// no ramp at all.
	/// </summary>
	public sealed partial class ProductColorRamp : UserControl
	{
		public ProductColorRamp()
		{
			InitializeComponent();
			// Settings -> Units (speed) re-labels a velocity scale. Subscribed only while loaded: the event is static.
			Loaded += (_, _) => UnitFormat.Changed += OnUnitsChanged;
			Unloaded += (_, _) => UnitFormat.Changed -= OnUnitsChanged;
		}

		private void OnUnitsChanged(object? sender, EventArgs e) => Bindings.Update();

		/// <summary>The product's color ramp (pushed from the WebView's radar-ramps.js). Null = ghost bar.</summary>
		public RadarRampInfo? Ramp
		{
			get => (RadarRampInfo?)GetValue(RampProperty);
			set => SetValue(RampProperty, value);
		}

		public static readonly DependencyProperty RampProperty =
			DependencyProperty.Register(nameof(Ramp), typeof(RadarRampInfo), typeof(ProductColorRamp),
				new PropertyMetadata(null, OnRampChanged));

		// The bar's look is x:Bind'd to Ramp/HasRamp; HasRamp is derived, so re-raise it when Ramp changes.
		private static void OnRampChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
			((ProductColorRamp)d).Bindings.Update();

		/// <summary>Whether a real ramp is known (drives ghost vs. real bar).</summary>
		public bool HasRamp => Ramp?.Stops is { Count: > 0 };

		/// <summary>Where the Inspect marker sits along the ramp (0-1).</summary>
		public double InspectFraction
		{
			get => (double)GetValue(InspectFractionProperty);
			set => SetValue(InspectFractionProperty, value);
		}

		public static readonly DependencyProperty InspectFractionProperty =
			DependencyProperty.Register(nameof(InspectFraction), typeof(double), typeof(ProductColorRamp), new PropertyMetadata(0.0));

		/// <summary>Whether the Inspect marker is shown (inspect mode on + a value under the cursor).</summary>
		public bool IsInspectVisible
		{
			get => (bool)GetValue(IsInspectVisibleProperty);
			set => SetValue(IsInspectVisibleProperty, value);
		}

		public static readonly DependencyProperty IsInspectVisibleProperty =
			DependencyProperty.Register(nameof(IsInspectVisible), typeof(bool), typeof(ProductColorRamp), new PropertyMetadata(false));

		/// <summary>It grows down past the edge it lies on, for a host whose pickers are right above it. Off = up.</summary>
		public bool GrowsDown
		{
			get => (bool)GetValue(GrowsDownProperty);
			set => SetValue(GrowsDownProperty, value);
		}

		public static readonly DependencyProperty GrowsDownProperty =
			DependencyProperty.Register(nameof(GrowsDown), typeof(bool), typeof(ProductColorRamp), new PropertyMetadata(false));

		/// <summary>The pointer is on it.</summary>
		public bool IsGrown
		{
			get => (bool)GetValue(IsGrownProperty);
			private set => SetValue(IsGrownProperty, value);
		}

		public static readonly DependencyProperty IsGrownProperty =
			DependencyProperty.Register(nameof(IsGrown), typeof(bool), typeof(ProductColorRamp), new PropertyMetadata(false));

		// -- x:Bind helpers -----------------------------------------------------------------------

		// Up: a card has 9 between its pickers and its edge. Down: the line's own 2, then the 5 a strip has under its boxes.
		public double HostHeight(bool down) => down ? 7 : 9;

		public double BarHeight(bool grown, bool down) => !grown ? 2 : down ? 6 : 8;

		public VerticalAlignment Edge(bool down) => down ? VerticalAlignment.Top : VerticalAlignment.Bottom;

		public Visibility VisibleWhen(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

		public Visibility GhostVisibility(RadarRampInfo? ramp) =>
			ramp?.Stops is { Count: > 0 } ? Visibility.Collapsed : Visibility.Visible;

		public Brush RampBrush(RadarRampInfo? ramp) => RampToBrushConverter.ToBrush(ramp);

		public GridLength LeftStar(double fraction) =>
			new(Math.Clamp(fraction, 0, 1), GridUnitType.Star);

		public GridLength RightStar(double fraction) =>
			new(1 - Math.Clamp(fraction, 0, 1), GridUnitType.Star);

		/// <summary>
		/// The hover hint's second line: the product and its whole range ("Reflectivity, 5 to 75 dBZ", with a middle dot
		/// for the comma), in the same units as the first line. It says what the min / unit / max row above the bar said
		/// until 2026-12-14. No label = the range alone.
		/// </summary>
		public string ScaleSummary(RadarRampInfo? ramp)
		{
			if (ramp is null)
			{
				return string.Empty;
			}

			string range = $"{ValueText(ramp, 0, withUnit: false)} to {ValueText(ramp, 1, withUnit: true)}";
			return string.IsNullOrEmpty(ramp.Label) ? range : $"{ramp.Label} · {range}";
		}

		// -- Hover hint ---------------------------------------------------------------------------
		// Reading the value under the pointer is why this is a control: a Style can't carry pointer logic.
		// The hint itself is declared in the XAML (ProductColorRampHint); this only feeds its first line, so it tracks
		// the pointer along the ramp.

		/// <summary>The hover hint's first line: the value under the pointer, with its unit ("42.5 dBZ").</summary>
		public string HoverValue
		{
			get => (string)GetValue(HoverValueProperty);
			private set => SetValue(HoverValueProperty, value);
		}

		public static readonly DependencyProperty HoverValueProperty =
			DependencyProperty.Register(nameof(HoverValue), typeof(string), typeof(ProductColorRamp),
				new PropertyMetadata(string.Empty));

		private void OnBarPointerEntered(object sender, PointerRoutedEventArgs e)
		{
			IsGrown = true;
			OnBarPointerMoved(sender, e);
		}

		private void OnBarPointerExited(object sender, PointerRoutedEventArgs e) => IsGrown = false;

		private void OnBarPointerMoved(object sender, PointerRoutedEventArgs e)
		{
			if (Ramp is not { Stops.Count: > 0 } ramp || BarHost.ActualWidth <= 0)
			{
				return;
			}

			double x = e.GetCurrentPoint(BarHost).Position.X;
			double fraction = Math.Clamp(x / BarHost.ActualWidth, 0, 1);
			HoverValue = ValueText(ramp, fraction, withUnit: true);
		}

		// The ramp value at `fraction` (0-1). Velocity is shown in the Settings -> Units speed (converted from the
		// ramp's native m/s, matching the inspector); other products keep their native unit (dBZ, rhoHV, deg/km, dB).
		private static string ValueText(RadarRampInfo? ramp, double fraction, bool withUnit)
		{
			if (ramp is null)
			{
				return string.Empty;
			}

			double v = ramp.Min + (ramp.Max - ramp.Min) * fraction;
			if (ramp.Unit == "m/s")
			{
				v = UnitFormat.SpeedValueFromMs(v);
			}
			string unit = DisplayUnit(ramp.Unit);

			string num = v.ToString("0.##", CultureInfo.InvariantCulture);
			return withUnit && unit.Length > 0 ? $"{num} {unit}" : num;
		}

		private static string DisplayUnit(string unit) => unit == "m/s" ? UnitFormat.SpeedLabel() : unit;
	}
}
