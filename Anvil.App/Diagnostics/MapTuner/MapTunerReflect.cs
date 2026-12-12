using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Styles.StyleLayers;

namespace Anvil.Diagnostics
{
	/// <summary>What kind of value a tuned property holds, which picks its editor.</summary>
	public enum MapTunerKind
	{
		Color,
		OptionalColor,
		Number,
		Zoom,
		Bool,
		Enum,
		Offset,
		Dashes,
		Font,
	}

	/// <summary>
	/// The Map Tuner's reflection over NativeMaps' style records (layers and the Protomaps palette): which properties can
	/// be tuned, reading them as text, and writing text into a COPY of the record.
	/// </summary>
	/// <remarks>
	/// Reflection rather than a hand-written list so every value a layer type has is tunable, including ones NativeMaps
	/// adds later. The records are immutable (init-only), so an edit clones the record (the compiler's clone method, which
	/// is what "with" uses) and sets the init property on the copy; the original is never touched.
	/// Left out on purpose: ids, sources, filters and the feature properties a layer reads (TextField, SortKey,
	/// RotationProperty), and icons, images and hatches, which have no text form.
	/// </remarks>
	internal static class MapTunerReflect
	{
		// Editors list a layer's properties in this order; anything not named comes after, by name.
		private static readonly string[] Order =
		[
			"Color", "TextColor", "Width", "Radius", "TextSize", "Opacity", "GapWidth", "Dashes", "Knockout",
			"HaloColor", "HaloWidth", "Font", "Uppercase", "Padding", "Anchor", "Offset", "Placement", "Spacing", "MaxAngle",
			"AllowOverlap", "StrokeColor", "StrokeWidth", "Alignment", "MinZoom", "MaxZoom", "DrawsAboveLabels",
		];

		private static readonly HashSet<string> Skipped = new(StringComparer.Ordinal)
		{
			"Id", "Source", "SourceLayer", "Filter", "TextField", "SortKey", "SortKeyFallback", "RotationProperty",
			"Icon", "Image", "Hatch", "EqualityContract",
		};

		private static readonly Dictionary<Type, List<(PropertyInfo Property, MapTunerKind Kind)>> LayerProps = new();

		/// <summary>The tunable properties of a layer type, in editor order.</summary>
		public static IReadOnlyList<(PropertyInfo Property, MapTunerKind Kind)> PropertiesOf(Type layerType)
		{
			if (LayerProps.TryGetValue(layerType, out var list)) return list;
			list = layerType.GetProperties(BindingFlags.Public | BindingFlags.Instance)
				.Where(p => p.CanRead && p.CanWrite && !Skipped.Contains(p.Name))
				.Select(p => (Property: p, Kind: KindOf(p)))
				.Where(x => x.Kind is not null)
				.Select(x => (x.Property, x.Kind!.Value))
				.OrderBy(x => Array.IndexOf(Order, x.Property.Name) is var i && i >= 0 ? i : Order.Length)
				.ThenBy(x => x.Property.Name, StringComparer.Ordinal)
				.ToList();
			LayerProps[layerType] = list;
			return list;
		}

		public static MapTunerKind? KindOf(PropertyInfo p)
		{
			var t = p.PropertyType;
			if (t == typeof(ColorRgba)) return MapTunerKind.Color;
			if (t == typeof(ColorRgba?)) return MapTunerKind.OptionalColor;
			if (t == typeof(ZoomValue)) return MapTunerKind.Zoom;
			if (t == typeof(double) || t == typeof(float)) return MapTunerKind.Number;
			if (t == typeof(bool)) return MapTunerKind.Bool;
			if (t.IsEnum) return MapTunerKind.Enum;
			if (t == typeof(Vector2)) return MapTunerKind.Offset;
			if (t == typeof(IReadOnlyList<float>)) return MapTunerKind.Dashes;
			if (t == typeof(string) && p.Name == "Font") return MapTunerKind.Font;
			return null;
		}

		public static string Read(object record, PropertyInfo p) => Format(p, p.GetValue(record));

		/// <summary>A value of the property's type as text (see MapTunerText).</summary>
		public static string Format(PropertyInfo p, object? value) => value switch
		{
			ColorRgba c => MapTunerText.Color(c),
			null when p.PropertyType == typeof(ColorRgba?) => MapTunerText.None,
			ZoomValue z => MapTunerText.Zoom(z),
			double d => MapTunerText.Number(d),
			float f => MapTunerText.Number(f),
			bool b => b ? "true" : "false",
			Enum e => e.ToString(),
			Vector2 v => MapTunerText.Offset(v),
			IReadOnlyList<float> dashes => MapTunerText.Dashes(dashes),
			null => "",
			var other => other.ToString() ?? "",
		};

		/// <summary>Parses <paramref name="text"/> for the property; false when it doesn't parse.</summary>
		public static bool TryParse(PropertyInfo p, string text, out object? value)
		{
			value = null;
			var t = p.PropertyType;
			if (t == typeof(ColorRgba))
			{
				if (!MapTunerText.TryColor(text, out var c)) return false;
				value = c;
				return true;
			}
			if (t == typeof(ColorRgba?))
			{
				if (text.Trim().Equals(MapTunerText.None, StringComparison.OrdinalIgnoreCase)) return true;
				if (!MapTunerText.TryColor(text, out var c)) return false;
				value = (ColorRgba?)c;
				return true;
			}
			if (t == typeof(ZoomValue))
			{
				if (!MapTunerText.TryZoom(text, out var z)) return false;
				value = z;
				return true;
			}
			if (t == typeof(double) || t == typeof(float))
			{
				if (!MapTunerText.TryNumber(text, out var d)) return false;
				value = t == typeof(float) ? (float)d : d;
				return true;
			}
			if (t == typeof(bool))
			{
				if (!bool.TryParse(text.Trim(), out var b)) return false;
				value = b;
				return true;
			}
			if (t.IsEnum)
			{
				if (!Enum.TryParse(t, text.Trim(), ignoreCase: true, out var e) || !Enum.IsDefined(t, e!)) return false;
				value = e;
				return true;
			}
			if (t == typeof(Vector2))
			{
				if (!MapTunerText.TryOffset(text, out var v)) return false;
				value = v;
				return true;
			}
			if (t == typeof(IReadOnlyList<float>))
			{
				if (!MapTunerText.TryDashes(text, out var dashes)) return false;
				value = dashes;
				return true;
			}
			if (t == typeof(string))
			{
				if (string.IsNullOrWhiteSpace(text)) return false;
				value = text.Trim();
				return true;
			}
			return false;
		}

		/// <summary>A shallow copy of a record (the compiler's clone, as "with" uses).</summary>
		public static T Clone<T>(T record) where T : class =>
			(T)record.GetType().GetMethod("<Clone>$")!.Invoke(record, null)!;

		/// <summary>Sets an init-only property on a record that is a fresh copy (never one shared with a style).</summary>
		public static void Write(object copy, PropertyInfo p, object? value) => p.SetValue(copy, value);

		/// <summary>The layer's main colour property: Color, else TextColor; null for a layer with neither.</summary>
		public static PropertyInfo? MainColor(StyleLayer layer)
		{
			var type = layer.GetType();
			var p = type.GetProperty("Color") ?? type.GetProperty("TextColor");
			return p?.PropertyType == typeof(ColorRgba) ? p : null;
		}

		/// <summary>Whether two layers draw differently in any tunable property (used to link palette values to layers).</summary>
		public static IEnumerable<string> DifferingProperties(StyleLayer a, StyleLayer b)
		{
			if (a.GetType() != b.GetType()) yield break;
			foreach (var (p, _) in PropertiesOf(a.GetType()))
			{
				if (Read(a, p) != Read(b, p)) yield return p.Name;
			}
		}
	}
}
