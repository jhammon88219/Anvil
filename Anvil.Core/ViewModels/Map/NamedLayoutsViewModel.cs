using System;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using DragDock;

namespace Anvil.ViewModels
{
	/// <summary>
	/// The Layouts menu, the Manage layouts dialog and the unsaved corners (canvas row 11; 11A, the user's pick, 2026-12-28): one
	/// name covers every mode combo. DragDock's <see cref="DockNamedLayouts"/> does the work; this says it in the words and flags
	/// the views show. Asking before something is lost is the window's (MainWindow.Layouts.cs).
	/// </summary>
	public sealed class NamedLayoutsViewModel : ObservableObject
	{
		private readonly DockNamedLayouts _layouts;

		public NamedLayoutsViewModel(DockNamedLayouts layouts)
		{
			_layouts = layouts;
			_layouts.Changed += (_, _) => Refresh();
			Refresh();
		}

		/// <summary>Every layout, in the user's order. A row stays the same object for as long as its layout is there.</summary>
		public ObservableCollection<NamedLayoutRow> Rows { get; } = new();

		/// <summary>The name of the one on screen.</summary>
		public string CurrentName => _layouts.Current.Name;

		/// <summary>There is something to save or to go back from: the corners show, and Save and Go back to saved work.</summary>
		public bool HasChanges => _layouts.HasChanges;

		/// <summary>The menu's Save line, with the name in it.</summary>
		public string SaveText => $"Save \u201C{CurrentName}\u201D";

		/// <summary>Auto-save changes. On until the user turns it off.</summary>
		public bool IsAutoSaved { get => _layouts.IsAutoSaved; set => _layouts.IsAutoSaved = value; }

		/// <summary>The row a shortcut's number stands for, 1 the first; null if there are fewer.</summary>
		public NamedLayoutRow? Numbered(int number) => Rows.ElementAtOrDefault(number - 1);

		/// <summary>Whether a layout has this name already, whatever its capitals.</summary>
		public bool IsTaken(string name) => _layouts.Find(name) is not null;

		public void Pick(NamedLayoutRow row) => _layouts.Pick(row.Layout);

		public void Save() => _layouts.Save();

		public void SaveAs(string name) => _layouts.SaveAs(name);

		public void GoBack() => _layouts.GoBack();

		public void MoveUp(NamedLayoutRow row) => _layouts.Move(row.Layout, up: true);

		public void MoveDown(NamedLayoutRow row) => _layouts.Move(row.Layout, up: false);

		/// <summary>Gives the row's layout the name typed in it.</summary>
		public void Rename(NamedLayoutRow row)
		{
			if (_layouts.Rename(row.Layout, row.NewName)) { row.IsRenaming = false; }
		}

		public void Delete(NamedLayoutRow row) => _layouts.Delete(row.Layout);

		private void Refresh()
		{
			foreach (var gone in Rows.Where(r => !_layouts.All.Contains(r.Layout)).ToList()) { Rows.Remove(gone); }
			for (var i = 0; i < _layouts.All.Count; i++)
			{
				var layout = _layouts.All[i];
				var at = Rows.ToList().FindIndex(r => r.Layout == layout);
				if (at < 0) { Rows.Insert(i, new NamedLayoutRow(_layouts, layout)); }
				else if (at != i) { Rows.Move(at, i); }
			}
			foreach (var row in Rows) { row.Refresh(); }
			OnPropertyChanged(string.Empty); // all of them: this happens on a click, not while something is dragged
		}
	}

	/// <summary>One named layout, as a row of the menu and of the Manage layouts dialog.</summary>
	public sealed class NamedLayoutRow : ObservableObject
	{
		private readonly DockNamedLayouts _layouts;
		private bool _isRenaming;
		private bool _isDeleting;
		private string _newName = "";

		internal NamedLayoutRow(DockNamedLayouts layouts, DockNamedLayout layout)
		{
			_layouts = layouts;
			Layout = layout;
		}

		internal DockNamedLayout Layout { get; }

		public string Name => Layout.Name;

		/// <summary>The one on screen: ticked.</summary>
		public bool IsCurrent => _layouts.Current == Layout;

		/// <summary>It has changes that are not saved.</summary>
		public bool IsChanged => IsCurrent && _layouts.HasChanges;

		/// <summary>The first nine have one; empty for the rest.</summary>
		public string Shortcut => Index < 9 ? $"Ctrl+Alt+{Index + 1}" : "";

		/// <summary>It can be renamed and deleted: all but Default.</summary>
		public bool CanEdit => !Layout.IsDefault;

		public bool CanMoveUp => Index > 0;

		public bool CanMoveDown => Index < _layouts.All.Count - 1;

		private int Index => _layouts.All.ToList().IndexOf(Layout);

		// -- WHAT THE ROW OF THE DIALOG SHOWS: its name and buttons, the name being typed, or the question before deleting. --

		/// <summary>The row holds a box to type the new name in.</summary>
		public bool IsRenaming
		{
			get => _isRenaming;
			set
			{
				if (value) { NewName = Name; IsDeleting = false; }
				if (SetProperty(ref _isRenaming, value)) { OnPropertyChanged(nameof(IsAtRest)); }
			}
		}

		/// <summary>The row asks whether to delete it.</summary>
		public bool IsDeleting
		{
			get => _isDeleting;
			set
			{
				if (value) { IsRenaming = false; }
				if (SetProperty(ref _isDeleting, value)) { OnPropertyChanged(nameof(IsAtRest)); }
			}
		}

		public bool IsAtRest => !IsRenaming && !IsDeleting;

		/// <summary>The name being typed.</summary>
		public string NewName
		{
			get => _newName;
			set { if (SetProperty(ref _newName, value ?? "")) { OnPropertyChanged(nameof(CanRename)); } }
		}

		public bool CanRename => _layouts.CanRename(Layout, NewName);

		public string DeleteQuestion => $"Delete \u201C{Name}\u201D?";

		internal void Refresh() => OnPropertyChanged(string.Empty);
	}
}
