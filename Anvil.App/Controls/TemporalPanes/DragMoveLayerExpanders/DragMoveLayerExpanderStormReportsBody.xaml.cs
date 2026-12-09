using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Anvil.ViewModels;

namespace Anvil.Controls.TemporalPanes.DragMoveLayerExpanders
{
	/// <summary>
	/// The SPC storm-reports verification controls (per-type Tornado / Wind / Hail toggles, a count readout,
	/// and fill opacity), shown in both the Past and Now windows. Bound to the <see cref="StormReportsViewModel"/>,
	/// which keys the overlay to the active convective day (replay day in PastCast, today in NowCast).
	/// </summary>
	public sealed partial class DragMoveLayerExpanderStormReportsBody : UserControl
	{
		public DragMoveLayerExpanderStormReportsBody()
		{
			InitializeComponent();
		}

		/// <summary>x:Bind formatter for the per-type report counts (int -> display string). Re-evaluates when
		/// the bound count property raises PropertyChanged.</summary>
		public string Fmt(int count) => count.ToString(System.Globalization.CultureInfo.InvariantCulture);

		public Visibility Shown(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

		// The list's type dot. Important: DATA colours - the same literals as the rows above and storm-reports.js
		// KIND_LAYERS; change all three. A NEW brush per row, not a shared static: this control lives in two OS
		// windows (Now + Past), and a brush is a UI object.
		public static Microsoft.UI.Xaml.Media.Brush KindBrush(string kind) =>
			new Microsoft.UI.Xaml.Media.SolidColorBrush(Anvil.Converters.ColorUtil.FromHex(kind switch
			{
				"torn" => "#E51919",
				"wind" => "#1663D8",
				_ => "#18A020",
			}));

		/// <summary>A row whose type isn't drawn dims (the ghost rows' 45%, like the idle activity lines).</summary>
		public static double RowOpacity(bool isDrawn) => isDrawn ? 1.0 : 0.45;

		// A row click ACTS - fly there (the list keeps no selection).
		private void OnReportClick(object sender, ItemClickEventArgs e)
		{
			if (e.ClickedItem is StormReportRow row)
			{
				ViewModel?.FlyTo(row.Report);
			}
		}

		/// <summary>The storm-reports view model; bound from the host (MainWindow -> ViewModel.StormReports).</summary>
		public StormReportsViewModel ViewModel
		{
			get => (StormReportsViewModel)GetValue(ViewModelProperty);
			set => SetValue(ViewModelProperty, value);
		}

		public static readonly DependencyProperty ViewModelProperty =
			DependencyProperty.Register(nameof(ViewModel), typeof(StormReportsViewModel), typeof(DragMoveLayerExpanderStormReportsBody), new PropertyMetadata(null));
	}
}
