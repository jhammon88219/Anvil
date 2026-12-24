using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Anvil.ViewModels;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>
	/// NowCast's warning cards (see the XAML header). The docked copy and the floating window's can both exist, so both follow
	/// one saved order.
	/// </summary>
	public sealed partial class TemporalPaneNowCastWarningCards : UserControl
	{
		private bool _savedStateApplied;

		public TemporalPaneNowCastWarningCards()
		{
			InitializeComponent();
			Loaded += (_, _) => ApplySavedState();
			Unloaded += (_, _) =>
			{
				if (_followed is not null) { _followed.NowCastWarningCardsOrderChanged -= OnOrderChanged; }
				_followed = null;
				_savedStateApplied = false;
			};
			SizeChanged += OnSizeChanged;
		}

		// The view model whose order this copy follows while loaded.
		private MapViewModel? _followed;

		// The other copy's cards were reordered (or this one's own: already in that order, so nothing moves).
		private void OnOrderChanged(object? sender, EventArgs e) =>
			TemporalPaneNowCastWarningTilePanel.ApplyOrder(ViewModel.NowCastWarningCardsOrder);

		// The control is stretched to its place, so its height is the room the rows open into (the panel snaps it to whole rows and
		// steps). Setting it re-measures the panel only, never this control, so it cannot loop.
		private void OnSizeChanged(object sender, SizeChangedEventArgs e) =>
			TemporalPaneNowCastWarningTilePanel.OpenHeight = e.NewSize.Height;

		// Once per load; while the copy lives, every change is saved as it happens and the order follows the other copy's.
		private void ApplySavedState()
		{
			if (_savedStateApplied || ViewModel is null) { return; }
			_savedStateApplied = true;
			_followed = ViewModel;
			_followed.NowCastWarningCardsOrderChanged += OnOrderChanged;
			TemporalPaneNowCastWarningTilePanel.ApplyOrder(ViewModel.NowCastWarningCardsOrder);
		}

		// A card dragged to a new place (the panel owns that drag): save the order.
		private void OnWarningCardsReordered(object? sender, EventArgs e) =>
			ViewModel.NowCastWarningCardsOrder = TemporalPaneNowCastWarningTilePanel.Order;

		/// <summary>The coordinator view model. Set by a {Binding} in Controls/DockItemTemplates.xaml, so it can arrive
		/// after the control is built: the x:Binds are refreshed when it does.</summary>
		public MapViewModel ViewModel
		{
			get => (MapViewModel)GetValue(ViewModelProperty);
			set => SetValue(ViewModelProperty, value);
		}

		public static readonly DependencyProperty ViewModelProperty =
			DependencyProperty.Register(nameof(ViewModel), typeof(MapViewModel), typeof(TemporalPaneNowCastWarningCards),
				new PropertyMetadata(null, (d, _) =>
				{
					var cards = (TemporalPaneNowCastWarningCards)d;
					cards.Bindings.Update();
					if (cards.IsLoaded) { cards.ApplySavedState(); }
				}));
	}
}
