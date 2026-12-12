using System;
using System.Collections.Generic;
using System.Linq;

namespace NativeMaps.Core.Styles
{
	/// <summary>
	/// A style number that can change with zoom, such as a road that widens as you zoom in. Either a constant, or a
	/// list of (zoom, value) stops with smooth interpolation between them; before the first stop the first value holds,
	/// after the last the last one does.
	/// </summary>
	/// <remarks>
	/// With a base of 1 the interpolation is linear. With a base above 1 (MapLibre's "exponential" interpolation) the
	/// value grows slowly at first and faster toward the next stop, which matches how the map's scale doubles with each
	/// zoom step; road widths usually use a base of about 1.5.
	/// </remarks>
	public sealed class ZoomValue
	{
		private readonly (double Zoom, double Value)[] _stops;
		private readonly double _base;

		private ZoomValue((double Zoom, double Value)[] stops, double exponentialBase)
		{
			_stops = stops;
			_base = exponentialBase;
		}

		public bool IsConstant => _stops.Length == 1;

		/// <summary>The (zoom, value) stops, lowest zoom first; a constant has one stop.</summary>
		public IReadOnlyList<(double Zoom, double Value)> Stops => _stops;

		/// <summary>The interpolation base: 1 is linear, above 1 grows faster toward each next stop.</summary>
		public double Base => _base;

		public static ZoomValue Constant(double value) => new([(0, value)], 1);

		public static ZoomValue Linear(params (double Zoom, double Value)[] stops) => Exponential(1, stops);

		public static ZoomValue Exponential(double exponentialBase, params (double Zoom, double Value)[] stops)
		{
			if (!(exponentialBase > 0))
				throw new ArgumentOutOfRangeException(nameof(exponentialBase), "The base must be positive.");
			if (stops is null || stops.Length == 0)
				throw new ArgumentException("At least one stop is needed.", nameof(stops));
			for (var i = 1; i < stops.Length; i++)
			{
				if (!(stops[i].Zoom > stops[i - 1].Zoom))
					throw new ArgumentException("Stop zooms must increase.", nameof(stops));
			}
			return new ZoomValue(stops.ToArray(), exponentialBase);
		}

		public static implicit operator ZoomValue(double value) => Constant(value);

		public double Evaluate(double zoom)
		{
			if (zoom <= _stops[0].Zoom)
				return _stops[0].Value;
			if (zoom >= _stops[^1].Zoom)
				return _stops[^1].Value;

			var upper = 1;
			while (_stops[upper].Zoom < zoom)
				upper++;
			var (z0, v0) = _stops[upper - 1];
			var (z1, v1) = _stops[upper];

			var t = _base == 1
				? (zoom - z0) / (z1 - z0)
				: (Math.Pow(_base, zoom - z0) - 1) / (Math.Pow(_base, z1 - z0) - 1);
			return v0 + (v1 - v0) * t;
		}
	}
}
