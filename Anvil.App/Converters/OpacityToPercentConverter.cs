using System;
using System.Globalization;
using Microsoft.UI.Xaml.Data;

namespace Anvil.Converters
{
	/// <summary>
	/// An opacity from 0 to 1 as "75%". For a Slider's ThumbToolTipValueConverter: the slider's own value bubble,
	/// shown only while the thumb is pressed or dragged, replaces the fixed percent readout beside the layer
	/// opacity sliders (the user's call, 2026-12-08, to narrow the docked sections).
	/// </summary>
	public sealed class OpacityToPercentConverter : IValueConverter
	{
		public object Convert(object value, Type targetType, object parameter, string language) =>
			value is double d ? Math.Round(d * 100).ToString("0", CultureInfo.InvariantCulture) + "%" : string.Empty;

		public object ConvertBack(object value, Type targetType, object parameter, string language) =>
			throw new NotSupportedException();
	}
}
