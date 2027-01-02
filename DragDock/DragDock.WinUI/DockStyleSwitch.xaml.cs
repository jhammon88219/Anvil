using System.ComponentModel;
using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.UI.ViewManagement;

namespace DragDock.WinUI
{
	/// <summary>The switch that freezes a section's style (see the XAML header).</summary>
	internal sealed partial class DockStyleSwitch : UserControl
	{
		/// <summary>What it takes of a title row.</summary>
		public const double RoomAcross = 28;

		/// <summary>How wide a section has to be to have it.</summary>
		public const double LeastSectionWidth = 240;

		// How far the knob goes.
		private const float Travel = 12;

		private static readonly UISettings s_windows = new();

		private bool _isPointerOver;

		public DockStyleSwitch()
		{
			InitializeComponent();
			// Visual states only apply to what is in the tree.
			Loaded += (_, _) => Refresh(slides: false);
		}

		/// <summary>The section in front where it is. Null = none.</summary>
		public DockItem? Item
		{
			get => (DockItem?)GetValue(ItemProperty);
			set => SetValue(ItemProperty, value);
		}

		public static readonly DependencyProperty ItemProperty =
			DependencyProperty.Register(nameof(Item), typeof(DockItem), typeof(DockStyleSwitch), new PropertyMetadata(null, OnItemChanged));

		/// <summary>There is room for it beside the title.</summary>
		public bool HasRoom
		{
			get => (bool)GetValue(HasRoomProperty);
			set => SetValue(HasRoomProperty, value);
		}

		public static readonly DependencyProperty HasRoomProperty =
			DependencyProperty.Register(nameof(HasRoom), typeof(bool), typeof(DockStyleSwitch), new PropertyMetadata(true, (d, _) => ((DockStyleSwitch)d).Refresh(slides: false)));

		/// <summary>The host's words.</summary>
		public DockWords? Words
		{
			get => (DockWords?)GetValue(WordsProperty);
			set => SetValue(WordsProperty, value);
		}

		public static readonly DependencyProperty WordsProperty =
			DependencyProperty.Register(nameof(Words), typeof(DockWords), typeof(DockStyleSwitch), new PropertyMetadata(null, (d, _) => ((DockStyleSwitch)d).ShowTip()));

		private static void OnItemChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
		{
			var self = (DockStyleSwitch)d;
			if (e.OldValue is DockItem old) old.PropertyChanged -= self.OnItemPropertyChanged;
			if (e.NewValue is DockItem item) item.PropertyChanged += self.OnItemPropertyChanged;
			self.Refresh(slides: false); // another section's: it was never at the other end
		}

		private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(DockItem.HasStyles) or nameof(DockItem.IsStyleFrozen)) Refresh(slides: true);
		}

		private void Refresh(bool slides)
		{
			Visibility = HasRoom && Item is { HasStyles: true } ? Visibility.Visible : Visibility.Collapsed;
			var isOn = Item is { IsStyleFrozen: true };
			DockStyleSwitchButton.IsChecked = isOn;
			DockStyleSwitchKnob.TranslationTransition = slides && s_windows.AnimationsEnabled ? new Vector3Transition { Duration = TimeSpan.FromMilliseconds(150) } : null;
			DockStyleSwitchKnob.Translation = new Vector3(isOn ? Travel : 0, 0, 0);
			ShowLook();
			ShowTip();
		}

		private void ShowLook() =>
			VisualStateManager.GoToState(this, DockStyleSwitchButton.IsChecked == true ? "On" : _isPointerOver ? "OffPointerOver" : "Off", useTransitions: false);

		// What a click would do now.
		private void ShowTip()
		{
			var isOn = DockStyleSwitchButton.IsChecked == true;
			DockStyleSwitchTip.Text = (isOn ? Words?.UnfreezeStyle : Words?.FreezeStyle) ?? "";
			DockStyleSwitchTipHint.Text = (isOn ? Words?.UnfreezeStyleHint : Words?.FreezeStyleHint) ?? "";
		}

		private void OnClick(object sender, RoutedEventArgs e)
		{
			if (Item is { } item) item.IsStyleFrozen = !item.IsStyleFrozen;
			Refresh(slides: true); // the button has turned itself over, also when nothing could be frozen
		}

		private void OnPointerEntered(object sender, PointerRoutedEventArgs e)
		{
			_isPointerOver = true;
			ShowTip(); // the app may have changed one of the words
			ShowLook();
		}

		private void OnPointerExited(object sender, PointerRoutedEventArgs e)
		{
			_isPointerOver = false;
			ShowLook();
		}
	}
}
