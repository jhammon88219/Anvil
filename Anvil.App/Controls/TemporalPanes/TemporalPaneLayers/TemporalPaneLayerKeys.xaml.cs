using System;
using System.Collections.ObjectModel;
using System.Linq;
using Anvil.Controls.TemporalPanes.DragMoveLayerExpanders;
using Anvil.Layout;
using Anvil.Models;
using DragDock;
using DragDock.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Anvil.Controls.TemporalPanes.TemporalPaneLayers
{
	/// <summary>A mode's layers as keys, where there is no room for its list (see the XAML header).</summary>
	public sealed partial class TemporalPaneLayerKeys : UserControl
	{
		// The full-size slider: long enough on a line to mean it, at once when one is open already, and time to reach it once open.
		private static readonly TimeSpan OpenAfter = TimeSpan.FromMilliseconds(150), MoveAfter = TimeSpan.FromMilliseconds(60), CloseAfter = TimeSpan.FromMilliseconds(250);

		private readonly DispatcherTimer _timer = new();
		private TemporalPaneLayerKey? _pointed;
		private DragMoveLayerExpanderHost? _followed;
		private DockSlot? _slot;
		private ColumnsPanel? _panel;
		private LayerKeysLayout _layout = new(LayerKeysForm.Icons, 1);

		public TemporalPaneLayerKeys()
		{
			InitializeComponent();
			_timer.Tick += (_, _) => OpenOrClose();
			// In code because XAML's own size trigger looks at the whole window, and this follows its section.
			SizeChanged += (_, _) => PickLayout();
			Loaded += (_, _) =>
			{
				FollowHost(Host);
				FollowSlot(DockSlot.Of(this));
			};
			Unloaded += (_, _) =>
			{
				Close();
				FollowHost(null);
				FollowSlot(null);
			};
		}

		/// <summary>The list these keys stand in for.</summary>
		public DragMoveLayerExpanderHost Host
		{
			get => (DragMoveLayerExpanderHost)GetValue(HostProperty);
			set => SetValue(HostProperty, value);
		}

		public static readonly DependencyProperty HostProperty =
			DependencyProperty.Register(nameof(Host), typeof(DragMoveLayerExpanderHost), typeof(TemporalPaneLayerKeys), new PropertyMetadata(null, (d, e) =>
			{
				if (d is TemporalPaneLayerKeys { IsLoaded: true } keys) { keys.FollowHost(e.NewValue as DragMoveLayerExpanderHost); }
			}));

		/// <summary>There is room for the list, and there are no keys.</summary>
		public bool IsListShown
		{
			get => (bool)GetValue(IsListShownProperty);
			private set => SetValue(IsListShownProperty, value);
		}

		public static readonly DependencyProperty IsListShownProperty =
			DependencyProperty.Register(nameof(IsListShown), typeof(bool), typeof(TemporalPaneLayerKeys), new PropertyMetadata(false));

		/// <summary>The layers, top of the map first.</summary>
		public ObservableCollection<TemporalPaneLayerKeyItem> Items { get; } = new();

		public Visibility HiddenWhen(bool on) => on ? Visibility.Collapsed : Visibility.Visible;

		// -- The layers and their order: the list's --

		private void FollowHost(DragMoveLayerExpanderHost? host)
		{
			if (_followed is not null) { _followed.OrderChanged -= OnOrderChanged; }
			_followed = host;
			if (_followed is null) { return; }
			_followed.OrderChanged += OnOrderChanged;
			ShowOrder();
		}

		private void OnOrderChanged(object? sender, EventArgs e) => ShowOrder();

		private void ShowOrder()
		{
			if (_followed is not { } host) { return; }
			var rows = host.Layers.ToList();
			for (var i = 0; i < rows.Count; i++)
			{
				var at = -1;
				for (var j = i; j < Items.Count; j++)
				{
					if (ReferenceEquals(Items[j].Row, rows[i])) { at = j; break; }
				}
				if (at < 0) { Items.Insert(i, new TemporalPaneLayerKeyItem(rows[i]) { Form = _layout.Form }); }
				else if (at != i) { Items.Move(at, i); }
			}
			while (Items.Count > rows.Count) { Items.RemoveAt(Items.Count - 1); }
			PickLayout();
		}

		// -- What shows --

		private void FollowSlot(DockSlot? slot)
		{
			if (_slot is not null) { _slot.ShapeChanged -= OnShapeChanged; }
			_slot = slot;
			if (_slot is not null) { _slot.ShapeChanged += OnShapeChanged; }
			PickLayout();
		}

		private void OnShapeChanged(object? sender, EventArgs e) => PickLayout();

		private void PickLayout()
		{
			if (ActualWidth <= 0 || ActualHeight <= 0 || Items.Count == 0) { return; }
			var isStrip = _slot?.Shape == DockShape.Strip;
			VisualStateManager.GoToState(this, isStrip ? "Strip" : "Titled", false);
			var layout = LayerKeysLayout.For(ActualWidth, ActualHeight, isStrip, Items.Count);
			if (layout.Form != LayerKeysForm.Icons) { Close(); }
			_layout = layout;
			foreach (var item in Items) { item.Form = layout.Form; }
			if (_panel is not null) { _panel.Columns = layout.Across; }
			IsListShown = layout.Form == LayerKeysForm.List;
		}

		// In code because an items panel's own template has nothing to bind this to.
		private void OnPanelLoaded(object sender, RoutedEventArgs e)
		{
			_panel = (ColumnsPanel)sender;
			_panel.Columns = _layout.Across;
		}

		// -- The full-size slider, for a key with only its mark --

		private void OnKeyLinePointedChanged(object? sender, EventArgs e)
		{
			if (sender is not TemporalPaneLayerKey key || key.Item.Form != LayerKeysForm.Icons) { return; }
			if (key.IsLinePointed)
			{
				_pointed = key;
				LookAfter(TemporalPaneLayerKeysPopup.IsOpen ? MoveAfter : OpenAfter);
			}
			else if (ReferenceEquals(key, _pointed))
			{
				_pointed = null;
				LookAfter(CloseAfter);
			}
		}

		private void OnSliderPointedChanged(object? sender, EventArgs e)
		{
			if (!TemporalPaneLayerKeySlider.IsPointed) { LookAfter(CloseAfter); }
		}

		private void LookAfter(TimeSpan time)
		{
			_timer.Stop();
			_timer.Interval = time;
			_timer.Start();
		}

		private void OpenOrClose()
		{
			_timer.Stop();
			if (_pointed is { } key)
			{
				if (TemporalPaneLayerKeysPopup.IsOpen && ReferenceEquals(TemporalPaneLayerKeySlider.Item, key.Item)) { return; }
				// Closed first: an open popup does not follow a new target.
				TemporalPaneLayerKeysPopup.IsOpen = false;
				TemporalPaneLayerKeySlider.Item = key.Item;
				TemporalPaneLayerKeysPopup.PlacementTarget = key.Line;
				TemporalPaneLayerKeysPopup.IsOpen = true;
			}
			else if (!TemporalPaneLayerKeySlider.IsPointed)
			{
				TemporalPaneLayerKeysPopup.IsOpen = false;
			}
		}

		private void Close()
		{
			_timer.Stop();
			_pointed = null;
			TemporalPaneLayerKeysPopup.IsOpen = false;
		}
	}
}
