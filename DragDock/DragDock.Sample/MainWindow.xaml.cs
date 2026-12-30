using DragDock.Sample.Dialogs;
using DragDock.WinUI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DragDock.Sample
{
	/// <summary>The main window (see the XAML header). The sections and layouts are <see cref="Sample.Workspace"/>'s.</summary>
	public sealed partial class MainWindow : Window
	{
		private readonly DockFloatingWindows _floating = new();

		// A window shows one dialog at a time; a second one throws.
		private bool _isAsking;

		public MainWindow()
		{
			Workspace = new Workspace(); // first: the XAML binds to it
			InitializeComponent();
			AppWindow.Resize(new(1400, 900));
			AppWindow.TitleBar.PreferredTheme = TitleBarTheme.UseDefaultAppMode; // light or dark, as Windows is

			Closed += (_, _) => Workspace.Save();
			_floating.Attach(this, Workspace.Layout, Sections);
			_floating.LayoutKeyPressed += OnLayoutKeyPressed;
		}

		public Workspace Workspace { get; }

		// The sections lie over the page while it is the background, so its text keeps to the room they leave. As a section, the page has all
		// of its own room.
		private void OnSectionsArranged(object? sender, EventArgs e) => Page.KeepTo(Sections.IsBackgroundASection ? null : Sections.BackgroundBounds);

		// -- LIGHT AND DARK --

		private void OnThemeClick(object sender, RoutedEventArgs e) =>
			Root.RequestedTheme = Root.ActualTheme == ElementTheme.Dark ? ElementTheme.Light : ElementTheme.Dark;

		// Floating windows and the title bar do not follow by themselves.
		private void OnThemeChanged(FrameworkElement sender, object args)
		{
			_floating.ApplyOwnerTheme();
			AppWindow.TitleBar.PreferredTheme = Root.ActualTheme == ElementTheme.Dark ? TitleBarTheme.Dark : TitleBarTheme.Light;
		}

		// -- WORK MODES --

		private void OnWriteClick(object sender, RoutedEventArgs e) => Workspace.SwitchMode(Workspace.Write);

		private void OnReviewClick(object sender, RoutedEventArgs e) => Workspace.SwitchMode(Workspace.Review);

		// -- NAMED LAYOUTS: what the menu and the keys start, and what is asked first --

		private void OnLayoutsMenuActed(object? sender, EventArgs e) => LayoutsFlyout.Hide();

		private void OnLayoutKeyPressed(object? sender, int number)
		{
			if (Workspace.Layouts.Rows.ElementAtOrDefault(number - 1) is { } row) OnLayoutPickRequested(sender, row);
		}

		private async void OnLayoutPickRequested(object? sender, LayoutRow row) => await AskingAsync(async () =>
		{
			var layouts = Workspace.Layouts;
			if (row.IsCurrent) return;
			if (layouts.HasChanges)
			{
				var answer = await AskDialog.AskAsync(Root, $"Save \u201C{layouts.CurrentName}\u201D?", "You moved sections since you last saved it.", "Save", "Don't save");
				if (answer == ContentDialogResult.None) return;
				if (answer == ContentDialogResult.Primary) layouts.Save();
			}
			layouts.Pick(row);
		});

		private async void OnLayoutSaveAsRequested(object? sender, EventArgs e) => await AskingAsync(async () =>
		{
			if (await SaveLayoutDialog.AskAsync(Root, Workspace.Layouts.IsTaken) is { } name) Workspace.Layouts.SaveAs(name);
		});

		private async void OnLayoutResetRequested(object? sender, EventArgs e) => await AskingAsync(async () =>
		{
			var answer = await AskDialog.AskAsync(Root, $"Reset \u201C{Workspace.Layouts.CurrentName}\u201D?",
				"Every section of this work mode goes back to its first place.", "Reset");
			if (answer == ContentDialogResult.Primary) Workspace.Layouts.Reset();
		});

		private async void OnLayoutDeleteRequested(object? sender, EventArgs e) => await AskingAsync(async () =>
		{
			var answer = await AskDialog.AskAsync(Root, $"Delete \u201C{Workspace.Layouts.CurrentName}\u201D?", "This can't be undone.", "Delete");
			if (answer == ContentDialogResult.Primary) Workspace.Layouts.Delete();
		});

		private async Task AskingAsync(Func<Task> ask)
		{
			if (_isAsking) return;
			_isAsking = true;
			try { await ask(); }
			finally { _isAsking = false; }
		}
	}
}
