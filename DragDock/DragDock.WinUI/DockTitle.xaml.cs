using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DragDock.WinUI
{
	/// <summary>
	/// A section's name as "group | TITLE" (see the XAML header). Used on docked heading rows and floating title rows alike.
	/// </summary>
	public sealed partial class DockTitle : UserControl
	{
		/// <summary>Makes an empty title.</summary>
		public DockTitle()
		{
			InitializeComponent();
		}

		/// <summary>What the section belongs to (<see cref="DockItem.Group"/>). Empty = only the title shows.</summary>
		public string Group
		{
			get => (string)GetValue(GroupProperty);
			set => SetValue(GroupProperty, value);
		}

		/// <summary>Identifies <see cref="Group"/>.</summary>
		public static readonly DependencyProperty GroupProperty =
			DependencyProperty.Register(nameof(Group), typeof(string), typeof(DockTitle), new PropertyMetadata(""));

		/// <summary>The section's name, written normally; it is drawn in capitals.</summary>
		public string Title
		{
			get => (string)GetValue(TitleProperty);
			set => SetValue(TitleProperty, value);
		}

		/// <summary>Identifies <see cref="Title"/>.</summary>
		public static readonly DependencyProperty TitleProperty =
			DependencyProperty.Register(nameof(Title), typeof(string), typeof(DockTitle), new PropertyMetadata(""));

		// -- x:Bind helpers --

		private string Capitals(string? text) => text?.ToUpperInvariant() ?? "";

		private Visibility ShownWhenText(string? text) => string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
	}
}
