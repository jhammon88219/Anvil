using Microsoft.UI.Xaml;

namespace DragDock.WinUI
{
	/// <summary>
	/// Finds the app's DataTemplate for a dock item. The app declares them in its Application.Resources (directly or in a
	/// merged dictionary), keyed by the item's id, or by the view name
	/// it was added with (<see cref="DockItem.View"/>), which several items can share:
	/// <list type="bullet">
	/// <item><c>DockItem&lt;id&gt;</c>: the item's view, used while it is docked and, when there is no floating one, in its floating
	/// window too. It paints no background: the host's surface is behind it.</item>
	/// <item><c>DockItemFloating&lt;id&gt;</c> (optional): the view used in the floating window, for an item that needs another one there,
	/// or room of its own around it. For the same room around all of them, set <see cref="DockHost.FloatingPadding"/>.</item>
	/// <item><c>DockItemTitleButtons&lt;id&gt;</c> (optional): buttons of the item's own for its floating window's title row,
	/// left of the Dock button. Make each 46 by 32, a caption button's size.</item>
	/// <item><c>DockItemDockedButtons&lt;id&gt;</c> (optional): the same for its title row while docked, left of the Float button. That
	/// row is 24 tall.</item>
	/// </list>
	/// </summary>
	/// <remarks>
	/// Important: APPLICATION resources, never a page's or a window's: a floating window is its own XAML tree and cannot see
	/// the main window's resources. Each use applies the template afresh, so the docked place and the window each get their own new view
	/// bound to the same view model; a view is never moved from one window to another.
	/// </remarks>
	public static class DockTemplates
	{
		/// <summary>The key prefix of an item's view.</summary>
		public const string Prefix = "DockItem";

		/// <summary>The key prefix of an item's floating view.</summary>
		public const string FloatingPrefix = "DockItemFloating";

		/// <summary>The key prefix of an item's own buttons in its floating window's title row.</summary>
		public const string TitleButtonsPrefix = "DockItemTitleButtons";

		/// <summary>The key prefix of an item's own buttons in its title row while docked.</summary>
		public const string DockedButtonsPrefix = "DockItemDockedButtons";

		/// <summary>The item's buttons for its title row while docked, or null if it has none.</summary>
		public static DataTemplate? ForDockedButtons(DockItem item) => Find(DockedButtonsPrefix + item.View);

		/// <summary>The item's floating title row buttons, or null if it has none.</summary>
		public static DataTemplate? ForTitleButtons(DockItem item) => Find(TitleButtonsPrefix + item.View);

		/// <summary>The item's view template, or null if the app declared none.</summary>
		public static DataTemplate? ForSlot(DockItem item) => Find(Prefix + item.View);

		/// <summary>The item's floating view template, falling back to its ordinary one.</summary>
		public static DataTemplate? ForFloating(DockItem item) => Find(FloatingPrefix + item.View) ?? ForSlot(item);

		/// <summary>The app declared a floating view for the item.</summary>
		internal static bool HasFloating(DockItem item) => Find(FloatingPrefix + item.View) is not null;

		private static DataTemplate? Find(string key) =>
			Application.Current?.Resources is { } resources ? Lookup(resources, key) as DataTemplate : null;

		// A dictionary's own keys, then its merged dictionaries', last merged first (XAML's own lookup order).
		private static object? Lookup(ResourceDictionary dictionary, string key)
		{
			if (dictionary.TryGetValue(key, out var value)) return value;
			for (int i = dictionary.MergedDictionaries.Count - 1; i >= 0; i--)
			{
				if (Lookup(dictionary.MergedDictionaries[i], key) is { } found) return found;
			}
			return null;
		}
	}
}
