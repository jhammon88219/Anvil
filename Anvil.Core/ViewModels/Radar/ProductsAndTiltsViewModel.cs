using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Anvil.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Anvil.ViewModels
{
	/// <summary>
	/// The PRODUCTS AND TILTS section: a row for each map pane Pane Mode is showing, with that pane's product and tilt.
	/// </summary>
	/// <remarks>
	/// The four rows are always here (<see cref="RadarPaneLabelViewModel.IsRowShown"/> says which are up). Their pickers set the
	/// pane's own <see cref="RadarPaneViewModel.ProductIndex"/> and <see cref="RadarPaneViewModel.TiltIndex"/>, as the Radar menu's do.
	/// Important: the picked row IS the keys' pane (<see cref="RadarPaneKeysViewModel.TargetPane"/>), so the section, the number
	/// keys, a click on the map and the Radar menu always mean the same one.
	/// </remarks>
	public sealed class ProductsAndTiltsViewModel : ObservableObject
	{
		public ProductsAndTiltsViewModel(RadarViewModel radar, ShortRangeViewModel model, RadarPaneKeysViewModel keys)
		{
			Panes = radar.Panes.Select(p => new RadarPaneLabelViewModel(p, radar, model, keys)).ToList();

			radar.PropertyChanged += OnRadarChanged;
			model.PropertyChanged += OnModelChanged;
			model.Playback.PropertyChanged += OnPlaybackChanged;
			keys.PropertyChanged += OnKeysChanged;
			foreach (var pane in radar.Panes) { pane.PropertyChanged += OnPaneChanged; }
			Refresh();
		}

		/// <summary>The four panes, in order. The map's name tags bind these too.</summary>
		public IReadOnlyList<RadarPaneLabelViewModel> Panes { get; }

		// Named, so each row and each name tag on the map can bind its own.
		public RadarPaneLabelViewModel Pane0 => Panes[0];
		public RadarPaneLabelViewModel Pane1 => Panes[1];
		public RadarPaneLabelViewModel Pane2 => Panes[2];
		public RadarPaneLabelViewModel Pane3 => Panes[3];

		private int _rowCount;

		/// <summary>How many rows are up. Set after the rows themselves, so a listener finds them right.</summary>
		public int RowCount { get => _rowCount; private set => SetProperty(ref _rowCount, value); }

		private void Refresh()
		{
			foreach (var pane in Panes) { pane.Refresh(); }
			RowCount = Panes.Count(p => p.IsRowShown);
		}

		private void OnRadarChanged(object? sender, PropertyChangedEventArgs e)
		{
			// Only these: the radar raises others many times a second while a loop plays.
			if (e.PropertyName is nameof(RadarViewModel.VisiblePaneCount) or nameof(RadarViewModel.PaneLayout)
				or nameof(RadarViewModel.HasRadarLoop) or nameof(RadarViewModel.IsTransportEnabled)
				or nameof(RadarViewModel.CanPickTilt))
			{
				Refresh();
			}
		}

		private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(ShortRangeViewModel.IsDrawing) or nameof(ShortRangeViewModel.IsCompareActive)
				or nameof(ShortRangeViewModel.IsModelConsoleShown))
			{
				Refresh();
			}
		}

		private void OnPlaybackChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(ModelPlaybackViewModel.ModelText) or nameof(ModelPlaybackViewModel.ProductText)) { Refresh(); }
		}

		private void OnKeysChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName == nameof(RadarPaneKeysViewModel.TargetPane)) { Refresh(); }
		}

		private void OnPaneChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (sender is not RadarPaneViewModel pane) { return; }
			if (e.PropertyName is nameof(RadarPaneViewModel.ProductIndex) or nameof(RadarPaneViewModel.TiltIndex)
				or nameof(RadarPaneViewModel.TiltLabel) or nameof(RadarPaneViewModel.TiltNotice))
			{
				Panes[pane.Index].Refresh();
			}
		}
	}

	/// <summary>One map pane, by name: its row in Products and Tilts, and its name tag on the map.</summary>
	public sealed class RadarPaneLabelViewModel : ObservableObject
	{
		private readonly RadarViewModel _radar;
		private readonly RadarPaneKeysViewModel _keys;

		internal RadarPaneLabelViewModel(RadarPaneViewModel pane, RadarViewModel radar, ShortRangeViewModel model, RadarPaneKeysViewModel keys)
		{
			Pane = pane;
			Model = model;
			_radar = radar;
			_keys = keys;
		}

		/// <summary>The pane itself: the row's pickers and color scale bind it.</summary>
		public RadarPaneViewModel Pane { get; }

		/// <summary>The ForeCast model, for its color scale while this pane shows it.</summary>
		public ShortRangeViewModel Model { get; }

		public int Index => Pane.Index;

		/// <summary>"Pane 1" to "Pane 4".</summary>
		public string Name => Pane.Name;

		private PaneLayout _layout;

		/// <summary>The layout it sits in, for the which-pane mark.</summary>
		public PaneLayout Layout { get => _layout; private set => SetProperty(ref _layout, value); }

		private bool _isOneOfSeveral;

		/// <summary>More than one pane is up, so the name says something.</summary>
		public bool IsOneOfSeveral { get => _isOneOfSeveral; private set => SetProperty(ref _isOneOfSeveral, value); }

		private string _what = string.Empty;

		/// <summary>The product's short name ("Ref"), or the model's name.</summary>
		public string What { get => _what; private set => SetProperty(ref _what, value); }

		private string _detail = string.Empty;

		/// <summary>The tilt, or the model's product.</summary>
		public string Detail { get => _detail; private set => SetProperty(ref _detail, value); }

		private bool _isLive;

		/// <summary>It draws something: radar from a site, or the model.</summary>
		public bool IsLive { get => _isLive; private set => SetProperty(ref _isLive, value); }

		// -- The row in Products and Tilts --

		private bool _isRowShown;

		/// <summary>Pane Mode is showing this pane. With the model over the whole map there is one row, the model's.</summary>
		public bool IsRowShown { get => _isRowShown; private set => SetProperty(ref _isRowShown, value); }

		private bool _isRowNamed;

		/// <summary>There is more than one row, so each says whose it is.</summary>
		public bool IsRowNamed { get => _isRowNamed; private set => SetProperty(ref _isRowNamed, value); }

		private bool _isPicked;

		/// <summary>The number and arrow keys change this pane.</summary>
		public bool IsPicked { get => _isPicked; private set => SetProperty(ref _isPicked, value); }

		private bool _isModel;

		/// <summary>It shows the ForeCast model: a name and a color scale, nothing to pick.</summary>
		public bool IsModel { get => _isModel; private set => SetProperty(ref _isModel, value); }

		private bool _canPickProduct;

		public bool CanPickProduct { get => _canPickProduct; private set => SetProperty(ref _canPickProduct, value); }

		private bool _canPickTilt;

		public bool CanPickTilt { get => _canPickTilt; private set => SetProperty(ref _canPickTilt, value); }

		private string _tiltNotice = string.Empty;

		/// <summary>Why the pane went back to the base tilt by itself (<see cref="RadarPaneViewModel.TiltNotice"/>), or empty.</summary>
		public string TiltNotice { get => _tiltNotice; private set => SetProperty(ref _tiltNotice, value); }

		/// <summary>The row was pressed: the keys change this pane from now on.</summary>
		public void Pick() => _keys.Target(Index);

		internal void Refresh()
		{
			var isModel = ShortRangeViewModel.ModelInPane(Model.IsDrawing, Model.IsCompareActive, Index);
			var rows = Model.IsModelConsoleShown ? 1 : _radar.PaneLayout.PaneCount();
			Layout = _radar.PaneLayout;
			IsOneOfSeveral = !_radar.IsSinglePane;
			What = isModel ? Model.Playback.ModelText : Pane.ShortLabel;
			Detail = isModel ? Model.Playback.ProductText : Pane.TiltLabel;
			IsLive = isModel || _keys.IsPaneLive(Index);
			IsRowShown = Index < rows;
			IsRowNamed = rows > 1;
			IsPicked = _keys.TargetPane == Index;
			IsModel = isModel;
			CanPickProduct = _keys.CanPickProduct(Index);
			CanPickTilt = _keys.CanPickTilt(Index);
			TiltNotice = isModel ? string.Empty : Pane.TiltNotice;
		}
	}
}
