using System;
using System.ComponentModel;
using Anvil.Models;
using Anvil.ViewModels;
using DragDock;
using DragDock.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Anvil.Controls.Composites
{
	/// <summary>
	/// The Products and Tilts section's view, docked or floating (see the XAML header).
	/// </summary>
	public sealed partial class ProductsAndTilts : UserControl
	{
		private DockSlot? _slot;
		private ProductsAndTiltsViewModel? _followed;

		public ProductsAndTilts()
		{
			InitializeComponent();
			// In code because XAML's own size trigger looks at the whole window, and this follows its section.
			SizeChanged += (_, _) => ShowArrangement();
			Loaded += (_, _) =>
			{
				FollowSlot(DockSlot.Of(this));
				FollowSection(Section);
			};
			Unloaded += (_, _) =>
			{
				FollowSlot(null);
				FollowSection(null);
			};
		}

		/// <summary>The panes, a row each; the section's template binds it.</summary>
		public ProductsAndTiltsViewModel Section
		{
			get => (ProductsAndTiltsViewModel)GetValue(SectionProperty);
			set => SetValue(SectionProperty, value);
		}

		public static readonly DependencyProperty SectionProperty =
			DependencyProperty.Register(nameof(Section), typeof(ProductsAndTiltsViewModel), typeof(ProductsAndTilts),
				new PropertyMetadata(null, (d, e) =>
				{
					var view = (ProductsAndTilts)d;
					if (view.IsLoaded) { view.FollowSection(e.NewValue as ProductsAndTiltsViewModel); }
				}));

		/// <summary>The number and arrow keys, for a floating section: its window's keys never reach the main window's own handler.</summary>
		public RadarPaneKeysViewModel Keys
		{
			get => (RadarPaneKeysViewModel)GetValue(KeysProperty);
			set => SetValue(KeysProperty, value);
		}

		public static readonly DependencyProperty KeysProperty =
			DependencyProperty.Register(nameof(Keys), typeof(RadarPaneKeysViewModel), typeof(ProductsAndTilts), new PropertyMetadata(null));

		/// <summary>The rows' form, and how many go side by side.</summary>
		public ProductsAndTiltsLayout Arrangement
		{
			get => (ProductsAndTiltsLayout)GetValue(ArrangementProperty);
			private set => SetValue(ArrangementProperty, value);
		}

		public static readonly DependencyProperty ArrangementProperty =
			DependencyProperty.Register(nameof(Arrangement), typeof(ProductsAndTiltsLayout), typeof(ProductsAndTilts),
				new PropertyMetadata(ProductsAndTiltsRow.NoArrangement));

		private void OnKeyDown(object sender, KeyRoutedEventArgs e)
		{
			if (Keys is { } keys) { PaneKeyInput.Handle(e, keys); }
		}

		public Visibility ShownWhen(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

		// -- What shows: by its size, whether the section has a title row or a grip, and how many panes are up --

		private void FollowSlot(DockSlot? slot)
		{
			if (_slot is not null) { _slot.ShapeChanged -= OnSlotShapeChanged; }
			_slot = slot;
			if (_slot is not null) { _slot.ShapeChanged += OnSlotShapeChanged; }
			ShowArrangement();
		}

		private void OnSlotShapeChanged(object? sender, EventArgs e) => ShowArrangement();

		private void FollowSection(ProductsAndTiltsViewModel? section)
		{
			if (_followed is not null) { _followed.PropertyChanged -= OnSectionPropertyChanged; }
			_followed = section;
			if (_followed is not null) { _followed.PropertyChanged += OnSectionPropertyChanged; }
			ShowArrangement();
		}

		private void OnSectionPropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName == nameof(ProductsAndTiltsViewModel.RowCount)) { ShowArrangement(); }
		}

		private void ShowArrangement()
		{
			if (ActualWidth <= 0 || ActualHeight <= 0 || Section is not { } section) { return; }
			var isStrip = _slot?.Shape == DockShape.Strip;
			VisualStateManager.GoToState(this, isStrip ? "Strip" : "Titled", false);
			var arrangement = ProductsAndTiltsLayout.For(ActualWidth, ActualHeight, isStrip, section.RowCount);
			if (arrangement != Arrangement) { Arrangement = arrangement; }
		}
	}
}
