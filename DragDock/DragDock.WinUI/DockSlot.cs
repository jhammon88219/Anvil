using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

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

		/// <summary>It is in a floating window, where the view is there before the item is (the window is made ahead).</summary>
		internal bool IsFloating
		{
			get => (bool)GetValue(IsFloatingProperty);
			set => SetValue(IsFloatingProperty, value);
		}

		internal static readonly DependencyProperty IsFloatingProperty =
			DependencyProperty.Register(nameof(IsFloating), typeof(bool), typeof(DockSlot), new PropertyMetadata(false, (d, _) =>
			{
				((DockSlot)d).Content = null;
				((DockSlot)d).Refresh();
			}));

		private static void OnItemChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
		{
			var slot = (DockSlot)d;
			if (e.OldValue is DockItem oldItem) oldItem.PropertyChanged -= slot.OnItemPropertyChanged;
			if (e.NewValue is DockItem newItem) newItem.PropertyChanged += slot.OnItemPropertyChanged;
			slot.Content = null;
			slot.Refresh();
			slot.ShowEnabled();
		}

		private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName == nameof(DockItem.IsDocked)) Refresh();
			if (e.PropertyName == nameof(DockItem.IsEnabled)) ShowEnabled();
		}

		private void ShowEnabled()
		{
			IsEnabled = Item?.IsEnabled ?? true;
			Opacity = IsEnabled ? 1 : DisabledOpacity;
		}

		private void Refresh()
		{
			DockTrace.Write($"slot: refresh, docked={Item?.IsDocked}, loaded={IsLoaded}, has view={Content is not null}");
			if (Item is { } item && (IsFloating || item.IsDocked))
			{
				if (Content is null)
				{
					ContentTemplate = IsFloating ? DockTemplates.ForFloating(item) : DockTemplates.ForSlot(item);
					Content = item.ViewModel;
				}
				Visibility = Visibility.Visible;
				return;
			}

			Content = null;
			Visibility = Visibility.Collapsed;
		}
	}
}
