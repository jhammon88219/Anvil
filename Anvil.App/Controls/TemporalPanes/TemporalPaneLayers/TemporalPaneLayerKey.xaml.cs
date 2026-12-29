using System;
using System.ComponentModel;
using Anvil.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Anvil.Controls.TemporalPanes.TemporalPaneLayers
{
	/// <summary>One map layer as a key: the switch, and its opacity along the bottom edge (see the XAML header).</summary>
	public sealed partial class TemporalPaneLayerKey : UserControl
	{
		private readonly PointerHold _line;
		private TemporalPaneLayerKeyItem? _followed;

		public TemporalPaneLayerKey()
		{
			InitializeComponent();
			_line = new PointerHold(TemporalPaneLayerKeyOpacity);
			_line.Changed += (_, _) => ShowPointed();
			Loaded += (_, _) =>
			{
				Follow(Item);
				ShowState();
			};
			Unloaded += (_, _) => Follow(null);
		}

		/// <summary>The layer.</summary>
		public TemporalPaneLayerKeyItem Item
		{
			get => (TemporalPaneLayerKeyItem)GetValue(ItemProperty);
			set => SetValue(ItemProperty, value);
		}

		public static readonly DependencyProperty ItemProperty =
			DependencyProperty.Register(nameof(Item), typeof(TemporalPaneLayerKeyItem), typeof(TemporalPaneLayerKey), new PropertyMetadata(null, (d, e) =>
			{
				if (d is TemporalPaneLayerKey { IsLoaded: true } key) { key.Follow(e.NewValue as TemporalPaneLayerKeyItem); }
			}));

		/// <summary>The pointer is on the opacity line, or drags it.</summary>
		public bool IsLinePointed
		{
			get => (bool)GetValue(IsLinePointedProperty);
			private set => SetValue(IsLinePointedProperty, value);
		}

		public static readonly DependencyProperty IsLinePointedProperty =
			DependencyProperty.Register(nameof(IsLinePointed), typeof(bool), typeof(TemporalPaneLayerKey), new PropertyMetadata(false));

		/// <summary><see cref="IsLinePointed"/> changed.</summary>
		public event EventHandler? LinePointedChanged;

		/// <summary>What a full-size slider opens against: its foot is the foot of a strip.</summary>
		internal FrameworkElement Line => TemporalPaneLayerKeyOpacity;

		// -- x:Bind helpers --

		public Visibility MarkShown(LayerKeysForm form) => ShownWhen(form == LayerKeysForm.Icons);
		public Visibility NamedShown(LayerKeysForm form) => ShownWhen(form != LayerKeysForm.Icons);
		public Visibility FullNameShown(LayerKeysForm form) => ShownWhen(form == LayerKeysForm.FullNames);
		public Visibility ShortNameShown(LayerKeysForm form) => ShownWhen(form == LayerKeysForm.Names);
		public Visibility PercentShown(bool pointed, LayerKeysForm form) => ShownWhen(pointed && form == LayerKeysForm.FullNames);
		public bool HasBubble(LayerKeysForm form) => form == LayerKeysForm.Names;
		public Thickness NamedMargin(LayerKeysForm form) => form == LayerKeysForm.FullNames ? new(8, 0, 8, 0) : new(6, 0, 6, 0);
		public double NamedGap(LayerKeysForm form) => form == LayerKeysForm.FullNames ? 8 : 6;

		// On the straight part of the edge, between the round corners, and 5 past the key's foot.
		public Thickness LineMargin(LayerKeysForm form) => form == LayerKeysForm.Icons ? new(4, 0, 4, -5) : new(6, 0, 6, -5);

		private static Visibility ShownWhen(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

		private void OnClick(object sender, RoutedEventArgs e) => Item?.Click();

		private void Follow(TemporalPaneLayerKeyItem? item)
		{
			if (_followed is not null) { _followed.PropertyChanged -= OnItemChanged; }
			_followed = item;
			if (_followed is not null) { _followed.PropertyChanged += OnItemChanged; }
			ShowState();
			ShowPointed();
		}

		private void OnItemChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(TemporalPaneLayerKeyItem.State) or nameof(TemporalPaneLayerKeyItem.Form)) { ShowState(); }
			if (e.PropertyName is nameof(TemporalPaneLayerKeyItem.IsOpacityEnabled)) { ShowPointed(); }
		}

		private void ShowState()
		{
			if (Item is not { } item) { return; }
			VisualStateManager.GoToState(this, item.State switch
			{
				LayerKeyState.Shown => "LayerShown",
				LayerKeyState.PartlyShown => "LayerPartlyShown",
				_ => item.Form == LayerKeysForm.Icons ? "LayerHiddenMark" : "LayerHidden",
			}, false);
		}

		// A line that is switched off under the pointer is never told that the pointer left.
		private void ShowPointed()
		{
			var pointed = _line.IsOn && Item is { IsOpacityEnabled: true };
			if (pointed == IsLinePointed) { return; }
			IsLinePointed = pointed;
			// The grown line hangs over the row of keys under it, so this key is drawn over them meanwhile.
			if (VisualTreeHelper.GetParent(this) is UIElement container) { Canvas.SetZIndex(container, pointed ? 1 : 0); }
			LinePointedChanged?.Invoke(this, EventArgs.Empty);
		}
	}
}
