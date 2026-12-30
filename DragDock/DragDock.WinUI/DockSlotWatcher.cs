using Microsoft.UI.Xaml;

namespace DragDock.WinUI
{
	/// <summary>
	/// For a view that shows something else at each size of its section: tells it when to look again, and how much room it has. Make one in
	/// the view's constructor, after InitializeComponent.
	/// </summary>
	/// <remarks>
	/// In code because XAML's own size trigger looks at the whole window, and a view follows its section.
	/// </remarks>
	public sealed class DockSlotWatcher
	{
		private readonly FrameworkElement _view;
		private readonly Action _show;
		private DockSlot? _slot;

		/// <summary>Watches the section this view is in, for as long as the view is loaded.</summary>
		/// <param name="view">The item's own view, or any part of it.</param>
		/// <param name="show">Shows what fits. Called when the view is loaded, and when its size or its section's shape changes; never while it
		/// has no size.</param>
		public DockSlotWatcher(FrameworkElement view, Action show)
		{
			_view = view;
			_show = show;
			view.SizeChanged += (_, _) => Update();
			// Also when it is loaded again at the same size: visual states only apply to a view that is in the tree.
			view.Loaded += (_, _) =>
			{
				Follow(DockSlot.Of(view));
				Update();
			};
			view.Unloaded += (_, _) => Follow(null);
		}

		/// <summary>The form of its section now. Section for a view outside one.</summary>
		public DockShape Shape => _slot?.Shape ?? DockShape.Section;

		/// <summary>The room it has now.</summary>
		public DockViewSize Size => new(Shape, _view.ActualWidth, _view.ActualHeight);

		/// <summary>Has it look again, for a reason of the view's own: what it shows has changed. Does nothing while it has no size.</summary>
		public void Update()
		{
			if (_view.ActualWidth > 0 && _view.ActualHeight > 0) _show();
		}

		private void Follow(DockSlot? slot)
		{
			if (_slot is not null) _slot.ShapeChanged -= OnShapeChanged;
			_slot = slot;
			if (_slot is not null) _slot.ShapeChanged += OnShapeChanged;
		}

		private void OnShapeChanged(object? sender, EventArgs e) => Update();
	}
}
