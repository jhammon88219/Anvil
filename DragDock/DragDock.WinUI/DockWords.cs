using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace DragDock.WinUI
{
	/// <summary>
	/// Every word DragDock itself puts on screen, in English until the app sets its own: another language, or a name of its own for a
	/// thing. Set on the app's host (<see cref="DockHost.Words"/>); the floating windows, the menus and the list use the same ones.
	/// </summary>
	/// <remarks>
	/// <para>
	/// In XAML, only the ones to change:
	/// <code>
	/// &lt;dd:DockHost.Words&gt;
	///     &lt;dd:DockWords MakeBackground="Make the map the background"/&gt;
	/// &lt;/dd:DockHost.Words&gt;
	/// </code>
	/// </para>
	/// <para>
	/// At any time: what is on screen changes with it. An app with .resw files sets them from there in code.
	/// </para>
	/// <para>
	/// THE ONES WITH {0} have something put in its place. In XAML such a text that BEGINS with it is written with {} before it, as XAML
	/// asks. Leaving {0} out is fine.
	/// </para>
	/// </remarks>
	public sealed partial class DockWords : INotifyPropertyChanged
	{
		/// <inheritdoc/>
		public event PropertyChangedEventHandler? PropertyChanged;

		// -- THE BUTTONS. What a screen reader says too, unless there is another for that --

		/// <summary>The button that floats a section.</summary>
		public string FloatButton { get; set => Set(ref field, value); } = "Float in its own window";

		/// <summary>The button that docks what floats.</summary>
		public string DockButton { get; set => Set(ref field, value); } = "Dock back in place";

		/// <summary>The tooltip of the button that hides a section: the app can say where to bring it back. A screen reader says
		/// <see cref="Hide"/>.</summary>
		public string HideButton { get; set => Set(ref field, value); } = "Hide";

		/// <summary>The switch that keeps a section's style at every size (<see cref="DockItem.IsStyleFrozen"/>), and its line in the menu.</summary>
		public string FreezeStyle { get; set => Set(ref field, value); } = "Freeze Layout Style";

		/// <summary>The second line of its tooltip.</summary>
		public string FreezeStyleHint { get; set => Set(ref field, value); } = "Keep this style in more sizes";

		/// <summary>Its tooltip while it is on.</summary>
		public string UnfreezeStyle { get; set => Set(ref field, value); } = "Unfreeze Layout Style";

		/// <summary>The second line of its tooltip while it is on.</summary>
		public string UnfreezeStyleHint { get; set => Set(ref field, value); } = "Let the style change with size";

		/// <summary>The button that lists the tabs there is no room for.</summary>
		public string MoreTabs { get; set => Set(ref field, value); } = "More tabs";

		// -- THE MENU of a title or a tab --

		/// <summary>In the menu: float it.</summary>
		public string Float { get; set => Set(ref field, value); } = "Float";

		/// <summary>In the menu: dock it.</summary>
		public string Dock { get; set => Set(ref field, value); } = "Dock";

		/// <summary>In the menu: hide it.</summary>
		public string Hide { get; set => Set(ref field, value); } = "Hide";

		/// <summary>In the menu, beside <see cref="Float"/> and <see cref="Dock"/>: what does the same with the mouse.</summary>
		public string FloatKeys { get; set => Set(ref field, value); } = "Ctrl+double-click";

		/// <summary>In the menu, beside <see cref="Hide"/>: the keys that do the same. Only what they are called.</summary>
		public string HideKeys { get; set => Set(ref field, value); } = "Shift+Esc";

		// -- THE APP'S BACKGROUND AS A SECTION (DockLayout.AddBackground) --

		/// <summary>In the menu and on a button: the section is the app's background again.</summary>
		public string MakeBackground { get; set => Set(ref field, value); } = "Make it the background";

		/// <summary>In the menu: the background's section goes back to the center.</summary>
		public string PutInCenter { get; set => Set(ref field, value); } = "Put back in the middle";

		/// <summary>What <see cref="DockHost.BackgroundKey"/>'s keys are called. {0} = the key itself.</summary>
		public string BackgroundKeys { get; set => Set(ref field, value); } = "Ctrl+Alt+{0}";

		/// <summary>What the center says while nothing is in it: the app can name its background.</summary>
		public string EmptyCenter { get; set => Set(ref field, value); } = "Nothing is here";

		/// <summary>The button under <see cref="EmptyCenter"/>.</summary>
		public string BringBack { get; set => Set(ref field, value); } = "Bring it back";

		// -- WHAT IS DRAGGED --

		/// <summary>The tooltip of the gaps between sections, which are dragged to resize them.</summary>
		public string LineHint { get; set => Set(ref field, value); } = "Drag to resize";

		/// <summary>The tooltip of the corners of the background's own section.</summary>
		public string CornerHint { get; set => Set(ref field, value); } = "Drag to resize. Double-click to take back the open room beside it";

		/// <summary>The tooltip of the grip a section has while it is too thin for a title (<see cref="DockItem.Compact"/>). {0} = its
		/// title.</summary>
		public string GripHint { get; set => Set(ref field, value); } = "{0}: drag to move, right-click for more";

		// -- THE LIST of Ctrl+Tab --

		/// <summary>Beside a section in the list that has another tab in front of it.</summary>
		public string BehindTab { get; set => Set(ref field, value); } = "Behind a tab";

		// Not string.Format, which throws at a brace too many.
		internal static string Fill(string words, string? with) => words.Replace("{0}", with, StringComparison.Ordinal);

		private void Set(ref string kept, string? value, [CallerMemberName] string? name = null)
		{
			value ??= ""; // a control's text cannot be null
			if (kept == value) return;
			kept = value;
			PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
		}
	}
}
