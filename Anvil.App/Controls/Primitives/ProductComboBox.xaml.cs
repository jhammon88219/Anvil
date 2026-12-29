using System.Collections.Generic;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Anvil.ViewModels;
using Windows.System;

namespace Anvil.Controls.Primitives
{
	/// <summary>
	/// The radar Product selector: a short name and a chevron, with the full product name in the dropdown
	/// rows (see ProductComboBox.xaml for the two presentations and why this is a UserControl rather than a
	/// templated ComboBox).
	///
	/// <para>Host contract: bind <see cref="ItemsSource"/> to the product list and <see cref="SelectedIndex"/>
	/// two-way to the pane's product index. That is the whole contract - this control draws no colour ramp,
	/// so it takes no inspect state. The legend beside it (<see cref="ProductColorRamp"/>) owns all of
	/// that; see the header comment in the XAML for why the two came apart.</para>
	/// </summary>
	public sealed partial class ProductComboBox : UserControl
	{
		// Guards the two-way echo between our SelectedIndex and the dropdown ListView's own selection.
		private bool _syncingSelection;
		private bool _isPointerOver;
		private bool _isPressed;

		public ProductComboBox()
		{
			InitializeComponent();
			// WinUI has no public Cursor property - ProtectedCursor is set from inside the control itself.
			ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.Hand);
			// Important: a closed menu's controls get no IsEnabledChanged, so in the Radar menu the look is brought up to date
			// each time the menu opens (bugs.md S44).
			Loaded += (_, _) => UpdateVisualState();
		}

		/// <summary>The selectable products. Bound to the VM's product list.</summary>
		public IReadOnlyList<RadarProductOption>? ItemsSource
		{
			get => (IReadOnlyList<RadarProductOption>?)GetValue(ItemsSourceProperty);
			set => SetValue(ItemsSourceProperty, value);
		}

		public static readonly DependencyProperty ItemsSourceProperty =
			DependencyProperty.Register(nameof(ItemsSource), typeof(IReadOnlyList<RadarProductOption>),
				typeof(ProductComboBox), new PropertyMetadata(null, OnSelectionInputChanged));

		/// <summary>Index of the selected product. Two-way bindable to the pane's product index.</summary>
		public int SelectedIndex
		{
			get => (int)GetValue(SelectedIndexProperty);
			set => SetValue(SelectedIndexProperty, value);
		}

		public static readonly DependencyProperty SelectedIndexProperty =
			DependencyProperty.Register(nameof(SelectedIndex), typeof(int), typeof(ProductComboBox),
				new PropertyMetadata(-1, OnSelectionInputChanged));

		/// <summary>The selected product, resolved from ItemsSource + SelectedIndex. Drives the closed area.</summary>
		public RadarProductOption? SelectedItem
		{
			get => (RadarProductOption?)GetValue(SelectedItemProperty);
			private set => SetValue(SelectedItemProperty, value);
		}

		public static readonly DependencyProperty SelectedItemProperty =
			DependencyProperty.Register(nameof(SelectedItem), typeof(RadarProductOption),
				typeof(ProductComboBox), new PropertyMetadata(null));

		// SelectedItem is derived from the two inputs, so re-resolve it when either lands (the list arrives
		// from the VM after the index in practice, so this can't assume an order).
		private static void OnSelectionInputChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
			((ProductComboBox)d).ResolveSelectedItem();

		private void ResolveSelectedItem()
		{
			var items = ItemsSource;
			var i = SelectedIndex;
			SelectedItem = items is not null && i >= 0 && i < items.Count ? items[i] : null;
		}

		/// <summary>Draws the closed picker as a box at rest, with the full product name, for the Radar menu's lines. Off in the pane headers, where
		/// the picker blends into the bar.</summary>
		public bool IsBoxed
		{
			get => (bool)GetValue(IsBoxedProperty);
			set => SetValue(IsBoxedProperty, value);
		}

		public static readonly DependencyProperty IsBoxedProperty =
			DependencyProperty.Register(nameof(IsBoxed), typeof(bool), typeof(ProductComboBox), new PropertyMetadata(false));

		/// <summary>A boxed picker inside a box its host draws (Products and Tilts' lines): the same size, without its own at rest.</summary>
		public bool IsJoined
		{
			get => (bool)GetValue(IsJoinedProperty);
			set => SetValue(IsJoinedProperty, value);
		}

		public static readonly DependencyProperty IsJoinedProperty =
			DependencyProperty.Register(nameof(IsJoined), typeof(bool), typeof(ProductComboBox), new PropertyMetadata(false));

		public Visibility RestBoxVisibility(bool boxed, bool joined) => boxed && !joined ? Visibility.Visible : Visibility.Collapsed;

		/// <summary>The boxed picker shows the full name after the short one. Off = the short name only.</summary>
		public bool IsFullNameShown
		{
			get => (bool)GetValue(IsFullNameShownProperty);
			set => SetValue(IsFullNameShownProperty, value);
		}

		public static readonly DependencyProperty IsFullNameShownProperty =
			DependencyProperty.Register(nameof(IsFullNameShown), typeof(bool), typeof(ProductComboBox), new PropertyMetadata(true));

		public Visibility LongLabelVisibility(bool boxed, bool shown) => boxed && shown ? Visibility.Visible : Visibility.Collapsed;

		// -- Dropdown -----------------------------------------------------------------------------
		private void OnTapped(object sender, TappedRoutedEventArgs e) => OpenDropDown();

		// Keyboard parity with a combo box: Space/Enter opens it (the ListView takes arrow keys + Enter
		// from there).
		private void OnKeyDown(object sender, KeyRoutedEventArgs e)
		{
			if (e.Key is not (VirtualKey.Space or VirtualKey.Enter)) return;
			OpenDropDown();
			e.Handled = true;
		}

		private void OpenDropDown()
		{
			if (!IsEnabled || ItemsSource is not { Count: > 0 }) return;
			DropDown.ShowAt(Root);
		}

		// Sync the ListView to the current product. It no longer forces the flyout to the closed control's
		// width - see the XAML note: with no ramps there is nothing to line up, and the closed state is far
		// narrower than a full product name.
		private void OnDropDownOpening(object? sender, object e)
		{
			_syncingSelection = true;
			ProductList.SelectedIndex = SelectedIndex;
			_syncingSelection = false;
		}

		private void OnProductListSelectionChanged(object sender, SelectionChangedEventArgs e)
		{
			if (_syncingSelection) return;

			// A cleared selection is not a user pick, so it must not close the dropdown or write back.
			var i = ProductList.SelectedIndex;
			if (i < 0) return;

			if (i != SelectedIndex) SelectedIndex = i;
			DropDown.Hide();
		}

		// -- Visual states ------------------------------------------------------------------------
		private void OnPointerEntered(object sender, PointerRoutedEventArgs e)
		{
			_isPointerOver = true;
			UpdateVisualState();
		}

		private void OnPointerExited(object sender, PointerRoutedEventArgs e)
		{
			_isPointerOver = false;
			_isPressed = false;
			UpdateVisualState();
		}

		private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
		{
			_isPressed = true;
			UpdateVisualState();
		}

		private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
		{
			_isPressed = false;
			UpdateVisualState();
		}

		private void OnIsEnabledChanged(object sender, DependencyPropertyChangedEventArgs e) => UpdateVisualState();

		private void UpdateVisualState()
		{
			var state = !IsEnabled ? "Disabled"
				: _isPressed ? "Pressed"
				: _isPointerOver ? "PointerOver"
				: "Normal";
			VisualStateManager.GoToState(this, state, true);
		}
	}
}
