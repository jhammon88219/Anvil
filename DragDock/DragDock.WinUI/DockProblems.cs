using System.Diagnostics;

namespace DragDock.WinUI
{
	/// <summary>Tells the app's developer about a mistake in setting DragDock up: a line in the debugger's output, once each. Never an
	/// exception, as the rest of the app works, and a layout saved by another version of the app can cause one too.</summary>
	internal static class DockProblems
	{
		private static readonly HashSet<string> s_told = new(StringComparer.Ordinal);

		/// <summary>What the section shows in place of the view it has no template for.</summary>
		public static string NoTemplate(DockItem item) =>
			$"No DataTemplate named \"{DockTemplates.Prefix}{item.View}\" for the section \"{item.Title}\". Add it to the resources in App.xaml, or to a file merged there.";

		public static string NoPlace(DockItem item) =>
			$"The section \"{item.Id}\" has no place in the layout, so it does not show. Add it to DockTree.SetDefault's arrangement, or call Dock or Float.";

		public static void Tell(string problem)
		{
			// Trace, not Debug: that would be left out of a release build of this library, which is the one apps get.
			if (s_told.Add(problem)) Trace.WriteLine("DragDock: " + problem);
		}
	}
}
