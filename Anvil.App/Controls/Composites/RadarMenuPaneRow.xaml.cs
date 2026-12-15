using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Anvil.Models;
using Anvil.ViewModels;

namespace Anvil.Controls.Composites
{
	/// <summary>
	/// One map pane's line in the Radar menu: its place, name, product and tilt. See the XAML header for the rules.
	/// </summary>
	public sealed partial class RadarMenuPaneRow : UserControl
	{
		private const double GreyedOpacity = 0.36;

		public RadarMenuPaneRow()
		{
			InitializeComponent();
			// handledEventsToo: the pickers take the press, and opening one must pick this pane too.
			AddHandler(PointerPressedEvent, new PointerEventHandler(OnRowPressed), true);
		}

		/// <summary>The pane this line belongs to.</summary>
		public RadarPaneViewModel Pane
		{
			get => (RadarPaneViewModel)GetValue(PaneProperty);
			set => SetValue(PaneProperty, value);
		}

		public static readonly DependencyProperty PaneProperty =
			DependencyProperty.Register(nameof(Pane), typeof(RadarPaneViewModel), typeof(RadarMenuPaneRow), new PropertyMetadata(null));

		/// <summary>The coordinator view model; bound from the host.</summary>
		public MapViewModel ViewModel
		{
			get => (MapViewModel)GetValue(ViewModelProperty);
			set => SetValue(ViewModelProperty, value);
		}

		public static readonly DependencyProperty ViewModelProperty =
			DependencyProperty.Register(nameof(ViewModel), typeof(MapViewModel), typeof(RadarMenuPaneRow), new PropertyMetadata(null));

		// -- x:Bind functions. Some arguments are only there to re-run the bind when that value changes. --
		public string PaneName(RadarPaneViewModel? pane) => pane is null ? string.Empty : $"Pane {pane.Index + 1}";

		public string PickerName(RadarPaneViewModel? pane, string what) => $"{PaneName(pane)} {what}";

		// The note is empty when one pane is up or there is no site: the keys need no mark then.
		public Visibility TargetVisibility(int target, string note) =>
			Pane is { } pane && pane.Index == target && note.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

		public double LiveOpacity(string panesNote, bool comparing) =>
			Pane is { } pane && ViewModel?.PaneKeys.IsPaneLive(pane.Index) == true ? 1.0 : GreyedOpacity;

		public bool CanPickProduct(bool transport, string panesNote, bool comparing) =>
			Pane is { } pane && ViewModel?.PaneKeys.CanPickProduct(pane.Index) == true;

		public bool CanPickTilt(bool canPick, string panesNote, bool comparing) =>
			Pane is { } pane && ViewModel?.PaneKeys.CanPickTilt(pane.Index) == true;

		/// <summary>A cell of the place mark (row and column in PaneLayoutInfo's 3x3 grid, 0 or 2): full where this pane
		/// sits. A pane that isn't up shows its place in the first layout that has it.</summary>
		public double CellOpacity(PaneLayout layout, int row, int column)
		{
			var index = Pane?.Index ?? 0;
			var shown = index < layout.PaneCount() ? layout : index < 2 ? PaneLayout.TwoAcross : PaneLayout.Quad;
			var cell = shown.CellOf(index);
			var mine = shown switch
			{
				PaneLayout.Single => true,
				PaneLayout.TwoAcross => cell.Column == column,
				_ => cell.Row == row && cell.Column == column,
			};
			return mine ? 1.0 : 0.25;
		}

		private void OnRowPressed(object sender, PointerRoutedEventArgs e)
		{
			if (Pane is { } pane) { ViewModel?.PaneKeys.Target(pane.Index); }
		}
	}
}
