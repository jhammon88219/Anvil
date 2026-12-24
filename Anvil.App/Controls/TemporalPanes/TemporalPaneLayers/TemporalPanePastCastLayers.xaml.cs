using Anvil.Controls.Primitives;
using Anvil.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Anvil.Controls.TemporalPanes.TemporalPaneLayers
{
	/// <summary>PastCast's layer list (see the XAML header).</summary>
	public sealed partial class TemporalPanePastCastLayers : UserControl
	{
		private readonly TemporalPaneLayersLink _link;

		public TemporalPanePastCastLayers()
		{
			InitializeComponent();
			_link = new TemporalPaneLayersLink(DragMoveLayerExpanderHost, TemporalMode.Past, "past");
			Loaded += (_, _) => _link.Attach(ViewModel);
			Unloaded += (_, _) => _link.Detach();
		}

		/// <summary>The rows. The MINIMIZED pane's keys are its layers (TemporalPane).</summary>
		internal DragMoveLayerExpanders.DragMoveLayerExpanderHost LayerHost => DragMoveLayerExpanderHost;

		/// <summary>The coordinator view model; set by the template (Controls/DockItemTemplates.xaml).</summary>
		public MapViewModel ViewModel
		{
			get => (MapViewModel)GetValue(ViewModelProperty);
			set => SetValue(ViewModelProperty, value);
		}

		// The template's Binding may set this after x:Bind has run once with nothing, and the one-time binds never look again.
		public static readonly DependencyProperty ViewModelProperty =
			DependencyProperty.Register(nameof(ViewModel), typeof(MapViewModel), typeof(TemporalPanePastCastLayers),
				new PropertyMetadata(null, (d, e) => { if (e.NewValue is not null) ((TemporalPanePastCastLayers)d).Bindings.Update(); }));

		private void OnOutlookLegendLoaded(object sender, RoutedEventArgs e)
		{
			if (sender is OutlookLegend legend) _link.AttachLegend(legend);
		}

		private void OnOutlookLegendExpandedChanged(object? sender, bool open) => _link.SaveLegend(open);

		/// <summary>The outlook's Cycle and Opacity need BOTH a loaded window (there is no day to fetch for
		/// otherwise) and a product that is not None (nothing to tune).</summary>
		public bool OutlookDetailEnabled(bool loaded, bool hasOutlook) => loaded && hasOutlook;

		/// <summary>The outlook's header opacity additionally greys while the box hides it.</summary>
		public bool OutlookOpacityEnabled(bool loaded, bool shownOnMap) => loaded && shownOnMap;

		// Header select-all boxes, same contract as TemporalPaneNowCastLayers': IsChecked is bound ONE-WAY, so the box has
		// already flipped itself by the time Click fires and the VM's answer overwrites it. Every layer
		// section has one (the outlook's is show/hide, disabled while Product is None).
		private void OnRadarHeaderClick(object sender, RoutedEventArgs e)
		{
			if (ViewModel?.Radar is RadarViewModel radar)
			{
				radar.ShowRadarLayer = !radar.ShowRadarLayer;
			}
		}

		private void OnStormReportsHeaderClick(object sender, RoutedEventArgs e) =>
			ViewModel?.StormReports.ToggleAll();

		private void OnStormCellsHeaderClick(object sender, RoutedEventArgs e) =>
			ViewModel?.StormCells.ToggleAll();

		private void OnDiscussionsHeaderClick(object sender, RoutedEventArgs e) =>
			ViewModel?.Discussions.ToggleAll();

		private void OnTropicalHeaderClick(object sender, RoutedEventArgs e) =>
			ViewModel?.Tropical.ToggleAll();

		private void OnPastWarningsHeaderClick(object sender, RoutedEventArgs e) =>
			ViewModel?.PastAlerts.Warnings.ToggleAll();

		private void OnPastWatchesHeaderClick(object sender, RoutedEventArgs e) =>
			ViewModel?.PastAlerts.Watches.ToggleAll();

		private void OnDamageSurveysHeaderClick(object sender, RoutedEventArgs e) =>
			ViewModel?.DamageSurveys.ToggleAll();

		private void OnOutlookHeaderClick(object sender, RoutedEventArgs e) =>
			ViewModel?.PastOutlook.ToggleShown();

		// "Discussion." on the outlook's Product row - the Outlook Discussion window (shared with ForeCast's).
		private void OnDiscussionClick(object sender, RoutedEventArgs e)
		{
			if (ViewModel is not null) { ViewModel.IsOutlookDiscussionOpen = true; }
		}

		// x:Bind helper for the damage-survey rows' counts.
		public string Count(int n) => n.ToString(System.Globalization.CultureInfo.InvariantCulture);
	}
}
