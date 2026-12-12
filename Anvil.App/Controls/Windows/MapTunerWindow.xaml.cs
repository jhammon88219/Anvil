using Anvil.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Anvil.Controls.Windows
{
	/// <summary>
	/// The Debug-only Map Tuner window's content (see the XAML header). Bound to <see cref="MapTuner"/>; this file only
	/// forwards clicks and typed values to it and holds the small x:Bind helpers.
	/// </summary>
	public sealed partial class MapTunerWindow : UserControl
	{
		public MapTunerWindow()
		{
			InitializeComponent();
			Loaded += (_, _) =>
			{
				if (Tuner is null) return;
				Tuner.IsOpen = true;
				Tuner.Picked -= OnTunerPicked;
				Tuner.Picked += OnTunerPicked;
			};
			Unloaded += (_, _) =>
			{
				if (Tuner is null) return;
				Tuner.Picked -= OnTunerPicked;
				Tuner.IsOpen = false; // stops picking and saves now
			};
		}

		// A pick lists its rows in the first group: scroll up to show them.
		private void OnTunerPicked(object? sender, System.EventArgs e) => MapTunerList.ScrollToTop();

		/// <summary>The tuner engine. Set by MainWindow before the window loads (Debug builds only).</summary>
		public MapTuner Tuner
		{
			get => (MapTuner)GetValue(TunerProperty);
			set => SetValue(TunerProperty, value);
		}

		public static readonly DependencyProperty TunerProperty =
			DependencyProperty.Register(nameof(Tuner), typeof(MapTuner), typeof(MapTunerWindow), new PropertyMetadata(null));

		// ----- x:Bind helpers -----

		public static Visibility Vis(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

		public static double SelectedOpacity(bool selected) => selected ? 1 : 0;

		// A layer not drawn at the map's zoom (or hidden) is listed faded.
		public static double RowOpacity(bool drawn) => drawn ? 1 : 0.5;

		// Computed geometry: a NEW PointCollection for each Polyline, since one collection can belong to one Polyline
		// only (sharing one threw "The parameter is incorrect" when a picked layer's editor was built twice).
		public static PointCollection Curve(global::Windows.Foundation.Point[] points)
		{
			var collection = new PointCollection();
			foreach (var p in points) collection.Add(p);
			return collection;
		}

		public static string Chevron(bool expanded) => expanded ? "" : "";

		public static string PickLabel(bool picking) => picking ? "Stop picking" : "Pick";

		public static string UsedByLine(string? usedBy) => "Feeds: " + (usedBy ?? "");

		public static string ValueHeader(bool isNumber) =>
			isNumber ? "Value (Enter to apply)" : "Hex (#RRGGBBAA or #RRGGBB, Enter to apply)";

		public static string OriginalLine(string original) => "Original: " + original;

		// ----- Rows and the list -----

		private void OnValueTapped(object sender, TappedRoutedEventArgs e)
		{
			// Tapping the open row again closes its editor.
			if (sender is FrameworkElement { Tag: MapTunerPaletteValue row })
				Tuner.SelectedValue = ReferenceEquals(Tuner.SelectedValue, row) ? null : row;
		}

		private void OnLayerTapped(object sender, TappedRoutedEventArgs e)
		{
			if (sender is FrameworkElement { Tag: MapTunerLayer row })
				Tuner.SelectedLayer = ReferenceEquals(Tuner.SelectedLayer, row) ? null : row;
		}

		private void OnEditorCloseClick(object sender, RoutedEventArgs e) => CloseEditor();

		private void CloseEditor()
		{
			if (Tuner.IsLayersMode) Tuner.SelectedLayer = null;
			else Tuner.SelectedValue = null;
		}

		// Esc closes the open editor, except while a text box has focus (Esc there is left to the box, so a half-typed
		// value or filter isn't lost to a stray key).
		private void OnEscapeInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
		{
			if (XamlRoot is not null && FocusManager.GetFocusedElement(XamlRoot) is TextBox) return;
			CloseEditor();
			args.Handled = true;
		}

		private void OnGroupHeaderClick(object sender, RoutedEventArgs e)
		{
			if (sender is FrameworkElement { Tag: MapTunerGroup group }) group.IsExpanded = !group.IsExpanded;
		}

		private void OnPickClick(object sender, RoutedEventArgs e)
		{
			if (Tuner.IsPicking) Tuner.StopPick();
			else Tuner.StartPick();
		}

		// ----- Palette values -----

		private void OnValueColorChanged(ColorPicker sender, ColorChangedEventArgs args)
		{
			if (sender.Tag is MapTunerPaletteValue row && row.ShowsColorEditor) Tuner.SetPaletteColor(row, args.NewColor);
		}

		private void OnValueToggled(object sender, RoutedEventArgs e)
		{
			if (sender is ToggleSwitch { Tag: MapTunerPaletteValue row } toggle) Tuner.SetPaletteOn(row, toggle.IsOn);
		}

		private void OnValueSliderChanged(object sender, RangeBaseValueChangedEventArgs e)
		{
			if (sender is Slider { Tag: MapTunerPaletteValue row }) Tuner.SetPaletteText(row, MapTunerText.Number(e.NewValue));
		}

		private void OnValueTextKeyDown(object sender, KeyRoutedEventArgs e)
		{
			if (e.Key != global::Windows.System.VirtualKey.Enter || sender is not TextBox box) return;
			ApplyValueText(box);
			e.Handled = true;
		}

		private void OnValueTextLostFocus(object sender, RoutedEventArgs e)
		{
			if (sender is TextBox box) ApplyValueText(box);
		}

		// A value that doesn't parse puts the current one back.
		private void ApplyValueText(TextBox box)
		{
			if (box.Tag is MapTunerPaletteValue row && !Tuner.SetPaletteText(row, box.Text)) box.Text = row.NowText;
		}

		private void OnValueDarkerClick(object sender, RoutedEventArgs e)
		{
			if (sender is FrameworkElement { Tag: MapTunerPaletteValue row }) Tuner.StepPalette(row, -0.04);
		}

		private void OnValueLighterClick(object sender, RoutedEventArgs e)
		{
			if (sender is FrameworkElement { Tag: MapTunerPaletteValue row }) Tuner.StepPalette(row, 0.04);
		}

		private void OnResetValueClick(object sender, RoutedEventArgs e)
		{
			if (sender is FrameworkElement { Tag: MapTunerPaletteValue row }) Tuner.ResetPalette(row);
		}

		// ----- Layer properties -----

		private void OnPropertyColorChanged(ColorPicker sender, ColorChangedEventArgs args)
		{
			if (sender.Tag is MapTunerLayerProperty prop) Tuner.SetLayerColor(prop, args.NewColor);
		}

		private void OnPropertyTextKeyDown(object sender, KeyRoutedEventArgs e)
		{
			if (e.Key != global::Windows.System.VirtualKey.Enter || sender is not TextBox box) return;
			ApplyPropertyText(box);
			e.Handled = true;
		}

		private void OnPropertyTextLostFocus(object sender, RoutedEventArgs e)
		{
			if (sender is TextBox box) ApplyPropertyText(box);
		}

		private void ApplyPropertyText(TextBox box)
		{
			if (box.Tag is MapTunerLayerProperty prop && !Tuner.SetLayerText(prop, box.Text)) box.Text = prop.NowText;
		}

		private void OnPropertyToggled(object sender, RoutedEventArgs e)
		{
			if (sender is ToggleSwitch { Tag: MapTunerLayerProperty prop } toggle) Tuner.SetLayerText(prop, toggle.IsOn ? "true" : "false");
		}

		private void OnPropertyChoiceChanged(object sender, SelectionChangedEventArgs e)
		{
			if (sender is ComboBox { Tag: MapTunerLayerProperty prop, SelectedItem: string choice }) Tuner.SetLayerText(prop, choice);
		}

		private void OnMakeVaryingClick(object sender, RoutedEventArgs e)
		{
			if (sender is FrameworkElement { Tag: MapTunerLayerProperty prop }) Tuner.MakeVarying(prop);
		}

		private void OnMakeConstantClick(object sender, RoutedEventArgs e)
		{
			if (sender is FrameworkElement { Tag: MapTunerLayerProperty prop }) Tuner.MakeConstant(prop);
		}

		private void OnAddStopClick(object sender, RoutedEventArgs e)
		{
			if (sender is FrameworkElement { Tag: MapTunerLayerProperty prop }) Tuner.AddStop(prop);
		}

		private void OnRemoveStopClick(object sender, RoutedEventArgs e)
		{
			if (sender is FrameworkElement { Tag: MapTunerStop stop }) Tuner.RemoveStop(stop);
		}

		private void OnBaseKeyDown(object sender, KeyRoutedEventArgs e)
		{
			if (e.Key != global::Windows.System.VirtualKey.Enter || sender is not TextBox box) return;
			ApplyBase(box);
			e.Handled = true;
		}

		private void OnBaseLostFocus(object sender, RoutedEventArgs e)
		{
			if (sender is TextBox box) ApplyBase(box);
		}

		private void ApplyBase(TextBox box)
		{
			if (box.Tag is not MapTunerLayerProperty prop || box.Text == prop.BaseText) return;
			prop.BaseText = box.Text;
			if (!Tuner.CommitStops(prop)) prop.SyncStops();
		}

		private void OnStopZoomKeyDown(object sender, KeyRoutedEventArgs e)
		{
			if (e.Key != global::Windows.System.VirtualKey.Enter || sender is not TextBox box) return;
			ApplyStop(box, zoom: true);
			e.Handled = true;
		}

		private void OnStopZoomLostFocus(object sender, RoutedEventArgs e)
		{
			if (sender is TextBox box) ApplyStop(box, zoom: true);
		}

		private void OnStopValueKeyDown(object sender, KeyRoutedEventArgs e)
		{
			if (e.Key != global::Windows.System.VirtualKey.Enter || sender is not TextBox box) return;
			ApplyStop(box, zoom: false);
			e.Handled = true;
		}

		private void OnStopValueLostFocus(object sender, RoutedEventArgs e)
		{
			if (sender is TextBox box) ApplyStop(box, zoom: false);
		}

		// A stop that doesn't parse, or zooms that no longer increase, put the drawn stops back.
		private void ApplyStop(TextBox box, bool zoom)
		{
			if (box.Tag is not MapTunerStop stop) return;
			if (zoom ? box.Text == stop.ZoomText : box.Text == stop.ValueText) return;
			if (zoom) stop.ZoomText = box.Text;
			else stop.ValueText = box.Text;
			if (!Tuner.CommitStops(stop.Owner)) stop.Owner.SyncStops();
		}

		private void OnResetPropertyClick(object sender, RoutedEventArgs e)
		{
			if (sender is FrameworkElement { Tag: MapTunerLayerProperty prop }) Tuner.ResetLayerProperty(prop);
		}

		// ----- Layer buttons and the footer -----

		private void OnShowMeClick(object sender, RoutedEventArgs e)
		{
			if (sender is FrameworkElement { Tag: MapTunerLayer row }) Tuner.ShowMe(row);
		}

		private void OnHideClick(object sender, RoutedEventArgs e)
		{
			if (sender is FrameworkElement { Tag: MapTunerLayer row }) Tuner.ToggleHidden(row);
		}

		private void OnResetLayerClick(object sender, RoutedEventArgs e)
		{
			if (sender is FrameworkElement { Tag: MapTunerLayer row }) Tuner.ResetLayer(row);
		}

		private async void OnResetAllClick(object sender, RoutedEventArgs e)
		{
			if (await Dialogs.ConfirmResetDialog.ConfirmAsync(MapTunerResetAll, "Reset every map edit?",
				"Every palette value and layer edited for this palette goes back to the theme's, hidden layers come back, and the overrides file forgets them.",
				"Reset all"))
			{
				Tuner.ResetAll();
			}
		}

		private void OnCopyClick(object sender, RoutedEventArgs e) => Tuner.CopyChanges();
	}
}
