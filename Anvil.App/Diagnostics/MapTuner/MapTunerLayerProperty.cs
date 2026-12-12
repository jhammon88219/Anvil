using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Media;
using NativeMaps.Core.Styles;
using Windows.Foundation;
using Windows.UI;

namespace Anvil.Diagnostics
{
	/// <summary>
	/// One tunable property of one layer in the Map Tuner's layer editor (Color, Width, Opacity, TextSize, MinZoom and
	/// so on), held as text (MapTunerText). Its Kind picks the editor: colour, text box, switch, choice, or zoom stops.
	/// </summary>
	public sealed partial class MapTunerLayerProperty : ObservableObject
	{
		// The curve's drawing box, in pixels, and the zoom range it spans (the same numbers are in MapTunerWindow.xaml).
		public const double CurveWidth = 400;
		public const double CurveHeight = 72;
		private const double CurveMaxZoom = 24;

		internal MapTunerLayerProperty(MapTunerLayer owner, PropertyInfo property, MapTunerKind kind, string originalText)
		{
			Owner = owner;
			Property = property;
			Kind = kind;
			_originalText = originalText;
			_nowText = originalText;
			Preview = new SolidColorBrush(MapTunerPaletteValue.ToColor(originalText)); // data colour, not a theme brush
			Options = property.PropertyType.IsEnum ? Enum.GetNames(property.PropertyType) : Array.Empty<string>();
			SyncStops();
		}

		public MapTunerLayer Owner { get; }

		internal PropertyInfo Property { get; }

		internal MapTunerKind Kind { get; }

		public string Name => Property.Name;

		/// <summary>The property name in words: "GapWidth" reads "Gap width".</summary>
		public string Label
		{
			get
			{
				var name = Property.Name;
				var words = string.Concat(name.Select((ch, i) => i > 0 && char.IsUpper(ch) ? " " + char.ToLowerInvariant(ch) : ch.ToString()));
				return words;
			}
		}

		public bool IsColor => Kind is MapTunerKind.Color or MapTunerKind.OptionalColor;

		public bool IsText => Kind is MapTunerKind.Number or MapTunerKind.Font or MapTunerKind.Offset or MapTunerKind.Dashes;

		public bool IsBool => Kind == MapTunerKind.Bool;

		public bool IsEnum => Kind == MapTunerKind.Enum;

		public bool IsZoom => Kind == MapTunerKind.Zoom;

		public IReadOnlyList<string> Options { get; }

		private string _originalText;

		/// <summary>The value in the style as composed (palette edits included), before this layer's own edit.</summary>
		public string OriginalText
		{
			get => _originalText;
			internal set
			{
				if (!SetProperty(ref _originalText, value)) return;
				OnPropertyChanged(nameof(IsEdited));
				OnPropertyChanged(nameof(Note));
			}
		}

		private string _nowText;

		/// <summary>The value drawn now: this layer's edit, or the original.</summary>
		public string NowText
		{
			get => _nowText;
			internal set
			{
				if (!SetProperty(ref _nowText, value)) return;
				Preview.Color = MapTunerPaletteValue.ToColor(value);
				OnPropertyChanged(nameof(IsEdited));
				OnPropertyChanged(nameof(NowColor));
				OnPropertyChanged(nameof(NowBool));
				OnPropertyChanged(nameof(NowIndex));
				OnPropertyChanged(nameof(IsVarying));
				OnPropertyChanged(nameof(IsConstant));
				OnPropertyChanged(nameof(Note));
				SyncStops();
			}
		}

		public bool IsEdited => NowText != OriginalText;

		public SolidColorBrush Preview { get; }

		public Color NowColor => MapTunerPaletteValue.ToColor(NowText);

		public bool NowBool => NowText == "true";

		public int NowIndex => Array.IndexOf(Options.ToArray(), NowText);

		private string _paletteLink = "";

		/// <summary>The palette value this property comes from ("Highway"), or empty for an overlay's own value.</summary>
		public string PaletteLink
		{
			get => _paletteLink;
			internal set
			{
				if (SetProperty(ref _paletteLink, value)) OnPropertyChanged(nameof(Note));
			}
		}

		/// <summary>The grey line beside the editor: where the value comes from, and the edit if there is one.</summary>
		public string Note
		{
			get
			{
				var from = PaletteLink.Length > 0 ? "palette " + PaletteLink : Owner.IsBasemap ? "the theme" : "the overlay";
				if (IsEdited) return $"edited; from {from} it is {Shown(OriginalText)}";
				return "from " + from + (Hints.TryGetValue(Name, out var hint) ? "; " + hint : "");
			}
		}

		private static string Shown(string text) => text.Length == 0 ? "empty" : text.Replace("|", " | ", StringComparison.Ordinal);

		// What a value means, where the name alone doesn't say.
		private static readonly Dictionary<string, string> Hints = new(StringComparer.Ordinal)
		{
			["Width"] = "pixels",
			["GapWidth"] = "casings: pixels down the middle",
			["Dashes"] = "in line widths, e.g. 4, 3; empty is solid",
			["Opacity"] = "0 to 1",
			["Knockout"] = "replaces what is under it instead of blending",
			["HaloWidth"] = "pixels",
			["Padding"] = "pixels kept clear around it",
			["Offset"] = "pixels, x right, y down",
			["Spacing"] = "pixels between repeats on a line",
			["MaxAngle"] = "degrees a line label may bend",
			["AllowOverlap"] = "always placed, never keeps others out",
			["MinZoom"] = "draws from this zoom",
			["MaxZoom"] = "stops at this zoom",
			["DrawsAboveLabels"] = "drawn after the labels",
			["Font"] = "Noto Sans Regular, Medium or Italic",
			["TextSize"] = "pixels",
			["Radius"] = "pixels",
			["StrokeWidth"] = "pixels",
		};

		// ----- Zoom values -----

		/// <summary>A zoom value with stops (base|zoom:value,...), not a constant.</summary>
		public bool IsVarying => IsZoom && NowText.Contains('|');

		public bool IsConstant => IsZoom && !NowText.Contains('|');

		/// <summary>The stops as editable rows (empty for a constant).</summary>
		public ObservableCollection<MapTunerStop> Stops { get; } = new();

		private string _baseText = "1";

		/// <summary>The curve's base: 1 is linear, above 1 grows faster toward each next stop.</summary>
		public string BaseText
		{
			get => _baseText;
			set => SetProperty(ref _baseText, value);
		}

		private Point[] _curvePoints = [];

		/// <summary>The value against zoom 0 to 24, in the curve box (computed geometry; the Polyline is in the XAML).
		/// Plain points, not a PointCollection: a PointCollection can belong to one Polyline only, and the same layer's
		/// editor can be built twice (its home group and the Picked group), so each Polyline gets its own collection from
		/// MapTunerWindow.Curve.</summary>
		public Point[] CurvePoints
		{
			get => _curvePoints;
			private set => SetProperty(ref _curvePoints, value);
		}

		private double _nowX;

		/// <summary>Where the map's zoom falls across the curve box.</summary>
		public double NowX
		{
			get => _nowX;
			private set => SetProperty(ref _nowX, value);
		}

		private string _nowLabel = "";

		/// <summary>"1.32 at z8.4": the value at the map's zoom.</summary>
		public string NowLabel
		{
			get => _nowLabel;
			private set => SetProperty(ref _nowLabel, value);
		}

		private string _rangeLabel = "";

		/// <summary>"0 to 15": the curve box's value range.</summary>
		public string RangeLabel
		{
			get => _rangeLabel;
			private set => SetProperty(ref _rangeLabel, value);
		}

		/// <summary>Rewrites the stop rows from NowText (after an edit, a reset, or a refused edit).</summary>
		internal void SyncStops()
		{
			if (!IsZoom) return;
			Stops.Clear();
			if (!MapTunerText.TryZoom(NowText, out var value) || value.IsConstant) return;
			BaseText = MapTunerText.Number(value.Base);
			foreach (var (z, v) in value.Stops) Stops.Add(new MapTunerStop(this, MapTunerText.Number(z), MapTunerText.Number(v)));
		}

		/// <summary>The stop rows and base as one zoom value's text; null when a row doesn't parse.</summary>
		internal string? StopsText()
		{
			var parts = new List<string>();
			foreach (var stop in Stops)
			{
				if (!MapTunerText.TryNumber(stop.ZoomText, out var z) || !MapTunerText.TryNumber(stop.ValueText, out var v)) return null;
				parts.Add(MapTunerText.Number(z) + ":" + MapTunerText.Number(v));
			}
			if (!MapTunerText.TryNumber(BaseText, out var b)) return null;
			return parts.Count == 0 ? null : MapTunerText.Number(b) + "|" + string.Join(",", parts);
		}

		/// <summary>Redraws the curve and the zoom marker. Only the selected layer's are kept current (cheap enough then).</summary>
		internal void UpdateCurve(double zoom)
		{
			if (!IsZoom || !MapTunerText.TryZoom(NowText, out var value)) return;
			var samples = new List<(double Z, double V)>();
			for (double z = 0; z <= CurveMaxZoom; z += 0.25) samples.Add((z, value.Evaluate(z)));
			var low = Math.Min(0, samples.Min(s => s.V));
			var high = Math.Max(samples.Max(s => s.V), low + 0.001);
			// Computed geometry: the curve's points come from the value, so they are made here; the Polyline is in XAML.
			CurvePoints = samples
				.Select(s => new Point(s.Z / CurveMaxZoom * CurveWidth, CurveHeight - 4 - (s.V - low) / (high - low) * (CurveHeight - 8)))
				.ToArray();
			NowX = Math.Clamp(zoom / CurveMaxZoom * CurveWidth, 0, CurveWidth);
			NowLabel = $"{MapTunerText.Number(value.Evaluate(zoom))} at z{zoom:0.0}";
			RangeLabel = $"{MapTunerText.Number(low)} to {MapTunerText.Number(high)}";
		}

		/// <summary>The value at <paramref name="zoom"/> as a number's text (for "Make constant").</summary>
		internal string ValueAt(double zoom) =>
			MapTunerText.TryZoom(NowText, out var value) ? MapTunerText.Number(value.Evaluate(zoom)) : NowText;
	}
}
