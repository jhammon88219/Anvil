using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>
	/// A minimized temporal pane's whole face (see the XAML header): one icon key per layer. Placed
	/// and filled by its <see cref="TemporalPane"/>.
	/// </summary>
	public sealed partial class TemporalPaneKeyColumn : UserControl
	{
		public TemporalPaneKeyColumn()
		{
			InitializeComponent();
		}

		/// <summary>The keys, top first (the pane's z-order).</summary>
		public IReadOnlyList<TemporalPaneKeyColumnItem>? Items
		{
			get => (IReadOnlyList<TemporalPaneKeyColumnItem>?)GetValue(ItemsProperty);
			set => SetValue(ItemsProperty, value);
		}
		public static readonly DependencyProperty ItemsProperty =
			DependencyProperty.Register(nameof(Items), typeof(IReadOnlyList<TemporalPaneKeyColumnItem>), typeof(TemporalPaneKeyColumn),
				new PropertyMetadata(null));

		/// <summary>The first key's top, px from the pane's top (the full pane's first layer row).</summary>
		public double KeysTop
		{
			get => (double)GetValue(KeysTopProperty);
			set => SetValue(KeysTopProperty, value);
		}
		public static readonly DependencyProperty KeysTopProperty =
			DependencyProperty.Register(nameof(KeysTop), typeof(double), typeof(TemporalPaneKeyColumn), new PropertyMetadata(0.0));

		public Thickness TopMargin(double top) => new(0, Math.Max(0, top), 0, 0);
	}
}
