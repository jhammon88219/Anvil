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
		private DockItem? _titled;

		internal DockFloatingFrame(DockHost host)
		{
			Host = host;
			InitializeComponent();
		}

		/// <summary>The place in the main window its items dock in, for what the app set there. Null once the window has closed.</summary>
		internal DockHost? Host { get; private set; }

		/// <summary>The place its own sections are in.</summary>
		internal DockHost Sections => DockFloatingFrameHost;

		/// <summary>What the window holds, for its title and taskbar name.</summary>
		internal string FullTitle { get; private set; } = "";

		/// <summary>Shows a window's items where its tree has them.</summary>
		/// <param name="tree">The window's tree.</param>
		/// <param name="all">All that shows in it.</param>
		internal void Show(DockTree tree, DockGroup all)
		{
			_front = all.Front;
			DockFloatingFrameHost.ShowTree(all.Front.Layout, tree);

			// Several places: each has its own title below.
			var titled = all.Arrangement is null ? all.Front : null;
			var group = all.Items.All(i => i.Group == all.Front.Group) ? all.Front.Group : "";
			DockFloatingFrameTitle.Group = titled?.Group ?? "";
			DockFloatingFrameTitle.Title = titled?.Title ?? group;
			FullTitle = titled is null ? string.Join(", ", all.Items.Select(i => i.Title)) : $"{titled.Group} {titled.Title}".Trim();

			if (ReferenceEquals(titled, _titled)) return;
			DockFloatingFrameStyleSwitch.Item = _titled = titled;
			// Nothing at all without a template: a ContentControl would write the view model's type name.
			var buttons = titled is null ? null : DockTemplates.ForTitleButtons(titled);
			DockFloatingFrameTitleButtons.Content = null;
			DockFloatingFrameTitleButtons.ContentTemplate = buttons;
			if (buttons is not null) DockFloatingFrameTitleButtons.Content = titled!.ViewModel;
		}

		/// <summary>The window has closed: lets go of the layout, which lives on, of the items, which may be removed, and of the main window's
		/// host, which may close.</summary>
		internal void Detach()
		{
			Bindings.StopTracking();
			Host = null;
			DockFloatingFrameHost.LetGo();
			DockFloatingFrameStyleSwitch.Item = _front = _titled = null;
			DockFloatingFrameStyleSwitch.Words = null;
			DockFloatingFrameMenu.Group = null;
			DockFloatingFrameTitleButtons.Content = null;
			DockFloatingFrameTitleButtons.ContentTemplate = null;
		}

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
			if (All is not { } all) return;
			DockFloatingFrameMenu.Group = all;
			DockFloatingFrameMenu.ShowAt(DockFloatingFrameRoot, at);
		}

		/// <summary>Opens the menu of a section's title in it, for the keyboard.</summary>
		internal void ShowMenuOf(DockItem item)
		{
			if (!DockFloatingFrameHost.ShowMenuOf(item)) ShowMenu(new Point(DockFloatingFrameTitle.Margin.Left, DockFloatingFrameTitleBar.ActualHeight));
		}

		/// <summary>Puts the keyboard in a section's view, or on the window's own button if nothing there takes it.</summary>
		internal void Focus(DockItem item)
		{
			if (!DockFloatingFrameHost.Focus(item)) DockFloatingFrameDockButton.Focus(FocusState.Programmatic);
		}

		private DockGroup? All => _front?.Layout is { } layout && layout.Floats.Of(_front.Id) is { } window ? layout.AllIn(window) : null;

		private void OnTitleBarSizeChanged(object sender, SizeChangedEventArgs e) =>
			DockFloatingFrameStyleSwitch.HasRoom = e.NewSize.Width >= DockStyleSwitch.LeastSectionWidth;

		private void OnDockClick(object sender, RoutedEventArgs e)
		{
			if (All is { } all) all.Front.Layout.DockBack(all);
		}
	}
}
