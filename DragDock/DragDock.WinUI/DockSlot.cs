using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DragDock.WinUI
{
	/// <summary>
	/// Shows a dock item's own view (its <c>DockItem&lt;id&gt;</c> template, see <see cref="DockTemplates"/>) while the item is
	/// docked, and nothing while it floats or is hidden. <see cref="DockHost"/> puts one where the item's section is.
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
			if (Item is { IsDocked: true } item)
			{
				if (Content is null)
				{
					ContentTemplate = DockTemplates.ForSlot(item);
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
