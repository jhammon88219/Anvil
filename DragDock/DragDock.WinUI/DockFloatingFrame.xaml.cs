using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace DragDock.WinUI
{
	/// <summary>
	/// The content of one floating window (see the XAML header). Made by <see cref="DockFloatingWindows"/> for one item.
	/// </summary>
	public sealed partial class DockFloatingFrame : UserControl
	{
		private readonly DockItem _item;

		internal DockFloatingFrame(DockItem item, DockHost host)
		{
			_item = item;
			Host = host;
			InitializeComponent();
			DockFloatingFrameTitle.Group = item.Group;
			DockFloatingFrameTitle.Title = item.Title;
			if (DockTemplates.ForTitleButtons(item) is { } titleButtons)
			{
				DockFloatingFrameTitleButtons.ContentTemplate = titleButtons;
				DockFloatingFrameTitleButtons.Content = item.ViewModel;
			}
			DockFloatingFrameContent.ContentTemplate = DockTemplates.ForFloating(item);
			DockFloatingFrameContent.Content = item.ViewModel;
			ShowEnabled();
			item.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(DockItem.IsEnabled)) ShowEnabled(); };
		}

		/// <summary>The place in the main window its item docks in, for what the app set there.</summary>
		internal DockHost Host { get; }

		// The content only: a disabled item's window still moves, docks and closes.
		private void ShowEnabled()
		{
			DockFloatingFrameContent.IsEnabled = _item.IsEnabled;
			DockFloatingFrameContent.Opacity = _item.IsEnabled ? 1 : DockSlot.DisabledOpacity;
		}

		/// <summary>The part of the title row that drags the window (handed to Window.SetTitleBar).</summary>
		internal UIElement DragArea => DockFloatingFrameDragArea;

		/// <summary>The accent color as this window shows it now.</summary>
		internal Windows.UI.Color? AccentColor => (DockFloatingFrameRoot.Tag as SolidColorBrush)?.Color;

		/// <summary>Keeps the title row's right end clear of the system caption buttons.</summary>
		internal void SetCaptionInset(double logicalWidth) =>
			DockFloatingFrameCaptionColumn.Width = new GridLength(Math.Max(0, logicalWidth));

		private void OnDockClick(object sender, RoutedEventArgs e)
		{
			DockTrace.Write("dock button: click begins");
			_item.Dock();
			DockTrace.Write("dock button: click ends");
		}
	}
}
