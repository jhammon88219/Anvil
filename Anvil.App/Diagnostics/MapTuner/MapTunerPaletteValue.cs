using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Media;
using NativeMaps.Core.Styles;
using Windows.UI;

namespace Anvil.Diagnostics
{
	/// <summary>
	/// One row of the Map Tuner's Palette mode: one value of the basemap's ProtomapsPalette (a colour, an optional colour
	/// that can be switched off, or a width), by its path ("Water", "Landcover.Forest").
	/// </summary>
	public sealed partial class MapTunerPaletteValue : ObservableObject
	{
		internal MapTunerPaletteValue(string path, string group, MapTunerKind kind, PropertyInfo property, string originalText)
		{
			Path = path;
			Group = group;
			Kind = kind;
			Property = property;
			OriginalText = originalText;
			_nowText = originalText;
			Preview = new SolidColorBrush(ToColor(originalText)); // the row's own swatch (data colour, not a theme brush)
			OriginalPreview = new SolidColorBrush(ToColor(originalText));
		}

		/// <summary>The palette property, dotted for the land cover's ("Landcover.Forest").</summary>
		public string Path { get; }

		public string Group { get; }

		internal MapTunerKind Kind { get; }

		internal PropertyInfo Property { get; }

		public bool IsColor => Kind is MapTunerKind.Color or MapTunerKind.OptionalColor;

		public bool IsOptional => Kind == MapTunerKind.OptionalColor;

		public bool IsNumber => Kind == MapTunerKind.Number;

		/// <summary>The built-in palette's value, as text (see MapTunerText).</summary>
		public string OriginalText { get; }

		public SolidColorBrush Preview { get; }

		public SolidColorBrush OriginalPreview { get; }

		private string _nowText;

		/// <summary>The value now: the saved edit, or the original.</summary>
		public string NowText
		{
			get => _nowText;
			set
			{
				if (!SetProperty(ref _nowText, value)) return;
				Preview.Color = ToColor(value);
				OnPropertyChanged(nameof(IsEdited));
				OnPropertyChanged(nameof(IsOn));
				OnPropertyChanged(nameof(NowColor));
				OnPropertyChanged(nameof(NowNumber));
				OnPropertyChanged(nameof(ShowsColorEditor));
			}
		}

		public bool IsEdited => NowText != OriginalText;

		/// <summary>For an optional colour: whether it is on (not "none"). Always true for the others.</summary>
		public bool IsOn => NowText != MapTunerText.None;

		/// <summary>The colour field shows for a colour that is on.</summary>
		public bool ShowsColorEditor => IsColor && IsOn;

		public Color NowColor => ToColor(NowText);

		public double NowNumber => MapTunerText.TryNumber(NowText, out var d) ? d : 0;

		private string _usedByText = "";

		/// <summary>The layers this value feeds, for the row and the editor ("roads_highway, roads_bridges_highway").</summary>
		public string UsedByText
		{
			get => _usedByText;
			set => SetProperty(ref _usedByText, value);
		}

		private string _usedByCount = "";

		/// <summary>The row's short form: "3 layers".</summary>
		public string UsedByCount
		{
			get => _usedByCount;
			set => SetProperty(ref _usedByCount, value);
		}

		private bool _isSelected;

		public bool IsSelected
		{
			get => _isSelected;
			set => SetProperty(ref _isSelected, value);
		}

		/// <summary>A colour's text as a XAML colour; transparent for "none" and for numbers.</summary>
		internal static Color ToColor(string text)
		{
			if (!MapTunerText.TryColor(text, out var c)) return Color.FromArgb(0, 0, 0, 0);
			return ToColor(c);
		}

		internal static Color ToColor(ColorRgba c) => Color.FromArgb(
			(byte)System.Math.Round(c.A * 255), (byte)System.Math.Round(c.R * 255),
			(byte)System.Math.Round(c.G * 255), (byte)System.Math.Round(c.B * 255));

		internal static string ToText(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}{c.A:X2}";
	}
}
