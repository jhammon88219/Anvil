// ===== THE LAYOUTS MENU AND ITS KEYS (canvas row 11, 2026-12-28) =====
//
// What the menu (Composites/LayoutsMenu) and Ctrl+Alt+1 to 9 start, with the questions that come first: changes that would be lost,
// a new layout's name, a reset. The layouts themselves are ViewModel.NamedLayouts. The keys are heard by DragDock, in the floating
// windows too.
using System;
using System.Threading.Tasks;
using Anvil.Dialogs;
using Anvil.ViewModels;

namespace Anvil.Controls.Windows
{
	public sealed partial class MainWindow
	{
		// A window shows one dialog at a time; a second one throws.
		private bool _isAskingAboutLayouts;

		private void InitLayouts() => _dockWindows.LayoutKeyPressed += OnLayoutKeyPressed;

		private void OnLayoutsMenuActed(object? sender, EventArgs e) => LayoutsFlyout.Hide();

		private void OnLayoutKeyPressed(object? sender, int number)
		{
			// The menu is off while a loop loads, and so are its keys.
			if (ViewModel.Radar.AreControlsLocked || ViewModel.NamedLayouts.Numbered(number) is not { } row) return;
			OnLayoutPickRequested(sender, row);
		}

		private async void OnLayoutPickRequested(object? sender, NamedLayoutRow row) => await AskingAsync(async () =>
		{
			var layouts = ViewModel.NamedLayouts;
			if (row.IsCurrent) return;
			if (layouts.HasChanges)
			{
				var save = await UnsavedLayoutDialog.AskAsync(TopChrome, layouts.CurrentName);
				if (save is null) return;
				if (save.Value) layouts.Save();
			}
			layouts.Pick(row);
		});

		private async void OnLayoutSaveAsRequested(object? sender, EventArgs e) => await AskingAsync(async () =>
		{
			if (await SaveLayoutDialog.AskAsync(TopChrome, ViewModel.NamedLayouts.IsTaken) is { } name) ViewModel.NamedLayouts.SaveAs(name);
		});

		private async void OnLayoutsManageRequested(object? sender, EventArgs e) =>
			await AskingAsync(() => ManageLayoutsDialog.ShowAsync(TopChrome, ViewModel.NamedLayouts));

		private async void OnLayoutResetRequested(object? sender, EventArgs e) => await AskingAsync(async () =>
		{
			if (await ConfirmResetDialog.ConfirmAsync(TopChrome, $"Reset \u201C{ViewModel.NamedLayouts.CurrentName}\u201D?",
				$"In {ViewModel.TemporalLayoutName}, every section docks again in its first place, at its normal size. Your layers, your other modes and your other layouts stay as they are."))
			{
				ViewModel.ResetTemporalLayout();
			}
		});

		private async Task AskingAsync(Func<Task> ask)
		{
			if (_isAskingAboutLayouts) return;
			_isAskingAboutLayouts = true;
			try { await ask(); }
			finally { _isAskingAboutLayouts = false; }
		}
	}
}
