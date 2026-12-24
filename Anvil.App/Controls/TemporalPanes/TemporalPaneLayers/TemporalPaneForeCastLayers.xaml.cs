using Anvil.Controls.Primitives;
using Anvil.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Anvil.Controls.TemporalPanes.TemporalPaneLayers
{
	/// <summary>ForeCast's layer list (see the XAML header). Its order is the one it shares with NowCast.</summary>
	public sealed partial class TemporalPaneForeCastLayers : UserControl
	{
		private readonly TemporalPaneLayersLink _link;

		public TemporalPaneForeCastLayers()
		{
			InitializeComponent();
			_link = new TemporalPaneLayersLink(DragMoveLayerExpanderHost, TemporalMode.Now, "fore");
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
			DependencyProperty.Register(nameof(ViewModel), typeof(MapViewModel), typeof(TemporalPaneForeCastLayers),
				new PropertyMetadata(null, (d, e) => { if (e.NewValue is not null) ((TemporalPaneForeCastLayers)d).Bindings.Update(); }));

		// A ghost row shows only while its box is on and NowCast runs (MapViewModel.AreNowCastGhostsShown).
		public Visibility GhostVisibility(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;

		private void OnOutlookLegendLoaded(object sender, RoutedEventArgs e)
		{
			if (sender is OutlookLegend legend) _link.AttachLegend(legend);
		}

		private void OnOutlookLegendExpandedChanged(object? sender, bool open) => _link.SaveLegend(open);

		// "Discussion." on the Cycle row - SPC's forecast discussion in its own window.
		private void OnDiscussionClick(object sender, RoutedEventArgs e)
		{
			if (ViewModel is not null) { ViewModel.IsOutlookDiscussionOpen = true; }
		}

		// Header show/hide box: IsChecked is ONE-WAY, so the box has already flipped itself by the time Click
		// fires and the VM's answer overwrites it - the same contract as PastCast's outlook box.
		private void OnOutlookHeaderClick(object sender, RoutedEventArgs e) => ViewModel?.Outlook.ToggleShown();

		// Short Range's box: the same one-way contract. Ticking it may turn NowCast off (MapViewModel's NowCast <-> MODEL).
		private void OnShortRangeHeaderClick(object sender, RoutedEventArgs e) => ViewModel?.ShortRange.ToggleShown();
	}
}
