using System;
using Anvil.Models;
using Anvil.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>The Selected Details title rows' "to the map / to the pane" icon (see the XAML header).</summary>
	public sealed partial class TemporalPaneSelectedDetailsPlaceButton : UserControl
	{
		public TemporalPaneSelectedDetailsPlaceButton() => InitializeComponent();

		public MapViewModel? ViewModel
		{
			get => (MapViewModel?)GetValue(ViewModelProperty);
			set => SetValue(ViewModelProperty, value);
		}

		public static readonly DependencyProperty ViewModelProperty =
			DependencyProperty.Register(nameof(ViewModel), typeof(MapViewModel), typeof(TemporalPaneSelectedDetailsPlaceButton),
				new PropertyMetadata(null));

		// MapOverlayStack hears the place change and moves the text.
		private void OnFlipRequested(object? sender, EventArgs e)
		{
			if (ViewModel is { } vm) vm.AlertDetailsPlace = vm.IsDetailsOnMap ? DetailsPlace.Pane : DetailsPlace.Map;
		}

		public bool IsSelected(ClickedDetails? clicked) => clicked is not null;
	}
}
