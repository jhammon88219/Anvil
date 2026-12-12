using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Media;
using NativeMaps.Core.Styles.StyleLayers;

namespace Anvil.Diagnostics
{
	/// <summary>
	/// One row of the Map Tuner's Layers mode: one style layer of the map as it is composed now (the basemap theme's, or
	/// an overlay's), with every tunable property as a <see cref="MapTunerLayerProperty"/>.
	/// </summary>
	/// <remarks>
	/// Rows outlive style rebuilds (kept by id), so selection and the editor survive an edit. Layer is updated to the
	/// composed layer, BEFORE this layer's own edits, each time the map's style is rebuilt.
	/// </remarks>
	public sealed partial class MapTunerLayer : ObservableObject
	{
		internal MapTunerLayer(StyleLayer layer, bool isBasemap, string group)
		{
			Id = layer.Id;
			_layer = layer;
			IsBasemap = isBasemap;
			Group = group;
			Properties = MapTunerReflect.PropertiesOf(layer.GetType())
				.Select(x => new MapTunerLayerProperty(this, x.Property, x.Kind, MapTunerReflect.Read(layer, x.Property)))
				.ToList();
			Preview = new SolidColorBrush(Microsoft.UI.Colors.Transparent); // data colour, not a theme brush
			RefreshPreview();
		}

		public string Id { get; }

		/// <summary>From the Protomaps theme (true) or added by an overlay (false).</summary>
		public bool IsBasemap { get; }

		public string Group { get; internal set; }

		private StyleLayer _layer;

		internal StyleLayer Layer
		{
			get => _layer;
			set
			{
				_layer = value;
				OnPropertyChanged(nameof(KindLetter));
			}
		}

		public IReadOnlyList<MapTunerLayerProperty> Properties { get; }

		/// <summary>F fill, L line, T text, C circle, I icon, Im image, Bg background.</summary>
		public string KindLetter => Layer switch
		{
			FillStyleLayer => "F",
			LineStyleLayer => "L",
			SymbolStyleLayer => "T",
			CircleStyleLayer => "C",
			IconStyleLayer => "I",
			ImageStyleLayer => "Im",
			BackgroundStyleLayer => "Bg",
			_ => "?",
		};

		/// <summary>The editor's second line: what kind of layer, where from, and what it reads.</summary>
		public string About
		{
			get
			{
				var kind = Layer switch
				{
					FillStyleLayer => "Fill layer",
					LineStyleLayer => "Line layer",
					SymbolStyleLayer => "Text layer",
					CircleStyleLayer => "Dot layer",
					IconStyleLayer => "Icon layer",
					ImageStyleLayer => "Image layer",
					BackgroundStyleLayer => "Background, under everything",
					_ => "Layer",
				};
				var from = IsBasemap ? "from the Protomaps theme" : "added by the " + Group.Replace("Overlay: ", "") + " overlay";
				var reads = Layer is SourceStyleLayer s ? $", reads {s.Source} / {s.SourceLayer}" + (s.Filter is null ? "" : " (filtered)") : "";
				return $"{kind}, {from}{reads}.";
			}
		}

		/// <summary>The row's right-hand tag: the palette value behind its colour, or "own colour".</summary>
		public string FromText
		{
			get
			{
				var main = Properties.FirstOrDefault(p => p.Name is "Color" or "TextColor");
				if (main is null) return "";
				return main.PaletteLink.Length > 0 ? main.PaletteLink : IsBasemap ? "theme" : "own colour";
			}
		}

		public SolidColorBrush Preview { get; }

		public bool HasPreview => Properties.Any(p => p.Name is "Color" or "TextColor");

		private bool _isDrawn = true;

		/// <summary>Visible at the map's zoom (MinZoom to MaxZoom) and not hidden. Rows that aren't are faded.</summary>
		public bool IsDrawn
		{
			get => _isDrawn;
			internal set => SetProperty(ref _isDrawn, value);
		}

		private bool _isHidden;

		/// <summary>Hidden by the tuner (left out of the style).</summary>
		public bool IsHidden
		{
			get => _isHidden;
			internal set
			{
				if (!SetProperty(ref _isHidden, value)) return;
				OnPropertyChanged(nameof(HideLabel));
				OnPropertyChanged(nameof(IsEdited));
			}
		}

		public string HideLabel => IsHidden ? "Show layer" : "Hide layer";

		public bool IsEdited => IsHidden || Properties.Any(p => p.IsEdited);

		private bool _isSelected;

		public bool IsSelected
		{
			get => _isSelected;
			set => SetProperty(ref _isSelected, value);
		}

		/// <summary>Re-reads what the row shows after an edit or a rebuild.</summary>
		internal void Refresh()
		{
			RefreshPreview();
			OnPropertyChanged(nameof(IsEdited));
			OnPropertyChanged(nameof(FromText));
			OnPropertyChanged(nameof(About));
		}

		private void RefreshPreview()
		{
			var main = Properties.FirstOrDefault(p => p.Name is "Color" or "TextColor");
			Preview.Color = main is null ? Microsoft.UI.Colors.Transparent : main.NowColor;
		}
	}
}
