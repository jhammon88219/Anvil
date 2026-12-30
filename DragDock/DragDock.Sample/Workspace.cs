using DragDock.WinUI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace DragDock.Sample
{
	/// <summary>
	/// The app's sections and layouts: all there is to setting DragDock up, apart from the DockHost in MainWindow.xaml and the views in
	/// SectionTemplates.xaml.
	/// </summary>
	/// <remarks>
	/// TWO WORK MODES, Write and Review, each with sections of its own and an arrangement of its own (<see cref="DockLayoutSet"/>). The user's
	/// named layouts cover both (<see cref="DockNamedLayouts"/>). Open documents belong to neither: they stay where they are.
	/// </remarks>
	public sealed class Workspace : Observable
	{
		public const string Write = "write";
		public const string Review = "review";

		private const string DocumentPrefix = "document-";

		private readonly DockLayoutSet _modes;
		private readonly DispatcherQueue _queue = DispatcherQueue.GetForCurrentThread();
		private readonly DispatcherQueueTimer _saveSoon;

		public Workspace()
		{
			var saved = SampleState.Load();

			// 1. The sections. The id is what each is saved under, and names its view.
			Files = Layout.Add("files", "Files", new FilesViewModel(Open));
			Notes = Layout.Add("notes", "Notes", new NotesViewModel());
			Details = Layout.Add("details", "Details", new DetailsViewModel(Layout));
			Output = Layout.Add("output", "Output", Log);
			Tools = Layout.Add("tools", "Tools", new ToolsViewModel(this));
			// The app's own background, which the user can make a section.
			Page = Layout.AddBackground("page", "Page", null);
			// This one can get as thin as a toolbar: 40 px. From 96 px high and 110 px wide it has a title like the others.
			Tools.Compact = new DockCompact(Thickness: 40, TitleFromHeight: 96, TitleFromWidth: 110, ViewWidth: 420, ViewHeight: 60);
			// Where a line takes hold while it is dragged. Every size in between works too.
			Layout.Snaps = new DockSnaps { Widths = new[] { DockSize.Px(240), DockSize.Part(0.25) }, Heights = new[] { DockSize.Part(0.25), DockSize.Part(0.5) } };

			// 2. Where they are the first time, and after a reset. The numbers are shares of the room. Tools starts as thin as it gets.
			Layout.Tree.SetDefault(DockNodeState.Row(
				DockNodeState.Tabs(1, "files"),
				DockNodeState.Column(3,
					DockNodeState.Tabs(0.03, "tools") with { IsSmall = true },
					DockNodeState.Background(0.7, "page"),
					DockNodeState.Tabs(0.23, "output")),
				DockNodeState.Tabs(1, "notes", "details")));

			// 3. What was saved: the documents first, so that they are there to be put back.
			foreach (var name in saved.OpenDocuments ?? []) AddDocument(name);
			Layout.Load(saved.Layout);
			_modes = new DockLayoutSet(Layout, SectionsOf);
			_modes.Load(saved.Mode, saved.Modes);
			Named = new DockNamedLayouts(Layout, _modes, "Default");
			Named.Load(saved.NamedLayouts);
			Layouts = new LayoutsViewModel(Named, _modes);

			// 4. Saving. It is asked for at every step of a drag, so the file is written once that has stopped for a moment.
			_saveSoon = _queue.CreateTimer();
			_saveSoon.Interval = TimeSpan.FromMilliseconds(500);
			_saveSoon.IsRepeating = false;
			_saveSoon.Tick += (_, _) => Save();
			Layout.SaveNeeded += (_, _) => _saveSoon.Start();
			Named.Changed += (_, _) => _saveSoon.Start();

			Layout.Changed += (_, item) => Log.Add($"{item.Title}: {item.State}");
			Named.Changed += (_, _) => Log.Add($"Layout \u201C{Named.Current.Name}\u201D{(Named.HasChanges ? ", with changes that are not saved" : "")}");

			SwitchMode(_modes.CurrentKey is Write or Review ? _modes.CurrentKey : Write);
		}

		public DockLayout Layout { get; } = new();

		public DockItem Files { get; }

		public DockItem Notes { get; }

		public DockItem Details { get; }

		public DockItem Output { get; }

		public DockItem Tools { get; }

		public DockItem Page { get; }

		public DockNamedLayouts Named { get; }

		public LayoutsViewModel Layouts { get; }

		public OutputViewModel Log { get; } = new();

		// -- WORK MODES --

		public string Mode { get; private set; } = "";

		public bool IsWriting => Mode == Write;

		public bool IsReviewing => Mode == Review;

		private static IEnumerable<string> SectionsOf(string mode) =>
			mode == Write ? new[] { "files", "tools", "page", "notes" } : new[] { "files", "tools", "page", "details", "output" };

		/// <summary>Puts the other mode's sections away and brings this one's, where they were last.</summary>
		public void SwitchMode(string mode)
		{
			if (mode == Mode) return;
			// What goes, goes before the layout changes, and what comes, comes after, so none is seen in the other mode's place.
			if (mode == Write) Details.IsAvailable = Output.IsAvailable = false;
			else Notes.IsAvailable = false;
			_modes.Switch(mode);
			if (mode == Write) Notes.IsAvailable = true;
			else Details.IsAvailable = Output.IsAvailable = true;
			Mode = mode;
			Tell("");
			_saveSoon.Start();
		}

		// -- DOCUMENTS: sections that come and go while the app runs --

		/// <summary>Opens a document as a section, or goes to it if it is open.</summary>
		public void Open(string name)
		{
			if (Layout.Find(DocumentPrefix + name) is { } open)
			{
				Layout.Open(open);
				return;
			}
			var other = Layout.Items.FirstOrDefault(i => i.ViewModel is DocumentViewModel && i.IsDocked);
			var item = AddDocument(name);
			// A new section has no place until it is given one: with another document, else beside the page or, if that is a section, as a
			// tab with it.
			if (other is not null) Layout.Dock(item, DockTarget.Item(other.Id, DockSide.Center));
			else if (Page.IsVisible) Layout.PutInCenter(item);
			else Layout.Dock(item, DockTarget.Background(DockSide.Right));
			Layout.Open(item);
			Log.Add($"{name} opened");
		}

		private DockItem AddDocument(string name)
		{
			var id = DocumentPrefix + name;
			// Its view: the same template for every document, under each one's own name. It stays there when the document closes, for the next time.
			var resources = Application.Current.Resources;
			var view = DockTemplates.Prefix + id;
			if (!resources.ContainsKey(view)) resources.Add(view, resources["DocumentTemplate"]);

			var item = Layout.Add(id, name, new DocumentViewModel(name), "Document");
			// Hiding a document closes it. A moment later, when DragDock is done with hiding it.
			item.StateChanged += (_, _) =>
			{
				if (!item.IsVisible) _queue.TryEnqueue(() => Close(item));
			};
			return item;
		}

		private void Close(DockItem document)
		{
			if (document.State != DockItemState.Hidden || !Layout.Remove(document, forget: true)) return;
			Log.Add($"{document.Title} closed");
		}

		// -- SAVING --

		public void Save()
		{
			_saveSoon.Stop();
			new SampleState
			{
				Layout = Layout.Save(),
				Mode = _modes.CurrentKey,
				Modes = new(_modes.Remembered),
				NamedLayouts = Named.ToState(),
				OpenDocuments = Layout.Items.Where(i => i.ViewModel is DocumentViewModel && i.State != DockItemState.Hidden).Select(i => i.Title).ToList(),
			}.Save();
		}
	}
}
