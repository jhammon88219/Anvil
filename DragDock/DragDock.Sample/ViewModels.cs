using System.Collections.ObjectModel;
using System.ComponentModel;

namespace DragDock.Sample
{
	// What the sections show. A view is made anew each time its section moves between the window and a floating one, so anything that has
	// to last, such as text being typed, is here.

	/// <summary>The files there are to open.</summary>
	public sealed class FilesViewModel(Action<string> open)
	{
		public IReadOnlyList<string> Names { get; } = Enumerable.Range(1, 16).Select(i => $"Chapter {i}").ToList();

		public void Open(string name) => open(name);
	}

	/// <summary>One open document.</summary>
	public sealed class DocumentViewModel(string name) : Observable
	{
		private string _text = $"This is {name}.\n\nHide its section to close it.";

		public string Text { get => _text; set => Set(ref _text, value); }
	}

	/// <summary>A box to type in.</summary>
	public sealed class NotesViewModel : Observable
	{
		private string _text = "";

		public string Text { get => _text; set => Set(ref _text, value); }
	}

	/// <summary>What has happened, newest first.</summary>
	public sealed class OutputViewModel
	{
		private const int Most = 200;

		public ObservableCollection<string> Lines { get; } = [];

		public void Add(string line)
		{
			Lines.Insert(0, $"{DateTime.Now:T}  {line}");
			if (Lines.Count > Most) Lines.RemoveAt(Most);
		}
	}

	/// <summary>About the section in use (<see cref="DockLayout.InUse"/>). It keeps saying the last one while its own is in use.</summary>
	public sealed class DetailsViewModel : Observable
	{
		private readonly DockLayout _layout;
		private DockItem? _item;

		public DetailsViewModel(DockLayout layout)
		{
			_layout = layout;
			layout.InUseChanged += (_, _) => Follow();
		}

		public string Title => _item?.Title ?? "Click in a section";

		public string Id => _item?.Id ?? "";

		public string State => _item?.State.ToString() ?? "";

		private void Follow()
		{
			if (_layout.InUse is not { } item || ReferenceEquals(item.ViewModel, this)) return;
			if (_item is not null) _item.PropertyChanged -= OnItemChanged;
			_item = item;
			_item.PropertyChanged += OnItemChanged;
			Tell("");
		}

		private void OnItemChanged(object? sender, PropertyChangedEventArgs e) => Tell("");
	}

	/// <summary>What the tools do.</summary>
	public sealed class ToolsViewModel(Workspace workspace)
	{
		public void SwitchMode() => workspace.SwitchMode(workspace.IsWriting ? Workspace.Review : Workspace.Write);

		public void SwitchPage() => workspace.Page.IsVisible = !workspace.Page.IsVisible;

		public void FloatOrDock()
		{
			var item = workspace.IsWriting ? workspace.Notes : workspace.Details;
			if (item.IsFloating) item.Dock();
			else item.Float();
		}
	}
}
