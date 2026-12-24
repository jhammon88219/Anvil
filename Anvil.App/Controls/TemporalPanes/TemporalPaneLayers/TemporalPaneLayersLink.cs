using System;
using Anvil.Controls.Primitives;
using Anvil.Controls.TemporalPanes.DragMoveLayerExpanders;
using Anvil.ViewModels;

namespace Anvil.Controls.TemporalPanes.TemporalPaneLayers
{
	/// <summary>
	/// Ties one copy of a layer list to the view model: the saved layer order, and which rows (and the outlook legend's fold)
	/// are open. The pane's copy and the floating window's both exist at once, and NowCast's and ForeCast's lists share one
	/// order, so a change in any of them reaches the others here.
	/// </summary>
	internal sealed class TemporalPaneLayersLink
	{
		private readonly DragMoveLayerExpanderHost _host;
		private readonly TemporalMode _orderMode;
		private readonly string _keyPrefix;

		private MapViewModel? _viewModel;
		private bool _persisting;
		private OutlookLegend? _legend;

		/// <param name="orderMode">Whose order the list follows: ForeCast's is NowCast's, shared (MapViewModel's GHOST ROWS).</param>
		/// <param name="keyPrefix">The saved open / closed keys start with this: "now", "past" or "fore".</param>
		public TemporalPaneLayersLink(DragMoveLayerExpanderHost host, TemporalMode orderMode, string keyPrefix)
		{
			_host = host;
			_orderMode = orderMode;
			_keyPrefix = keyPrefix;
			_host.Reordered += (_, _) => _viewModel?.SetLayerOrder(_orderMode, _host.LayerOrder);
		}

		private string LegendKey => _keyPrefix + "/outlook-legend";

		/// <summary>The list is on screen: take the saved state, and follow it from now on.</summary>
		public void Attach(MapViewModel? viewModel)
		{
			if (ReferenceEquals(_viewModel, viewModel)) return;
			Detach();
			if (viewModel is null) return;
			_viewModel = viewModel;
			_host.ApplyLayerOrder(viewModel.LayerOrderFor(_orderMode));
			if (!_persisting)
			{
				_persisting = true;
				_host.PersistExpansion(_keyPrefix, viewModel.IsSectionExpanded, viewModel.SetSectionExpanded);
			}
			viewModel.LayerOrderChanged += OnLayerOrderChanged;
			viewModel.SectionExpandedChanged += OnSectionExpandedChanged;
		}

		/// <summary>The list is gone. Important: the view model lives as long as the app, so an unhooked copy would too.</summary>
		public void Detach()
		{
			if (_viewModel is not { } old) return;
			old.LayerOrderChanged -= OnLayerOrderChanged;
			old.SectionExpandedChanged -= OnSectionExpandedChanged;
			_viewModel = null;
		}

		/// <summary>The outlook legend appeared (it sits in a row's body, built when the row first opens).</summary>
		public void AttachLegend(OutlookLegend legend)
		{
			_legend = legend;
			legend.IsExpanded = _viewModel?.IsSectionExpanded(LegendKey) ?? false;
		}

		/// <summary>The user folded or opened the legend.</summary>
		public void SaveLegend(bool open) => _viewModel?.SetSectionExpanded(LegendKey, open);

		private void OnLayerOrderChanged(object? sender, TemporalMode mode)
		{
			// Nothing moves in the list the change came from: it is already in that order.
			if (mode == _orderMode && _viewModel is { } vm) _host.ApplyLayerOrder(vm.LayerOrderFor(mode));
		}

		private void OnSectionExpandedChanged(object? sender, string key)
		{
			if (_viewModel?.IsSectionExpanded(key) is not bool open) return;
			if (key == LegendKey)
			{
				if (_legend is not null) _legend.IsExpanded = open;
				return;
			}
			_host.ApplyExpansion(_keyPrefix, key, open);
		}
	}
}
