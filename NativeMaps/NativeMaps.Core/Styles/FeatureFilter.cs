using System;
using System.Linq;
using NativeMaps.Core.Mvt;

namespace NativeMaps.Core.Styles
{
	/// <summary>How <see cref="FeatureFilter.Compare"/> compares a property with a number.</summary>
	public enum Comparison
	{
		Less,
		LessOrEqual,
		Greater,
		GreaterOrEqual,
	}

	/// <summary>
	/// Decides which features of a tile layer a style layer draws, by their properties and shape: for example
	/// "kind is highway and is_link is absent". Build one from the static helpers and combine with <see cref="All"/>,
	/// <see cref="Any"/> and <see cref="Not"/>.
	/// </summary>
	public abstract class FeatureFilter
	{
		public abstract bool Matches(in MvtFeature feature);

		/// <summary>The feature has the property, whatever its value.</summary>
		public static FeatureFilter Has(string key) => new HasFilter(key);

		/// <summary>The property is this string.</summary>
		public static FeatureFilter Is(string key, string value) => new IsFilter(key, MvtValue.FromString(value));

		/// <summary>The property is this number (any numeric encoding).</summary>
		public static FeatureFilter Is(string key, double value) => new IsFilter(key, MvtValue.FromDouble(value));

		public static FeatureFilter Is(string key, bool value) => new IsFilter(key, MvtValue.FromBool(value));

		/// <summary>The property is one of these strings.</summary>
		public static FeatureFilter IsAnyOf(string key, params string[] values) => new IsAnyOfFilter(key, values);

		/// <summary>The property is a number, and compares with <paramref name="value"/> as asked. A missing or non-numeric property never matches.</summary>
		public static FeatureFilter Compare(string key, Comparison comparison, double value) => new CompareFilter(key, comparison, value);

		public static FeatureFilter GeometryIs(MvtGeometryType geometryType) => new GeometryFilter(geometryType);

		public static FeatureFilter All(params FeatureFilter[] filters) => new AllFilter(filters);

		public static FeatureFilter Any(params FeatureFilter[] filters) => new AnyFilter(filters);

		public static FeatureFilter Not(FeatureFilter filter) => new NotFilter(filter);

		// Strings match strings, booleans match booleans, and numbers match numbers whatever encoding the tile used.
		private static bool ValuesMatch(MvtValue actual, MvtValue expected)
		{
			if (expected.TryGetString(out var expectedText))
				return actual.TryGetString(out var actualText) && actualText == expectedText;
			if (expected.TryGetBool(out var expectedBool))
				return actual.TryGetBool(out var actualBool) && actualBool == expectedBool;
			return expected.TryGetDouble(out var expectedNumber) && actual.TryGetDouble(out var actualNumber) && actualNumber == expectedNumber;
		}

		private sealed class HasFilter(string key) : FeatureFilter
		{
			public override bool Matches(in MvtFeature feature) => feature.TryGetProperty(key, out _);
		}

		private sealed class IsFilter(string key, MvtValue expected) : FeatureFilter
		{
			public override bool Matches(in MvtFeature feature) => feature.TryGetProperty(key, out var actual) && ValuesMatch(actual, expected);
		}

		private sealed class IsAnyOfFilter(string key, string[] values) : FeatureFilter
		{
			private readonly string[] _values = values.ToArray();

			public override bool Matches(in MvtFeature feature) =>
				feature.TryGetProperty(key, out var actual) && actual.TryGetString(out var text) && Array.IndexOf(_values, text) >= 0;
		}

		private sealed class CompareFilter(string key, Comparison comparison, double value) : FeatureFilter
		{
			public override bool Matches(in MvtFeature feature)
			{
				if (!feature.TryGetProperty(key, out var actual) || !actual.TryGetDouble(out var number))
					return false;
				return comparison switch
				{
					Comparison.Less => number < value,
					Comparison.LessOrEqual => number <= value,
					Comparison.Greater => number > value,
					Comparison.GreaterOrEqual => number >= value,
					_ => false,
				};
			}
		}

		private sealed class GeometryFilter(MvtGeometryType geometryType) : FeatureFilter
		{
			public override bool Matches(in MvtFeature feature) => feature.GeometryType == geometryType;
		}

		private sealed class AllFilter(FeatureFilter[] filters) : FeatureFilter
		{
			private readonly FeatureFilter[] _filters = filters.ToArray();

			public override bool Matches(in MvtFeature feature)
			{
				foreach (var filter in _filters)
				{
					if (!filter.Matches(feature))
						return false;
				}
				return true;
			}
		}

		private sealed class AnyFilter(FeatureFilter[] filters) : FeatureFilter
		{
			private readonly FeatureFilter[] _filters = filters.ToArray();

			public override bool Matches(in MvtFeature feature)
			{
				foreach (var filter in _filters)
				{
					if (filter.Matches(feature))
						return true;
				}
				return false;
			}
		}

		private sealed class NotFilter(FeatureFilter filter) : FeatureFilter
		{
			public override bool Matches(in MvtFeature feature) => !filter.Matches(feature);
		}
	}
}
