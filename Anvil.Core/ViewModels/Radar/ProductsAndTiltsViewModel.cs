using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Anvil.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Anvil.ViewModels
{
	/// <summary>
	/// The PRODUCTS AND TILTS section: one named tile for each map pane, and the product and tilt buttons of the picked one.
	/// </summary>
	/// <remarks>
	/// Important: the picked pane IS the keys' pane (<see cref="RadarPaneKeysViewModel.TargetPane"/>), so the section, the number
	/// keys, a click on the map and the Radar menu always mean the same one. Every pick goes through the keys' view model too, so a
	/// button can't do what a key refuses.
	/// </remarks>
	public sealed class ProductsAndTiltsViewModel : ObservableObject
	{
		private readonly RadarViewModel _radar;
		private readonly RadarPaneKeysViewModel _keys;

		public ProductsAndTiltsViewModel(RadarViewModel radar, ShortRangeViewModel model, RadarPaneKeysViewModel keys)
		{
			_radar = radar;
			_keys = keys;
			Model = model;
			Panes = radar.Panes.Select(p => new RadarPaneLabelViewModel(p, radar, model, keys)).ToList();
			Products = radar.RadarProductOptions.Select((option, i) => new RadarPickViewModel(
				option.ShortLabel, $"{option.Label} ({option.Key})", () => keys.PickProduct(i + 1))).ToList();

			_radar.PropertyChanged += OnRadarChanged;
			Model.PropertyChanged += OnModelChanged;
			Model.Playback.PropertyChanged += OnPlaybackChanged;
			_keys.PropertyChanged += OnKeysChanged;
			foreach (var pane in _radar.Panes) { pane.PropertyChanged += OnPaneChanged; }
			Refresh();
		}

		/// <summary>The ForeCast model, for its name and legend while the picked pane shows it.</summary>
		public ShortRangeViewModel Model { get; }

		/// <summary>What each of the four panes is called and draws, in pane order. The map's name tags bind these too.</summary>
		public IReadOnlyList<RadarPaneLabelViewModel> Panes { get; }

		// Named, so each name tag on the map can bind its own.
		public RadarPaneLabelViewModel Pane0 => Panes[0];
		public RadarPaneLabelViewModel Pane1 => Panes[1];
		public RadarPaneLabelViewModel Pane2 => Panes[2];
		public RadarPaneLabelViewModel Pane3 => Panes[3];

		private IReadOnlyList<RadarPaneLabelViewModel> _tiles = [];

		/// <summary>The panes to pick from, in the order they are on screen (the top row first). Empty when there is nothing to
		/// pick: one pane, or the model over all of them.</summary>
		public IReadOnlyList<RadarPaneLabelViewModel> Tiles { get => _tiles; private set => SetProperty(ref _tiles, value); }

		private bool _areTilesShown;

		public bool AreTilesShown { get => _areTilesShown; private set => SetProperty(ref _areTilesShown, value); }

		/// <summary>The pane the buttons show and change.</summary>
		public RadarPaneViewModel PickedPane => _radar.Panes[_keys.TargetPane];

		private bool _isModelPicked;

		/// <summary>The picked pane shows the ForeCast model: a name and a legend, nothing to pick.</summary>
		public bool IsModelPicked { get => _isModelPicked; private set => SetProperty(ref _isModelPicked, value); }

		/// <summary>The products, in the number keys' order.</summary>
		public IReadOnlyList<RadarPickViewModel> Products { get; }

		private IReadOnlyList<RadarPickViewModel> _tilts = [];

		/// <summary>The tilts this radar scans now. A new list when its scan plan changes.</summary>
		public IReadOnlyList<RadarPickViewModel> Tilts { get => _tilts; private set => SetProperty(ref _tilts, value); }

		private string _productsTitle = string.Empty;

		/// <summary>The line over the products: whose they are ("Pane 2 product"), or only "Product" with one pane.</summary>
		public string ProductsTitle { get => _productsTitle; private set => SetProperty(ref _productsTitle, value); }

		private string _tiltsTitle = string.Empty;

		/// <summary>The line over the tilts: "Pane 2 tilt", or "Tilt, all panes" while the chain link ties them.</summary>
		public string TiltsTitle { get => _tiltsTitle; private set => SetProperty(ref _tiltsTitle, value); }

		private string _tiltNotice = string.Empty;

		/// <summary>Why the picked pane went back to the base tilt by itself (<see cref="RadarPaneViewModel.TiltNotice"/>), or empty.</summary>
		public string TiltNotice
		{
			get => _tiltNotice;
			private set
			{
				if (SetProperty(ref _tiltNotice, value)) { OnPropertyChanged(nameof(HasTiltNotice)); }
			}
		}

		public bool HasTiltNotice => _tiltNotice.Length > 0;

		private void Refresh()
		{
			foreach (var pane in Panes) { pane.Refresh(); }
			RefreshTiles();
			RefreshPicks();
		}

		private void RefreshTiles()
		{
			var layout = _radar.PaneLayout;
			var shown = layout.PaneCount() > 1 && !Model.IsModelConsoleShown;
			IReadOnlyList<RadarPaneLabelViewModel> tiles = !shown ? [] : Panes.Take(layout.PaneCount())
				.OrderBy(p => layout.CellOf(p.Index).Row).ThenBy(p => layout.CellOf(p.Index).Column).ToList();
			if (!tiles.SequenceEqual(_tiles)) { Tiles = tiles; }
			AreTilesShown = shown;
		}

		private void RefreshPicks()
		{
			var pane = PickedPane;
			IsModelPicked = ShortRangeViewModel.ModelInPane(Model.IsDrawing, Model.IsCompareActive, pane.Index);
			var canPick = _keys.CanPickProduct(pane.Index);
			for (var i = 0; i < Products.Count; i++) { Products[i].Set(i == pane.ProductIndex, canPick); }

			var options = _radar.RadarTiltOptions;
			if (!options.Select(o => o.Label).SequenceEqual(_tilts.Select(t => t.Label)))
			{
				Tilts = options.Select((option, i) => new RadarPickViewModel(
					option.Label, $"{option.Label} tilt", () => _keys.PickTilt(i))).ToList();
			}
			canPick = _keys.CanPickTilt(pane.Index);
			for (var i = 0; i < _tilts.Count; i++) { _tilts[i].Set(i == pane.TiltIndex, canPick); }

			ProductsTitle = _radar.IsSinglePane ? "Product" : $"{pane.Name} product";
			TiltsTitle = _radar.IsSinglePane ? "Tilt" : _radar.AreTiltsLinked ? "Tilt, all panes" : $"{pane.Name} tilt";
			TiltNotice = pane.TiltNotice;
		}

		private void OnRadarChanged(object? sender, PropertyChangedEventArgs e)
		{
			// Only these: the radar raises others many times a second while a loop plays.
			// CanPickTilt is also what it raises once the tilt list has been refilled.
			if (e.PropertyName is nameof(RadarViewModel.VisiblePaneCount) or nameof(RadarViewModel.PaneLayout)
				or nameof(RadarViewModel.HasRadarLoop) or nameof(RadarViewModel.IsTransportEnabled)
				or nameof(RadarViewModel.CanPickTilt) or nameof(RadarViewModel.AreTiltsLinked))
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
			if (e.PropertyName is nameof(ModelPlaybackViewModel.ModelText) or nameof(ModelPlaybackViewModel.ProductText))
			{
				foreach (var pane in Panes) { pane.Refresh(); }
			}
		}

		private void OnKeysChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName != nameof(RadarPaneKeysViewModel.TargetPane)) { return; }
			OnPropertyChanged(nameof(PickedPane));
			Refresh();
		}

		private void OnPaneChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (sender is not RadarPaneViewModel pane) { return; }
			if (e.PropertyName is nameof(RadarPaneViewModel.ProductIndex) or nameof(RadarPaneViewModel.TiltIndex)
				or nameof(RadarPaneViewModel.TiltLabel) or nameof(RadarPaneViewModel.TiltNotice))
			{
				Panes[pane.Index].Refresh();
				if (pane == PickedPane) { RefreshPicks(); }
			}
		}
	}

	/// <summary>What one map pane is called and what it draws: its tile in Products and Tilts, and its name tag on the map.</summary>
	public sealed class RadarPaneLabelViewModel : ObservableObject
	{
		private readonly RadarPaneViewModel _pane;
		private readonly RadarViewModel _radar;
		private readonly ShortRangeViewModel _model;
		private readonly RadarPaneKeysViewModel _keys;

		internal RadarPaneLabelViewModel(RadarPaneViewModel pane, RadarViewModel radar, ShortRangeViewModel model, RadarPaneKeysViewModel keys)
		{
			_pane = pane;
			_radar = radar;
			_model = model;
			_keys = keys;
		}

		public int Index => _pane.Index;

		/// <summary>"Pane 1" to "Pane 4".</summary>
		public string Name => _pane.Name;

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

		private bool _isPicked;

		/// <summary>The product and tilt buttons, and the keys, change this pane.</summary>
		public bool IsPicked { get => _isPicked; private set => SetProperty(ref _isPicked, value); }

		private bool _isLive;

		/// <summary>It draws something: radar from a site, or the model.</summary>
		public bool IsLive { get => _isLive; private set => SetProperty(ref _isLive, value); }

		/// <summary>The tile was clicked.</summary>
		public void Pick()
		{
			_keys.Target(Index);
			OnPropertyChanged(nameof(IsPicked)); // a click on the picked tile unchecks the button itself: put it back
		}

		internal void Refresh()
		{
			var isModel = ShortRangeViewModel.ModelInPane(_model.IsDrawing, _model.IsCompareActive, Index);
			Layout = _radar.PaneLayout;
			IsOneOfSeveral = !_radar.IsSinglePane;
			What = isModel ? _model.Playback.ModelText : _pane.ShortLabel;
			Detail = isModel ? _model.Playback.ProductText : _pane.TiltLabel;
			IsPicked = _keys.TargetPane == Index;
			IsLive = isModel || _keys.IsPaneLive(Index);
		}
	}

	/// <summary>One product or tilt button.</summary>
	public sealed class RadarPickViewModel : ObservableObject
	{
		private readonly Func<bool> _pick;

		internal RadarPickViewModel(string label, string tip, Func<bool> pick)
		{
			Label = label;
			Tip = tip;
			_pick = pick;
		}

		public string Label { get; }

		/// <summary>The full name, for the tooltip and a screen reader.</summary>
		public string Tip { get; }

		private bool _isPicked;

		public bool IsPicked { get => _isPicked; private set => SetProperty(ref _isPicked, value); }

		private bool _canPick;

		public bool CanPick { get => _canPick; private set => SetProperty(ref _canPick, value); }

		/// <summary>The button was clicked.</summary>
		public void Pick()
		{
			_pick();
			OnPropertyChanged(nameof(IsPicked)); // a click on the picked button unchecks it itself: put it back
		}

		internal void Set(bool isPicked, bool canPick)
		{
			IsPicked = isPicked;
			CanPick = canPick;
		}
	}
}
