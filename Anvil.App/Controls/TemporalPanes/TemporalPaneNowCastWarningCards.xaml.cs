using System;
using System.Linq;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.System;
using Windows.UI.Core;
using Anvil.Models;
using Anvil.ViewModels;
using DragDock;
using DragDock.WinUI;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;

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
			foreach (var tile in TemporalPaneNowCastWarningTilePanel.Children.OfType<TemporalPaneNowCastWarningTile>()) { tile.CountChanged += (_, _) => ShowLayout(); }
			// In code because XAML's own size trigger looks at the whole window, and this follows its section.
			SizeChanged += (_, _) => ShowLayout();
			_settle = DispatcherQueue.CreateTimer();
			_settle.Interval = TimeSpan.FromMilliseconds(150);
			_settle.IsRepeating = false;
			_settle.Tick += (_, _) => Settle();
			TemporalPaneNowCastWarningCardsScroller.ViewChanged += (_, e) => { if (!e.IsIntermediate) { _settle.Start(); } };
			Loaded += (_, _) =>
			{
				FollowSlot(DockSlot.Of(this));
				ApplySavedState();
			};
			Unloaded += (_, _) =>
			{
				FollowSlot(null);
				_settle.Stop();
				if (_followed is not null) { _followed.NowCastWarningCardsOrderChanged -= OnOrderChanged; }
				_followed = null;
				_savedStateApplied = false;
			};
		}

		// -- What shows: by its size, whether the section has a title row or a grip, and what is in effect --

		private DockSlot? _slot;
		private WarningCardsLayout? _layout;

		private void FollowSlot(DockSlot? slot)
		{
			if (_slot is not null) { _slot.ShapeChanged -= OnShapeChanged; }
			_slot = slot;
			if (_slot is not null) { _slot.ShapeChanged += OnShapeChanged; }
			ShowLayout();
		}

		private void OnShapeChanged(object? sender, EventArgs e) => ShowLayout();

		private void ShowLayout()
		{
			if (ActualWidth <= 0 || ActualHeight <= 0) { return; }
			var isStrip = _slot?.Shape == DockShape.Strip;
			VisualStateManager.GoToState(this, isStrip ? "Strip" : "Section", false);
			var left = isStrip ? WarningCardsLayout.StripLeft : WarningCardsLayout.SectionSide;
			var right = isStrip ? WarningCardsLayout.StripRight : WarningCardsLayout.SectionSide;
			var tiles = TemporalPaneNowCastWarningTilePanel.Children.OfType<TemporalPaneNowCastWarningTile>().ToList();
			var layout = WarningCardsLayout.For(ActualWidth - left - right, ActualHeight - (isStrip ? 0 : WarningCardsLayout.SectionFoot), isStrip,
				tiles.Select(t => t.Count).ToList());

			// The same row stays on top as the rows get higher or lower. Another shape starts at the top.
			if (_layout is null || _layout.Shape != layout.Shape) { _row = 0; }
			if (_layout is null || _layout.Pitch != layout.Pitch) { _keepsRow = true; _settle.Start(); }
			_layout = layout;
			TemporalPaneNowCastWarningTilePanel.Show(layout);

			var more = TemporalPaneNowCastWarningCardsMore;
			more.Visibility = layout.More.IsShown ? Visibility.Visible : Visibility.Collapsed;
			if (!layout.More.IsShown) { return; }
			more.Text = $"+{layout.Missing.Count}";
			more.Margin = new Thickness(left + layout.More.X, layout.More.Y, 0, 0);
			more.Width = layout.More.Width;
			ToolTipService.SetToolTip(more, string.Join(", ", layout.Missing.Select(i => $"{tiles[i].Label} {tiles[i].Count}")));
		}

		// -- A scroll comes to rest on a whole row --

		private readonly DispatcherQueueTimer _settle; // a moment after the last scroll, so turning the wheel on is never fought
		private int _row;        // the one on top at rest
		private bool _keepsRow;  // the rows changed height, not the user the scroll

		private void Settle()
		{
			if (_layout is not { Pitch: > 0 } layout) { return; }
			// The scroll thumb or the section's edge is held: not yet.
			if (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.LeftButton).HasFlag(CoreVirtualKeyStates.Down)) { _settle.Start(); return; }
			var viewer = TemporalPaneNowCastWarningCardsScroller;
			if (!_keepsRow) { _row = WarningCardsLayout.SettledRow(viewer.VerticalOffset, _row, layout.Pitch); }
			_keepsRow = false;
			_row = Math.Min(_row, (int)Math.Round(viewer.ScrollableHeight / layout.Pitch));
			var to = Math.Min(_row * layout.Pitch, viewer.ScrollableHeight);
			if (Math.Abs(to - viewer.VerticalOffset) > 0.5) { viewer.ChangeView(null, to, null); }
		}

		// The view model whose order this copy follows while loaded.
		private MapViewModel? _followed;

		// The other copy's cards were reordered (or this one's own: already in that order, so nothing moves).
		private void OnOrderChanged(object? sender, EventArgs e)
		{
			TemporalPaneNowCastWarningTilePanel.ApplyOrder(ViewModel.NowCastWarningCardsOrder);
			ShowLayout();
		}

		// Once per load; while the copy lives, every change is saved as it happens and the order follows the other copy's.
		private void ApplySavedState()
		{
			if (_savedStateApplied || ViewModel is null) { return; }
			_savedStateApplied = true;
			_followed = ViewModel;
			_followed.NowCastWarningCardsOrderChanged += OnOrderChanged;
			TemporalPaneNowCastWarningTilePanel.ApplyOrder(ViewModel.NowCastWarningCardsOrder);
			ShowLayout();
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
