using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace DragDock.WinUI
{
	/// <summary>
	/// The content of one floating window (see the XAML header). Made by <see cref="DockFloatingWindows"/>, which tells it what to
	/// show (<see cref="Show"/>).
	/// </summary>
	public sealed partial class DockFloatingFrame : UserControl
	{
		private DockItem? _front;

		internal DockFloatingFrame(DockHost host)
		{
			Host = host;
			Tabs = new DockTabsPlace(ShowTabLine);
			InitializeComponent();
		}

		/// <summary>The place in the main window its items dock in, for what the app set there.</summary>
		internal DockHost Host { get; }

		internal DockTabsPlace Tabs { get; }

		/// <summary>The views of the items that have been in front.</summary>
		internal ObservableCollection<DockFloatingContent> Contents { get; } = new();

		/// <summary>Shows these items, one in front.</summary>
		internal void Show(DockGroup group)
		{
			foreach (var gone in Contents.Where(c => !group.Items.Contains(c.Item)).ToList()) Contents.Remove(gone);
			if (!Contents.Any(c => ReferenceEquals(c.Item, group.Front))) Contents.Add(new DockFloatingContent(Host, group.Front));
			foreach (var content in Contents) content.IsShown = ReferenceEquals(content.Item, group.Front);
			Tabs.Show(group.Items.Count > 1 ? group.Items : [], group.Front);
			ShowTabLine();

			if (ReferenceEquals(group.Front, _front)) return;
			_front = group.Front;
			DockFloatingFrameTitle.Group = _front.Group;
			DockFloatingFrameTitle.Title = _front.Title;
			// Nothing at all without a template: a ContentControl would write the view model's type name.
			var buttons = DockTemplates.ForTitleButtons(_front);
			DockFloatingFrameTitleButtons.Content = null;
			DockFloatingFrameTitleButtons.ContentTemplate = buttons;
			if (buttons is not null) DockFloatingFrameTitleButtons.Content = _front.ViewModel;
		}

		/// <summary>The item in front is the one in use, so the line around its tab has the accent.</summary>
		internal bool IsInUse
		{
			get => (bool)GetValue(IsInUseProperty);
			set => SetValue(IsInUseProperty, value);
		}

		internal static readonly DependencyProperty IsInUseProperty =
			DependencyProperty.Register(nameof(IsInUse), typeof(bool), typeof(DockFloatingFrame), new PropertyMetadata(false));

		/// <summary>The part of the title row that drags the window (handed to Window.SetTitleBar).</summary>
		internal UIElement DragArea => DockFloatingFrameDragArea;

		/// <summary>The accent color as this window shows it now.</summary>
		internal Windows.UI.Color? AccentColor => (DockFloatingFrameRoot.Tag as SolidColorBrush)?.Color;

		/// <summary>Keeps the title row's right end clear of the system caption buttons.</summary>
		internal void SetCaptionInset(double logicalWidth) =>
			DockFloatingFrameCaptionColumn.Width = new GridLength(Math.Max(0, logicalWidth));

		/// <summary>Opens the title's menu at this place in the window.</summary>
		internal void ShowMenu(Point at)
		{
			if (_front is null) return;
			DockFloatingFrameMenu.Group = _front.Layout.GroupOf(_front);
			DockFloatingFrameMenu.ShowAt(DockFloatingFrameRoot, at);
		}

		private void OnTabsSizeChanged(object sender, SizeChangedEventArgs e) => ShowTabLine();

		private void ShowTabLine()
		{
			if (Tabs.Front is not { Rect.Width: > 0 } tab || DockFloatingFrameTabs.ActualWidth <= 0) return;
			var scale = XamlRoot?.RasterizationScale ?? 1;
			DockFloatingFrameTabLine.StrokeThickness = DockFrame.ThicknessAt(scale);
			var at = tab.Rect;
			at.X += DockFloatingFrameTabStrip.Margin.Left;
			DockFloatingFrameTabLine.Data = DockFrame.Under(DockFloatingFrameTabs.ActualWidth, at, scale);
		}

		private void OnDockClick(object sender, RoutedEventArgs e)
		{
			DockTrace.Write("dock button: click begins");
			if (_front is { } item) item.Layout.DockBack(item.Layout.GroupOf(item));
			DockTrace.Write("dock button: click ends");
		}

		// -- x:Bind helpers --

		private Visibility ShownWhen(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
	}

	/// <summary>One item's own view in a floating window.</summary>
	internal sealed partial class DockFloatingContent(DockHost host, DockItem item) : DockPlace
	{
		private bool _isShown;

		public DockHost Host { get; } = host;

		public DockItem Item { get; } = item;

		public DataTemplate? Template { get; } = DockTemplates.ForFloating(item);

		public bool IsShown { get => _isShown; set => Set(ref _isShown, value); }

		// -- x:Bind helpers --

		public Visibility ShownWhen(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

		public double EnabledOpacity(bool isEnabled) => isEnabled ? 1 : DockSlot.DisabledOpacity;
	}
}
