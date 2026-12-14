using System;
using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Anvil.Controls.TemporalPanes.DragMoveLayerExpanders;
using Anvil.ViewModels;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>
	/// The empty-space hint under a temporal pane's layer list (see the XAML header). Reads its pane's
	/// <see cref="Host"/> (is any layer open, where the list ends) and <see cref="MapViewModel.HasReorderedLayers"/>.
	/// </summary>
	public sealed partial class TemporalPaneLayerHint : UserControl
	{
		private long _anyExpandedToken;
		private DragMoveLayerExpanderHost? _watchedHost;
		private MapViewModel? _watchedViewModel;

		public TemporalPaneLayerHint()
		{
			InitializeComponent();
			SizeChanged += (_, _) => UpdateSpacer();
			Loaded += (_, _) => { Watch(Host, ViewModel); Refresh(); };
			// The view model is an app singleton: let go of it when the pane's body goes.
			Unloaded += (_, _) => Watch(null, null);
		}

		/// <summary>This pane's layer list.</summary>
		public DragMoveLayerExpanderHost? Host
		{
			get => (DragMoveLayerExpanderHost?)GetValue(HostProperty);
			set => SetValue(HostProperty, value);
		}
		public static readonly DependencyProperty HostProperty =
			DependencyProperty.Register(nameof(Host), typeof(DragMoveLayerExpanderHost), typeof(TemporalPaneLayerHint),
				new PropertyMetadata(null, OnSourceChanged));

		/// <summary>The coordinator view model (its HasReorderedLayers).</summary>
		public MapViewModel? ViewModel
		{
			get => (MapViewModel?)GetValue(ViewModelProperty);
			set => SetValue(ViewModelProperty, value);
		}
		public static readonly DependencyProperty ViewModelProperty =
			DependencyProperty.Register(nameof(ViewModel), typeof(MapViewModel), typeof(TemporalPaneLayerHint),
				new PropertyMetadata(null, OnSourceChanged));

		/// <summary>Whether the hint shows: no layer open here and no reorder since launch.</summary>
		public bool IsShown
		{
			get => (bool)GetValue(IsShownProperty);
			private set => SetValue(IsShownProperty, value);
		}
		public static readonly DependencyProperty IsShownProperty =
			DependencyProperty.Register(nameof(IsShown), typeof(bool), typeof(TemporalPaneLayerHint), new PropertyMetadata(false));

		public Visibility HintVisibility(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;

		private static void OnSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
		{
			var hint = (TemporalPaneLayerHint)d;
			if (hint.IsLoaded) { hint.Watch(hint.Host, hint.ViewModel); }
			hint.Refresh();
		}

		private void Watch(DragMoveLayerExpanderHost? host, MapViewModel? viewModel)
		{
			if (!ReferenceEquals(_watchedHost, host))
			{
				if (_watchedHost is not null)
				{
					_watchedHost.UnregisterPropertyChangedCallback(DragMoveLayerExpanderHost.IsAnyExpandedProperty, _anyExpandedToken);
					_watchedHost.SizeChanged -= OnHostSizeChanged;
				}
				_watchedHost = host;
				if (host is not null)
				{
					_anyExpandedToken = host.RegisterPropertyChangedCallback(DragMoveLayerExpanderHost.IsAnyExpandedProperty, (_, _) => Refresh());
					host.SizeChanged += OnHostSizeChanged;
				}
			}
			if (!ReferenceEquals(_watchedViewModel, viewModel))
			{
				if (_watchedViewModel is not null) { _watchedViewModel.PropertyChanged -= OnViewModelChanged; }
				_watchedViewModel = viewModel;
				if (viewModel is not null) { viewModel.PropertyChanged += OnViewModelChanged; }
			}
		}

		private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName == nameof(MapViewModel.HasReorderedLayers)) { Refresh(); }
		}

		private void OnHostSizeChanged(object sender, SizeChangedEventArgs e) => UpdateSpacer();

		private void Refresh()
		{
			IsShown = Host is { IsAnyExpanded: false } && ViewModel is { HasReorderedLayers: false };
			UpdateSpacer();
		}

		// COMPUTED GEOMETRY (why code sets a row height): the spacer must reach the list's REAL bottom, which depends on
		// how many rows the pane shows (ghost rows come and go) and where the scroller starts. Measured off the list
		// itself, in this control's own coordinates, so the hint always centres in what is left below it.
		private void UpdateSpacer()
		{
			if (Host is not { ActualHeight: > 0 } host || ActualHeight <= 0) { return; }
			var bottom = host.TransformToVisual(this).TransformPoint(new global::Windows.Foundation.Point(0, host.ActualHeight)).Y;
			var height = Math.Max(0, bottom);
			if (Math.Abs(TemporalPaneLayerHintSpacerRow.Height.Value - height) > 0.5)
			{
				TemporalPaneLayerHintSpacerRow.Height = new GridLength(height);
			}
		}
	}
}
