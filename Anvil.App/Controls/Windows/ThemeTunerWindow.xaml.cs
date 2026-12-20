using Anvil.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Anvil.Controls.Windows
{
	/// <summary>
	/// The Debug-only Theme Tuner window's content (see the XAML header). Bound to <see cref="ThemeTuner"/>; this file
	/// only forwards clicks to it and holds the small x:Bind helpers.
	/// </summary>
	public sealed partial class ThemeTunerWindow : UserControl
	{
		public ThemeTunerWindow()
		{
			InitializeComponent();
			// A fresh scan each time the window opens: the list is what is on screen NOW.
			Loaded += (_, _) => Tuner?.Rescan();
			Unloaded += (_, _) =>
			{
				if (Tuner is null) return;
				Tuner.StopPick();
				Tuner.Picked -= OnTunerPicked;
				Tuner.ForgetList(); // this window is gone; later rescans must not change the list it was showing
			};
			Loaded += (_, _) => { if (Tuner is not null) { Tuner.Picked -= OnTunerPicked; Tuner.Picked += OnTunerPicked; } };
		}

		// A pick changes the place and the rows: show its place in the side list, and its row (or the no-name card, which
		// is at the top). After a layout, because the new rows do not exist until then.
		private void OnTunerPicked(object? sender, System.EventArgs e)
		{
			ThemeTunerPlaces.ScrollIntoView(Tuner.SelectedPlace);
			ThemeTunerList.ScrollToTop();
			DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
			{
				if (Tuner?.Selected is { } row) FindRow(ThemeTunerList, row)?.StartBringIntoView();
			});
		}

		private static FrameworkElement? FindRow(DependencyObject node, ThemeTunerBrush row)
		{
			if (node is FrameworkElement { Tag: ThemeTunerBrush tag } element && ReferenceEquals(tag, row)) return element;
			int count = VisualTreeHelper.GetChildrenCount(node);
			for (int i = 0; i < count; i++)
			{
				if (FindRow(VisualTreeHelper.GetChild(node, i), row) is { } found) return found;
			}
			return null;
		}

		/// <summary>The tuner engine. Set by MainWindow before the window loads (Debug builds only).</summary>
		public ThemeTuner Tuner
		{
			get => (ThemeTuner)GetValue(TunerProperty);
			set => SetValue(TunerProperty, value);
		}

		public static readonly DependencyProperty TunerProperty =
			DependencyProperty.Register(nameof(Tuner), typeof(ThemeTuner), typeof(ThemeTunerWindow), new PropertyMetadata(null));

		// ----- x:Bind helpers -----

		public static Visibility Vis(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

		public static Visibility VisText(string? text) => string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;

		public static double SelectedOpacity(bool selected) => selected ? 1 : 0;

		// A brush nothing on screen draws with is listed faded.
		public static double RowOpacity(bool onScreen) => onScreen ? 1 : 0.55;

		public static string PickLabel(bool picking) => picking ? "Stop picking" : "Pick";

		public static string ScanLine(string scan, bool picking) =>
			picking ? "Picking: each click in Anvil opens the part under it. Panel windows still get the click." : scan;

		public static Color PickerColor(Color color) => color;

		// ----- Handlers -----

		private void OnRowTapped(object sender, TappedRoutedEventArgs e)
		{
			// Tapping the selected row again closes the editor.
			if (sender is FrameworkElement { Tag: ThemeTunerBrush row }) Tuner.Selected = ReferenceEquals(Tuner.Selected, row) ? null : row;
		}

		private void OnEditorCloseClick(object sender, RoutedEventArgs e) => Tuner.Selected = null;

		// Esc closes the editor, except while a text box has focus (Esc there is left to the box, so a half-typed hex
		// or filter isn't lost to a stray key). The accelerator only fires while the editor is showing.
		private void OnEditorEscapeInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
		{
			if (XamlRoot is not null && FocusManager.GetFocusedElement(XamlRoot) is TextBox) return;
			Tuner.Selected = null;
			args.Handled = true;
		}

		private void OnShowMeClick(object sender, RoutedEventArgs e)
		{
			if (sender is FrameworkElement { Tag: ThemeTunerBrush row }) Tuner.ShowMe(row);
		}

		private void OnRescanClick(object sender, RoutedEventArgs e) => Tuner.Rescan();

		// Clicking a place always shows it, even the one already chosen while a filter is up.
		private void OnPlaceClick(object sender, ItemClickEventArgs e) => Tuner.ShowSelectedPlace();

		private void OnUnnamedPickCloseClick(object sender, RoutedEventArgs e) => Tuner.DismissUnnamedPick();

		private void OnCopyUnnamedPickClick(object sender, RoutedEventArgs e) => Tuner.CopyUnnamedPick();

		private void OnResetShadowsClick(object sender, RoutedEventArgs e) => Tuner.ResetShadows();

		private void OnPickClick(object sender, RoutedEventArgs e)
		{
			if (Tuner.IsPicking) Tuner.StopPick();
			else Tuner.StartPick();
		}

		private void OnPickerColorChanged(ColorPicker sender, ColorChangedEventArgs args) => Tuner.SetSelectedColor(args.NewColor);

		private void OnHexKeyDown(object sender, KeyRoutedEventArgs e)
		{
			if (e.Key == global::Windows.System.VirtualKey.Enter && sender is TextBox box)
			{
				ApplyHex(box);
				e.Handled = true;
			}
		}

		private void OnHexLostFocus(object sender, RoutedEventArgs e)
		{
			if (sender is TextBox box) ApplyHex(box);
		}

		// A hex that doesn't parse puts the current value back.
		private void ApplyHex(TextBox box)
		{
			if (!Tuner.TrySetSelectedHex(box.Text) && Tuner.Selected is { } row) box.Text = row.Hex;
		}

		private void OnDarkerClick(object sender, RoutedEventArgs e) => Tuner.StepSelected(-0.04);

		private void OnLighterClick(object sender, RoutedEventArgs e) => Tuner.StepSelected(0.04);

		private void OnResetColourClick(object sender, RoutedEventArgs e) => Tuner.ResetSelected();

		private async void OnResetAllClick(object sender, RoutedEventArgs e)
		{
			if (await Dialogs.ConfirmResetDialog.ConfirmAsync(ThemeTunerResetAll, "Reset every edit?",
				"Every colour edited in this theme, and every shadow edit, goes back to its original value.", "Reset all"))
			{
				Tuner.ResetAll();
			}
		}

		private void OnCopyClick(object sender, RoutedEventArgs e) => Tuner.CopyChanges();
	}
}
