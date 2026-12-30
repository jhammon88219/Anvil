namespace DragDock.Sample
{
	/// <summary>The Layouts menu's rows and words. <see cref="DockNamedLayouts"/> does the work.</summary>
	public sealed class LayoutsViewModel : Observable
	{
		private readonly DockNamedLayouts _layouts;
		private readonly DockLayoutSet _modes;

		public LayoutsViewModel(DockNamedLayouts layouts, DockLayoutSet modes)
		{
			_layouts = layouts;
			_modes = modes;
			_layouts.Changed += (_, _) => Tell("");
		}

		public IReadOnlyList<LayoutRow> Rows => _layouts.All.Select((l, i) => new LayoutRow(l, l == _layouts.Current, i < 9 ? $"Ctrl+Alt+{i + 1}" : "")).ToList();

		public string CurrentName => _layouts.Current.Name;

		/// <summary>There is something to save or to go back from. Never while changes are saved as they are made.</summary>
		public bool HasChanges => _layouts.HasChanges;

		public bool CanDelete => !_layouts.Current.IsDefault;

		public bool IsAutoSaved { get => _layouts.IsAutoSaved; set => _layouts.IsAutoSaved = value; }

		public bool IsTaken(string name) => _layouts.Find(name) is not null;

		public void Pick(LayoutRow row) => _layouts.Pick(row.Layout);

		public void Save() => _layouts.Save();

		public void SaveAs(string name) => _layouts.SaveAs(name);

		public void GoBack() => _layouts.GoBack();

		public void Delete() => _layouts.Delete(_layouts.Current);

		/// <summary>Puts the sections of the work mode on screen back to where they were the first time.</summary>
		public void Reset() => _modes.Reset();
	}

	/// <summary>One layout in the menu.</summary>
	public sealed record LayoutRow(DockNamedLayout Layout, bool IsCurrent, string Shortcut)
	{
		public string Name => Layout.Name;

		public double TickOpacity => IsCurrent ? 1 : 0;
	}
}
