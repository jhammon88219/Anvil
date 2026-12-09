using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;

namespace Anvil.Converters
{
	/// <summary>
	/// Converts a "#RRGGBB" (or "#AARRGGBB") hex string to a <see cref="SolidColorBrush"/>. Malformed input
	/// degrades to transparent (never throws).
	/// </summary>
	/// <remarks>
	/// TWO consumers, and they are unrelated: the SPC outlook legend swatches (whose colors come straight
	/// from the outlook GeoJSON's official SPC <c>fill</c>/<c>stroke</c> values - data), and the dev style
	/// editor's colour swatches (basemap chrome being edited by hand). Both just need hex to brush.
	/// Important: A CONVERTER rather than an x:Bind function because both call sites are inside a
	/// <c>DataTemplate</c>, where a function path resolves against the template's <c>x:DataType</c> rather
	/// than the page - and the style editor's row type lives in Anvil.Core, which cannot return a WinUI
	/// <c>Brush</c> at all. Important: The XAML compiler reports that mistake as a generic internal error
	/// ("Could not find any resources appropriate for the specified culture"), so it is worth recognising
	/// rather than chasing elsewhere.
	/// </remarks>
	public sealed class HexToBrushConverter : IValueConverter
	{
		// ONE BRUSH PER COLOUR, shared: the native map's ~200 radar-site keys bind four inks each, and a new brush per
		// binding was ~800 brushes at startup and again on every status pass. Nothing changes a converted brush, so
		// sharing is safe. Per instance, so each brush stays on the UI thread of the dictionary that made it.
		private readonly Dictionary<string, SolidColorBrush> _brushes = new(StringComparer.OrdinalIgnoreCase);

		public object Convert(object value, Type targetType, object parameter, string language)
		{
			var hex = value as string ?? "";
			if (!_brushes.TryGetValue(hex, out var brush))
			{
				brush = new SolidColorBrush(ColorUtil.FromHex(hex));
				_brushes[hex] = brush;
			}
			return brush;
		}

		public object ConvertBack(object value, Type targetType, object parameter, string language) =>
			throw new NotSupportedException();
	}
}
