using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Anvil.ViewModels;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>
	/// NowCast's warning cards (see the XAML header). One copy lives in the NowCast pane's DockSlot while docked; the
	/// floating window has its own, which exists (hidden) while they are docked too, so both follow one saved order.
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
				if (_followed is not null)
				{
					_followed.NowCastWarningCardsOrderChanged -= OnOrderChanged;
					_followed.TemporalLayoutApplied -= OnTemporalLayoutApplied;
				}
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

		/// <summary>True for the floating window's copy (set by Controls/DockItemTemplates.xaml): the window's
		/// height is the tiles' room. Never saved as the docked cards' height.</summary>
		public bool IsFloating
		{
			get => (bool)GetValue(IsFloatingProperty);
			set => SetValue(IsFloatingProperty, value);
		}

		public static readonly DependencyProperty IsFloatingProperty =
			DependencyProperty.Register(nameof(IsFloating), typeof(bool), typeof(TemporalPaneNowCastWarningCards),
				new PropertyMetadata(false, (d, _) => ((TemporalPaneNowCastWarningCards)d).ShowState()));

		private void ShowState() =>
			VisualStateManager.GoToState(this, IsFloating ? "WarningCardsFloating" : _shut ? "WarningCardsShut" : "WarningCardsOpen", false);

		// Floating: the control is stretched to the window's body, so its height is the room the rows open into (the panel
		// snaps it to whole rows and steps, as the pane's handle does). Setting it re-measures the panel only, never this
		// control, so it cannot loop.
		private void OnSizeChanged(object sender, SizeChangedEventArgs e)
		{
			if (!IsFloating) { return; }
			TemporalPaneNowCastWarningTilePanel.OpenHeight = e.NewSize.Height;
		}

		// Once per load; while the copy lives, every change is saved as it happens and the order follows the other copy's.
		private void ApplySavedState()
		{
			if (_savedStateApplied || ViewModel is null) { return; }
			_savedStateApplied = true;
			_followed = ViewModel;
			_followed.NowCastWarningCardsOrderChanged += OnOrderChanged;
			_followed.TemporalLayoutApplied += OnTemporalLayoutApplied;
			TemporalPaneNowCastWarningTilePanel.ApplyOrder(ViewModel.NowCastWarningCardsOrder);
			ApplySavedHeight();
		}

		// Another mode combo's layout, or a reset one.
		private void OnTemporalLayoutApplied(object? sender, EventArgs e) => ApplySavedHeight();

		private void ApplySavedHeight()
		{
			// Floating: the window sizes the tiles (OnSizeChanged); the saved height and shut are the docked cards'.
			if (IsFloating) { return; }
			// Nothing saved (0) = the top row alone at its max, the cards as they first came.
			var saved = ViewModel.NowCastWarningCardsHeight;
			TemporalPaneNowCastWarningTilePanel.OpenHeight = saved > 0 ? saved : TemporalPaneNowCastWarningTilePanel.FullRowHeight;
			_shut = ViewModel.NowCastWarningCardsCollapsed;
			ShowState();
		}

		// A card dragged to a new place (the panel owns that drag): save the order.
		private void OnWarningCardsReordered(object? sender, EventArgs e) =>
			ViewModel.NowCastWarningCardsOrder = TemporalPaneNowCastWarningTilePanel.Order;

		// -- THE HEIGHT (docked; the handle is the pane's, TemporalPaneNowCastContent). The panel snaps it to whole rows. --

		private bool _shut;
		private double _openHeightAtDragStart;

		/// <summary>The smallest the cards get before they shut: the top row, band and count.</summary>
		internal static double LeastHeight => TemporalPaneNowCastWarningTilePanel.MinRowHeight;

		/// <summary>Every row full: there is nothing more to open.</summary>
		internal double MostHeight => TemporalPaneNowCastWarningTilePanel.MostHeight(ActualWidth);

		/// <summary>The height the cards take now; 0 = shut.</summary>
		internal double ShownHeight => _shut ? 0 : TemporalPaneNowCastWarningTilePanel.SnappedHeight(ActualWidth);

		/// <summary>A drag of the handle under the cards begins.</summary>
		internal void BeginResize() => _openHeightAtDragStart = TemporalPaneNowCastWarningTilePanel.OpenHeight;

		/// <summary>The height asked for during a drag; 0 = shut. Read <see cref="ShownHeight"/> for what it came to. Saved by
		/// <see cref="EndResize"/>, never per move.</summary>
		internal void ResizeTo(double height)
		{
			_shut = height <= 0;
			if (!_shut) { TemporalPaneNowCastWarningTilePanel.OpenHeight = height; }
			ShowState();
		}

		/// <summary>The drag is over: save it. Shut cards keep the height from before it.</summary>
		internal void EndResize()
		{
			TemporalPaneNowCastWarningTilePanel.OpenHeight = _shut ? _openHeightAtDragStart : ShownHeight;
			if (ViewModel is null) { return; }
			ViewModel.NowCastWarningCardsHeight = TemporalPaneNowCastWarningTilePanel.OpenHeight;
			ViewModel.NowCastWarningCardsCollapsed = _shut;
		}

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
