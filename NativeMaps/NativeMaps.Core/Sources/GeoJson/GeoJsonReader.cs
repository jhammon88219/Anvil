using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using NativeMaps.Core.Cameras;
using NativeMaps.Core.Mvt;

namespace NativeMaps.Core.Sources.GeoJson
{
	/// <summary>
	/// Reads GeoJSON (RFC 7946) into <see cref="GeoJsonShape"/>s: a FeatureCollection, a single Feature, or a bare
	/// geometry. Every geometry type is understood, GeometryCollection included.
	/// </summary>
	/// <remarks>
	/// Lenient where real data is untidy: a feature with no geometry is skipped, a polygon ring may or may not repeat its
	/// first point, and rings of fewer than three points or lines of fewer than two are dropped. Property values that are
	/// objects or arrays are kept as their JSON text; nulls are left out, as a vector tile has no null.
	/// </remarks>
	internal static class GeoJsonReader
	{
		/// <exception cref="InvalidDataException">The text is not JSON, or not GeoJSON.</exception>
		public static List<GeoJsonShape> Read(ReadOnlyMemory<byte> utf8)
		{
			try
			{
				using var document = JsonDocument.Parse(utf8);
				var shapes = new List<GeoJsonShape>();
				ReadObject(document.RootElement, shapes);
				return shapes;
			}
			catch (JsonException exception)
			{
				throw new InvalidDataException("The GeoJSON is not valid JSON: " + exception.Message, exception);
			}
		}

		private static void ReadObject(JsonElement root, List<GeoJsonShape> shapes)
		{
			if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("type", out var typeElement))
				throw new InvalidDataException("GeoJSON must be an object with a \"type\".");
			switch (typeElement.GetString())
			{
				case "FeatureCollection":
					if (root.TryGetProperty("features", out var features) && features.ValueKind == JsonValueKind.Array)
					{
						foreach (var feature in features.EnumerateArray())
							ReadFeature(feature, shapes);
					}
					break;
				case "Feature":
					ReadFeature(root, shapes);
					break;
				default:
					ReadGeometry(root, [], shapes);
					break;
			}
		}

		private static void ReadFeature(JsonElement feature, List<GeoJsonShape> shapes)
		{
			if (feature.ValueKind != JsonValueKind.Object
				|| !feature.TryGetProperty("geometry", out var geometry) || geometry.ValueKind != JsonValueKind.Object)
				return;
			var properties = new List<KeyValuePair<string, object>>();
			if (feature.TryGetProperty("properties", out var props) && props.ValueKind == JsonValueKind.Object)
			{
				foreach (var property in props.EnumerateObject())
				{
					if (ValueOf(property.Value) is { } value)
						properties.Add(new(property.Name, value));
				}
			}
			ReadGeometry(geometry, properties.ToArray(), shapes);
		}

		// Numbers that are whole stay whole (so a label shows "3", not "3.0"); everything else is a double. The cast to
		// object matters: without it "long or double" quietly becomes double.
		private static object? ValueOf(JsonElement value) => value.ValueKind switch
		{
			JsonValueKind.String => value.GetString(),
			JsonValueKind.Number => value.TryGetInt64(out var whole) ? (object)whole : value.GetDouble(),
			JsonValueKind.True => true,
			JsonValueKind.False => false,
			JsonValueKind.Object or JsonValueKind.Array => value.GetRawText(),
			_ => null,
		};

		private static void ReadGeometry(JsonElement geometry, KeyValuePair<string, object>[] properties, List<GeoJsonShape> shapes)
		{
			if (!geometry.TryGetProperty("type", out var typeElement))
				throw new InvalidDataException("A GeoJSON geometry has no \"type\".");
			var type = typeElement.GetString();
			if (type == "GeometryCollection")
			{
				if (geometry.TryGetProperty("geometries", out var geometries) && geometries.ValueKind == JsonValueKind.Array)
				{
					foreach (var child in geometries.EnumerateArray())
						ReadGeometry(child, properties, shapes);
				}
				return;
			}
			if (!geometry.TryGetProperty("coordinates", out var coordinates) || coordinates.ValueKind != JsonValueKind.Array)
				return;

			var parts = new List<double[]>();
			var outer = new List<bool>();
			MvtGeometryType kind;
			switch (type)
			{
				case "Point":
					kind = MvtGeometryType.Point;
					parts.Add(Position(coordinates));
					break;
				case "MultiPoint":
					kind = MvtGeometryType.Point;
					parts.Add(Positions(coordinates, closedRing: false));
					break;
				case "LineString":
					kind = MvtGeometryType.LineString;
					AddLine(parts, coordinates);
					break;
				case "MultiLineString":
					kind = MvtGeometryType.LineString;
					foreach (var line in coordinates.EnumerateArray())
						AddLine(parts, line);
					break;
				case "Polygon":
					kind = MvtGeometryType.Polygon;
					AddPolygon(parts, outer, coordinates);
					break;
				case "MultiPolygon":
					kind = MvtGeometryType.Polygon;
					foreach (var polygon in coordinates.EnumerateArray())
						AddPolygon(parts, outer, polygon);
					break;
				default:
					throw new InvalidDataException($"\"{type}\" is not a GeoJSON geometry type.");
			}
			if (parts.Count == 0 || parts[0].Length == 0)
				return;

			double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
			foreach (var part in parts)
			{
				for (var i = 0; i < part.Length; i += 2)
				{
					minX = Math.Min(minX, part[i]);
					maxX = Math.Max(maxX, part[i]);
					minY = Math.Min(minY, part[i + 1]);
					maxY = Math.Max(maxY, part[i + 1]);
				}
			}
			shapes.Add(new GeoJsonShape(kind, parts.ToArray(), kind == MvtGeometryType.Polygon ? outer.ToArray() : null,
				properties, minX, minY, maxX, maxY));
		}

		private static void AddLine(List<double[]> parts, JsonElement line)
		{
			var points = Positions(line, closedRing: false);
			if (points.Length >= 4)
				parts.Add(points);
		}

		// The first ring is the outer one, the rest are holes. A polygon whose outer ring is too small is dropped whole.
		private static void AddPolygon(List<double[]> parts, List<bool> outer, JsonElement polygon)
		{
			var first = true;
			foreach (var ring in polygon.EnumerateArray())
			{
				var points = Positions(ring, closedRing: true);
				if (points.Length < 6)
				{
					if (first)
						return;
					continue;
				}
				parts.Add(points);
				outer.Add(first);
				first = false;
			}
		}

		private static double[] Positions(JsonElement positions, bool closedRing)
		{
			var count = positions.GetArrayLength();
			var result = new List<double>(count * 2);
			foreach (var position in positions.EnumerateArray())
				result.AddRange(Position(position));
			// GeoJSON rings repeat the first point at the end; tile rings close implicitly.
			if (closedRing && result.Count >= 4 && result[0] == result[^2] && result[1] == result[^1])
				result.RemoveRange(result.Count - 2, 2);
			return result.ToArray();
		}

		private static double[] Position(JsonElement position)
		{
			if (position.ValueKind != JsonValueKind.Array || position.GetArrayLength() < 2)
				throw new InvalidDataException("A GeoJSON position must be an array of at least two numbers.");
			var world = WebMercator.ToWorld(new GeoPoint(position[0].GetDouble(), position[1].GetDouble()));
			return [world.X, world.Y];
		}
	}
}
