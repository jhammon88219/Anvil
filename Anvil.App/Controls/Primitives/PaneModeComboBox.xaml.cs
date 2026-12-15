using Anvil.Models;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Anvil.Controls.Primitives
{
	/// <summary>
	/// The Radar menu's Pane Mode picker: one, two or four map panes (see the XAML header for the look and the rules).
	/// Host contract: bind <see cref="Layout"/> two-way to the radar view model's PaneLayout.
	/// </summary>
	public sealed partial class PaneModeComboBox : UserControl
	{
		private bool _isPointerOver;
		private bool _isPressed;

		public PaneModeComboBox()
		{
			InitializeComponent();
			// WinUI has no public Cursor property - ProtectedCursor is set from inside the control itself.
			ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.Hand);
			// Important: a closed menu's controls get no IsEnabledChanged, so the look is brought up to date each time the
			// menu opens (bugs.md S44).
			Loaded += (_, _) => UpdateVisualState();
		}

		/// <summary>The current pane layout. Written only by a click (or Enter, Space) on a row.</summary>
		public PaneLayout Layout
		{
			get => (PaneLayout)GetValue(LayoutProperty);
			set => SetValue(LayoutProperty, value);
		}

		public static readonly DependencyProperty LayoutProperty =
			DependencyProperty.Register(nameof(Layout), typeof(PaneLayout), typeof(PaneModeComboBox), new PropertyMetadata(PaneLayout.Single));

		public string LabelText(PaneLayout layout) => layout switch
		{
			PaneLayout.TwoAcross => "Double Pane",
			PaneLayout.Quad => "Quad Pane",
			_ => "Single Pane",
		};

		// -- Dropdown --
		private void OnTapped(object sender, TappedRoutedEventArgs e) => OpenDropDown();

		private void OnKeyDown(object sender, KeyRoutedEventArgs e)
		{
			if (e.Key is not (VirtualKey.Space or VirtualKey.Enter)) { return; }
			OpenDropDown();
			e.Handled = true;
		}

		private void OpenDropDown()
		{
			if (IsEnabled) { DropDown.ShowAt(Root); }
		}

		// As wide as the closed picker (less the presenter's 1px border each side), the current mode marked.
		private void OnDropDownOpening(object? sender, object e)
		{
			ModeList.Width = System.Math.Max(0, Root.ActualWidth - 2);
			ModeList.SelectedIndex = (int)Layout;
		}

		private void OnModeClick(object sender, ItemClickEventArgs e)
		{
			DropDown.Hide();
			var row = ModeList.Items.IndexOf(e.ClickedItem);
			if (row >= 0) { Layout = (PaneLayout)row; }
		}

		// -- Visual states: the same order as TiltComboBox - Disabled wins, then Pressed, then PointerOver. --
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

		private void UpdateVisualState() =>
			VisualStateManager.GoToState(this, !IsEnabled ? "Disabled" : _isPressed ? "Pressed" : _isPointerOver ? "PointerOver" : "Normal", true);
	}
}
