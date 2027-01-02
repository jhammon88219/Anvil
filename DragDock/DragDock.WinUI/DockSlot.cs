using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace DragDock.WinUI
{
	/// <summary>
	/// Shows a dock item's own view (its <c>DockItem&lt;id&gt;</c> template, see <see cref="DockTemplates"/>) while the item is
	/// docked, and nothing while it floats or is hidden. <see cref="DockHost"/> puts one where the item's section is. In a floating window's
	/// host (<see cref="IsFloating"/>) it always shows the floating view: the host drops the whole slot when the item leaves.
	/// </summary>
	/// <remarks>
	/// FRESH VIEWS: the view is dropped when the item leaves and built again when it comes back, so the docked place and the
	/// floating window never share an element. Anything the view must keep across a trip (a scroll spot, an order) belongs in its
	/// view model or the app's settings.
	/// </remarks>
	public sealed class DockSlot : ContentControl
	{
		/// <summary>How strongly a disabled item's content still shows (<see cref="DockItem.IsEnabled"/>).</summary>
		internal const double DisabledOpacity = 0.5;

		/// <summary>Makes an empty slot.</summary>
		public DockSlot()
		{
			HorizontalContentAlignment = HorizontalAlignment.Stretch;
			VerticalContentAlignment = VerticalAlignment.Stretch;
			IsTabStop = false;
			Visibility = Visibility.Collapsed;
		}

		/// <summary>The item this slot shows while it is docked.</summary>
		public DockItem? Item
		{
			get => (DockItem?)GetValue(ItemProperty);
			set => SetValue(ItemProperty, value);
		}

		/// <summary>Identifies <see cref="Item"/>.</summary>
		public static readonly DependencyProperty ItemProperty =
			DependencyProperty.Register(nameof(Item), typeof(DockItem), typeof(DockSlot), new PropertyMetadata(null, OnItemChanged));

		/// <summary>The form its section has at its size now (<see cref="DockItem.Compact"/>). Always Section for one that has a floating window to
		/// itself. A view that lays itself out by it finds its slot with <see cref="Of"/>.</summary>
		public DockShape Shape
		{
			get => (DockShape)GetValue(ShapeProperty);
			set => SetValue(ShapeProperty, value);
		}

		/// <summary>Identifies <see cref="Shape"/>.</summary>
		public static readonly DependencyProperty ShapeProperty =
			DependencyProperty.Register(nameof(Shape), typeof(DockShape), typeof(DockSlot),
				new PropertyMetadata(DockShape.Section, (d, _) => ((DockSlot)d).ShapeChanged?.Invoke(d, EventArgs.Empty)));

		/// <summary>Raised when <see cref="Shape"/> changes.</summary>
		public event EventHandler? ShapeChanged;

		/// <summary>The slot that shows this view, or null outside a section. Ask when the view is Loaded.</summary>
		public static DockSlot? Of(DependencyObject view)
		{
			for (var d = view; d is not null; d = VisualTreeHelper.GetParent(d))
			{
				if (d is DockSlot slot) return slot;
			}
			return null;
		}

		/// <summary>It is in a floating window, where the view is there before the item is (the window is made ahead).</summary>
		internal bool IsFloating
		{
			get => (bool)GetValue(IsFloatingProperty);
			set => SetValue(IsFloatingProperty, value);
		}

		internal static readonly DependencyProperty IsFloatingProperty =
			DependencyProperty.Register(nameof(IsFloating), typeof(bool), typeof(DockSlot), new PropertyMetadata(false, (d, _) =>
			{
				((DockSlot)d).Empty();
				((DockSlot)d).Refresh();
			}));

		private static void OnItemChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
		{
			var slot = (DockSlot)d;
			if (e.OldValue is DockItem oldItem) oldItem.PropertyChanged -= slot.OnItemPropertyChanged;
			if (e.NewValue is DockItem newItem) newItem.PropertyChanged += slot.OnItemPropertyChanged;
			slot.Empty();
			slot.Refresh();
			slot.ShowEnabled();
		}

		private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName == nameof(DockItem.IsDocked)) Refresh();
			if (e.PropertyName == nameof(DockItem.IsEnabled)) ShowEnabled();
			if (e.PropertyName is nameof(DockItem.FrozenStyle) or nameof(DockItem.IsDocked)) StyleMayChange?.Invoke(this, EventArgs.Empty);
		}

		/// <summary>Its item's <see cref="DockItem.FrozenStyle"/> has changed, or <see cref="IsOnScreen"/> may have.</summary>
		internal event EventHandler? StyleMayChange;

		/// <summary>It is where its item is. A floating window is made ahead, so a docked item can have a view in one too.</summary>
		internal bool IsOnScreen => Item is { } item && item.IsFloating == IsFloating;

		private void ShowEnabled()
		{
			IsEnabled = Item?.IsEnabled ?? true;
			Opacity = IsEnabled ? 1 : DisabledOpacity;
		}

		private void Refresh()
		{
			if (Item is { } item && (IsFloating || item.IsDocked))
			{
				if (Content is null)
				{
					ContentTemplate = IsFloating ? DockTemplates.ForFloating(item) : DockTemplates.ForSlot(item);
					// Nothing at all without a template (DockHost says so there): a ContentControl would write the view model's type name.
					Content = ContentTemplate is null ? null : item.ViewModel;
				}
				Visibility = Visibility.Visible;
				return;
			}

			Empty();
			Visibility = Visibility.Collapsed;
		}

		// The template too: with only its content cleared, WinUI keeps that content in memory for as long as the control has the template.
		private void Empty()
		{
			Content = null;
			ContentTemplate = null;
		}
	}
}
