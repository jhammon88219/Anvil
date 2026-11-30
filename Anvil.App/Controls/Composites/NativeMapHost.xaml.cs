using System;
using Anvil.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NativeMaps.Core.Cameras;
using NativeMaps.WinUI;

namespace Anvil.Controls.Composites
{
	/// <summary>NATIVE-MAP (bolt-on): the NativeMaps view's slot over the WebView map (see the XAML header). Builds the view
	/// while <see cref="IsActive"/> and drops it otherwise; the hand-over work is MainWindow's. Also shows the map's one
	/// popup card over the view, kept on its feature as the map moves.</summary>
	public sealed partial class NativeMapHost : UserControl
	{
		// How far above the feature's point the tip ends, so it touches a dot's edge rather than covering its centre.
		private const double TipClearance = 4;

		// Where the open card points, and the view it follows (null while closed).
		private GeoPoint _popupAt;
		private MapView? _popupView;

		public NativeMapHost()
		{
			InitializeComponent();
		}

		/// <summary>True while NativeMaps is the picked engine: x:Load builds the view.</summary>
		public bool IsActive
		{
			get => (bool)GetValue(IsActiveProperty);
			set => SetValue(IsActiveProperty, value);
		}

		public static readonly DependencyProperty IsActiveProperty =
			DependencyProperty.Register(nameof(IsActive), typeof(bool), typeof(NativeMapHost), new PropertyMetadata(false));

		/// <summary>The NativeMaps view while it is built, otherwise null.</summary>
		public MapView? View => NativeMapView;

		/// <summary>The view was built and loaded. Sender is the <see cref="MapView"/>.</summary>
		public event RoutedEventHandler? MapViewLoaded;

		/// <summary>The view is being dropped. Sender is the <see cref="MapView"/>.</summary>
		public event RoutedEventHandler? MapViewUnloaded;

		/// <summary>The popup that is open, or null.</summary>
		public MapPopup? OpenPopup => _popupView is null ? null : PopupCard.Popup;

		/// <summary>
		/// Opens the popup card on <paramref name="at"/>, replacing any card already open, as MapLibre's single popup does.
		/// It follows the map as it pans and zooms, and hides while its point is out of view. Nothing while no view is built.
		/// </summary>
		public void ShowPopup(GeoPoint at, MapPopup popup)
		{
			if (View is not { } view) return;
			if (!ReferenceEquals(_popupView, view))
			{
				ClosePopup();
				view.CameraChanged += OnPopupViewCameraChanged;
				_popupView = view;
			}
			_popupAt = at;
			PopupCard.Popup = popup;
			PopupCard.Visibility = Visibility.Visible;
			PlacePopup();
		}

		/// <summary>Closes the popup card, if one is open.</summary>
		public void ClosePopup()
		{
			if (_popupView is { } view) view.CameraChanged -= OnPopupViewCameraChanged;
			_popupView = null;
			PopupCard.Visibility = Visibility.Collapsed;
			PopupCard.Popup = null;
		}

		private void OnNativeMapViewLoaded(object sender, RoutedEventArgs e) => MapViewLoaded?.Invoke(sender, e);

		private void OnNativeMapViewUnloaded(object sender, RoutedEventArgs e)
		{
			ClosePopup();
			MapViewUnloaded?.Invoke(sender, e);
		}

		private void OnPopupCloseRequested(object? sender, EventArgs e) => ClosePopup();

		private void OnPopupViewCameraChanged(object? sender, EventArgs e) => PlacePopup();

		// The card's height is only known after layout, and it changes with what it says.
		private void OnPopupCardSizeChanged(object sender, SizeChangedEventArgs e) => PlacePopup();

		// The card's bottom centre (its tip) on the point, or out of sight while the point is off the view.
		private void PlacePopup()
		{
			if (_popupView is not { } view) return;
			var onView = view.TryLocationToPoint(_popupAt, out var point)
				&& point.X >= 0 && point.Y >= 0 && point.X <= view.ActualWidth && point.Y <= view.ActualHeight;
			PopupCard.Opacity = onView ? 1 : 0;
			PopupCard.IsHitTestVisible = onView;
			if (!onView) return;
			Canvas.SetLeft(PopupCard, Math.Round(point.X - PopupCard.ActualWidth / 2));
			Canvas.SetTop(PopupCard, Math.Round(point.Y - PopupCard.ActualHeight - TipClearance));
		}
	}
}
