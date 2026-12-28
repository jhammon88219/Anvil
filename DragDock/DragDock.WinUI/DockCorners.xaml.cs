using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DragDock.WinUI
{
	/// <summary>Marks a window's four corners while its layout has changes that are not saved (see the XAML header).</summary>
	public sealed partial class DockCorners : UserControl
	{
		public DockCorners()
		{
			InitializeComponent();
		}

		/// <summary>The marks are there. Usually bound to <see cref="DockNamedLayouts.HasChanges"/>.</summary>
		public bool IsShown
		{
			get => (bool)GetValue(IsShownProperty);
			set => SetValue(IsShownProperty, value);
		}

		public static readonly DependencyProperty IsShownProperty =
			DependencyProperty.Register(nameof(IsShown), typeof(bool), typeof(DockCorners),
				new PropertyMetadata(false, (d, e) => ((DockCorners)d).Opacity = (bool)e.NewValue ? 1 : 0));
	}
}
