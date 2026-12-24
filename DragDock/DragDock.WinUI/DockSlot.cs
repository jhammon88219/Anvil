using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace DragDock.WinUI
{
	/// <summary>
	/// The place in a window where a dock item lives while docked. Shows the item's view (its <c>DockItem&lt;id&gt;</c>
	/// template, see <see cref="DockTemplates"/>) while the item is docked, and collapses to nothing while it floats or is
	/// hidden, so the layout around it closes the gap.
	/// </summary>
	/// <remarks>
	/// <para>
	/// FRESH VIEWS: the view is dropped when the item leaves and built again when it comes back, so the slot and the
	/// floating window never share an element. Anything the view must keep across a trip (a scroll spot, a height) belongs
	/// in its view model or the app's settings.
	/// </para>
	/// <para>
	/// The slot also remembers where it was on screen the moment its item left, so a floating window can open right beside
	/// that spot (<see cref="DockFloatingWindows"/>).
	/// </para>
	/// </remarks>
	public sealed class DockSlot : ContentControl
	{
		// Where each item's slot last was, by item id, in the slot window's client area (logical px) with that window's
		// scale. Written as an item leaves its slot; read by DockFloatingWindows to place the new window.
		private static readonly Dictionary<string, (Rect Bounds, double Scale)> s_lastBounds = new(StringComparer.Ordinal);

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

			if (Item is { } leaving && Content is not null) RememberBounds(leaving.Id);
			Content = null;
			Visibility = Visibility.Collapsed;
		}

		// Read BEFORE the slot collapses, while its last layout still stands.
		private void RememberBounds(string itemId)
		{
			if (XamlRoot is null || ActualWidth <= 0 || ActualHeight <= 0) return;
			var bounds = TransformToVisual(null).TransformBounds(new Rect(0, 0, ActualWidth, ActualHeight));
			s_lastBounds[itemId] = (bounds, XamlRoot.RasterizationScale);
		}

		/// <summary>Where the item's slot was when the item last left it, in the slot window's client area.</summary>
		internal static bool TryGetLastBounds(string itemId, out Rect bounds, out double scale)
		{
			if (s_lastBounds.TryGetValue(itemId, out var last))
			{
				(bounds, scale) = last;
				return true;
			}
			bounds = default;
			scale = 1;
			return false;
		}
	}
}
