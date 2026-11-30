using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;

namespace Anvil.Models
{
	/// <summary>
	/// What the native map needs to draw one model field frame (MainWindow.NativeMapModelField.cs): a port of the data
	/// side of model-field.js. The descriptor names the frame and mesh files and the encoding; this reads it, turns the
	/// encoding and ramp into 256 colours (one per code), reads the mesh's lon / lat lattice, and unpacks a frame's codes.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Important: REFLECTIVITY uses RADAR'S OWN table, as model-field.js does, so a forecast 50 dBZ is the same red as live
	/// radar's. The table lives in the page's radar-ramp-tables.js (reflectivity, bands16: the 16-level product's 5 to
	/// 75 dBZ by 5). That file is inside the sealed radar engine, so its values are COPIED here, read-only; if the radar's
	/// reflectivity colours ever change there, change <see cref="ReflectivityBands"/> too.
	/// </para>
	/// <para>The colour rule is radar-ramps.js rampColor for a banded ramp: a value takes the band it is in (the lower
	/// bound); below the first band it takes the first, above the last the last. Code 0 is "nothing" (transparent).</para>
	/// </remarks>
	public static class ModelFieldMap
	{
		/// <summary>One frame's description (ModelFieldFrames.DescriptorJson).</summary>
		public sealed record Descriptor(string Url, string MeshUrl, int Width, int Height, double Scale, double Offset, string Ramp,
			IReadOnlyList<(double Value, int R, int G, int B)> Stops);

		/// <summary>The mesh file: a lattice of (Columns + 1) x (Rows + 1) lon / lat points over a Width x Height grid.</summary>
		public sealed record Mesh(int Columns, int Rows, int Width, int Height, IReadOnlyList<(double Longitude, double Latitude)> Points);

		/// <summary>Radar's reflectivity bands (radar-ramp-tables.js, reflectivity / bands16): dBZ and colour.</summary>
		public static IReadOnlyList<(double Value, int R, int G, int B)> ReflectivityBands { get; } =
		[
			(5, 0x04, 0xE9, 0xE7), (10, 0x01, 0x9F, 0xF4), (15, 0x03, 0x00, 0xF4), (20, 0x02, 0xFD, 0x02),
			(25, 0x01, 0xC5, 0x01), (30, 0x00, 0x8E, 0x00), (35, 0xFD, 0xF8, 0x02), (40, 0xE5, 0xBC, 0x00),
			(45, 0xFD, 0x8B, 0x00), (50, 0xFD, 0x00, 0x00), (55, 0xD4, 0x00, 0x00), (60, 0xBC, 0x00, 0x00),
			(65, 0xF8, 0x00, 0xFD), (70, 0x98, 0x54, 0xC6), (75, 0xFD, 0xFD, 0xFD),
		];

		public static Descriptor ReadDescriptor(string json)
		{
			using var document = JsonDocument.Parse(json);
			var root = document.RootElement;
			var stops = new List<(double, int, int, int)>();
			if (root.TryGetProperty("stops", out var list) && list.ValueKind == JsonValueKind.Array)
			{
				foreach (var stop in list.EnumerateArray())
				{
					var color = stop.GetProperty("color").EnumerateArray().Select(c => c.GetInt32()).ToArray();
					stops.Add((stop.GetProperty("v").GetDouble(), color[0], color[1], color[2]));
				}
			}
			return new Descriptor(root.GetProperty("url").GetString() ?? "", root.GetProperty("mesh").GetString() ?? "",
				root.GetProperty("nx").GetInt32(), root.GetProperty("ny").GetInt32(),
				root.GetProperty("scale").GetDouble(), root.GetProperty("offset").GetDouble(),
				root.TryGetProperty("ramp", out var ramp) ? ramp.GetString() ?? "" : "", stops);
		}

		/// <summary>
		/// The 256 colours, one per code, as (R, G, B, A) bytes: code 0 transparent, each other code its value's band colour
		/// at (code - offset) / scale. No stops at all = every code transparent.
		/// </summary>
		public static (byte R, byte G, byte B, byte A)[] Palette(Descriptor descriptor)
		{
			var stops = descriptor.Ramp == ModelRamps.Reflectivity ? ReflectivityBands : descriptor.Stops;
			var palette = new (byte, byte, byte, byte)[256];
			if (stops.Count == 0 || descriptor.Scale == 0) return palette;
			for (var code = 1; code < 256; code++)
			{
				var value = (code - descriptor.Offset) / descriptor.Scale;
				var band = stops[0];
				foreach (var stop in stops)
				{
					if (value >= stop.Value) band = stop;
					else break;
				}
				palette[code] = ((byte)band.R, (byte)band.G, (byte)band.B, 255);
			}
			return palette;
		}

		public static Mesh ReadMesh(string json)
		{
			using var document = JsonDocument.Parse(json);
			var root = document.RootElement;
			var flat = root.GetProperty("lonlat").EnumerateArray().Select(v => v.GetDouble()).ToArray();
			var points = new (double, double)[flat.Length / 2];
			for (var i = 0; i < points.Length; i++)
				points[i] = (flat[i * 2], flat[i * 2 + 1]);
			return new Mesh(root.GetProperty("cols").GetInt32(), root.GetProperty("rows").GetInt32(),
				root.GetProperty("nx").GetInt32(), root.GetProperty("ny").GetInt32(), points);
		}

		/// <summary>A frame file's codes, inflated when gzip'd (its magic decides, as model-field.js), checked for size.</summary>
		public static byte[] ReadCodes(byte[] file, int count)
		{
			var codes = file;
			if (file.Length >= 2 && file[0] == 0x1f && file[1] == 0x8b)
			{
				using var input = new MemoryStream(file);
				using var gzip = new GZipStream(input, CompressionMode.Decompress);
				using var output = new MemoryStream(count);
				gzip.CopyTo(output);
				codes = output.ToArray();
			}
			if (codes.Length != count)
				throw new InvalidDataException($"The frame has {codes.Length} cells, expected {count}.");
			return codes;
		}
	}
}
