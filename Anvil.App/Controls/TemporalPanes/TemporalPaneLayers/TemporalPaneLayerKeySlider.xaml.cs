using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Anvil.Controls.TemporalPanes.TemporalPaneLayers
{
	/// <summary>A layer's opacity at full size (see the XAML header).</summary>
	public sealed partial class TemporalPaneLayerKeySlider : UserControl
	{
		private readonly PointerHold _pointer;

		public TemporalPaneLayerKeySlider()
		{
			InitializeComponent();
			_pointer = new PointerHold(this);
			_pointer.Changed += (_, _) => PointedChanged?.Invoke(this, EventArgs.Empty);
		}

		/// <summary>The layer.</summary>
		public TemporalPaneLayerKeyItem? Item
		{
			get => (TemporalPaneLayerKeyItem?)GetValue(ItemProperty);
			set => SetValue(ItemProperty, value);
		}

		public static readonly DependencyProperty ItemProperty =
			DependencyProperty.Register(nameof(Item), typeof(TemporalPaneLayerKeyItem), typeof(TemporalPaneLayerKeySlider), new PropertyMetadata(null));

		/// <summary>The pointer is on it, or drags its slider.</summary>
		internal bool IsPointed => _pointer.IsOn;

		/// <summary><see cref="IsPointed"/> changed.</summary>
		public event EventHandler? PointedChanged;
	}
}
