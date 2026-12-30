using System.Diagnostics;
using System.Text.Json;

namespace DragDock.Sample
{
	/// <summary>What the app keeps between sessions. DragDock gives its parts as plain data, and the app decides where they go: here, one
	/// JSON file.</summary>
	public sealed record SampleState
	{
		/// <summary>What is on screen: <see cref="DockLayout.Save"/>.</summary>
		public DockLayoutState? Layout { get; init; }

		/// <summary>The work mode on screen, and how the others were left: <see cref="DockLayoutSet"/>.</summary>
		public string? Mode { get; init; }

		public Dictionary<string, DockLayoutState>? Modes { get; init; }

		/// <summary>The user's own layouts: <see cref="DockNamedLayouts.ToState"/>.</summary>
		public DockNamedLayoutsState? NamedLayouts { get; init; }

		/// <summary>The documents that were open. DragDock knows where each was, but not what it is.</summary>
		public List<string>? OpenDocuments { get; init; }

		private static string FilePath => Path.Combine(
			Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DragDock.Sample", "layout.json");

		/// <summary>What was saved, or an empty one: a file that is missing or damaged never stops the app.</summary>
		public static SampleState Load()
		{
			try
			{
				if (File.Exists(FilePath)) return JsonSerializer.Deserialize<SampleState>(File.ReadAllText(FilePath)) ?? new();
			}
			catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
			{
				Trace.WriteLine($"The saved layout could not be read: {e.Message}");
			}
			return new();
		}

		public void Save()
		{
			try
			{
				Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
				File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
			}
			catch (Exception e) when (e is IOException or UnauthorizedAccessException)
			{
				Trace.WriteLine($"The layout could not be saved: {e.Message}");
			}
		}
	}
}
