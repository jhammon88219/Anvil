using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DragDock.WinUI
{
	/// <summary>A section's tabs, docked or floating (see the XAML header).</summary>
	internal sealed partial class DockTabStrip : UserControl
	{
		public DockTabStrip()
		{
			InitializeComponent();
		}

		/// <summary>The tabs it shows.</summary>
		public DockTabsPlace? Tabs
		{
			get => (DockTabsPlace?)GetValue(TabsProperty);
			set => SetValue(TabsProperty, value);
		}

		public static readonly DependencyProperty TabsProperty =
			DependencyProperty.Register(nameof(Tabs), typeof(DockTabsPlace), typeof(DockTabStrip), new PropertyMetadata(null));

		/// <summary>The host's words.</summary>
		public DockWords? Words
		{
			get => (DockWords?)GetValue(WordsProperty);
			set => SetValue(WordsProperty, value);
		}

		public static readonly DependencyProperty WordsProperty =
			DependencyProperty.Register(nameof(Words), typeof(DockWords), typeof(DockTabStrip), new PropertyMetadata(null));

		// -- x:Bind helpers --

		public Visibility ShownWhen(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

		private void OnTabClick(object? sender, EventArgs e)
		{
			if (sender is DockDragHandle { Item: { } item }) DockTabsPlace.BringToFront(item);
		}

		private void OnMoreTabsOpening(object? sender, object e) =>
			DockTabStripMoreTabs.ItemsSource = Tabs?.Tabs.Where(t => !t.HasPlace).ToList();

		private void OnMoreTabClick(object sender, ItemClickEventArgs e)
		{
			DockTabStripMoreFlyout.Hide();
			if (e.ClickedItem is DockTabPlace { Item: { } item }) DockTabsPlace.BringToFront(item);
		}
	}
}
