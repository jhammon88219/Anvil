using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using NativeMaps.Core.Tiles;

namespace NativeMaps.Core.Sources
{
	/// <summary>
	/// The parts of a TileJSON document (https://github.com/mapbox/tilejson-spec) a map needs to fetch tiles: the
	/// <c>{z}/{x}/{y}</c> address templates and the zoom range. Tile servers such as the Protomaps API describe their
	/// tilesets this way, so a map can be pointed at one URL and learn the rest.
	/// </summary>
	public sealed record TileJson(IReadOnlyList<string> Tiles, int MinZoom, int MaxZoom, string? Attribution)
	{
		// The spec's defaults when a document leaves the zoom range out.
		private const int DefaultMinZoom = 0;
		private const int DefaultMaxZoom = 30;

		/// <summary>Reads a TileJSON document.</summary>
		/// <param name="json">The document's text.</param>
		/// <param name="baseUri">Where the document came from. Tile addresses written relative to it are made absolute.</param>
		/// <exception cref="InvalidDataException">The text is not JSON, or it lists no tile addresses.</exception>
		public static TileJson Parse(string json, Uri? baseUri = null)
		{
			JsonDocument document;
			try
			{
				document = JsonDocument.Parse(json);
			}
			catch (JsonException ex)
			{
				throw new InvalidDataException("The TileJSON document is not valid JSON.", ex);
			}

			using (document)
			{
				var root = document.RootElement;
				if (root.ValueKind != JsonValueKind.Object)
					throw new InvalidDataException("The TileJSON document is not a JSON object.");

				var tiles = new List<string>();
				if (root.TryGetProperty("tiles", out var tilesElement) && tilesElement.ValueKind == JsonValueKind.Array)
				{
					foreach (var item in tilesElement.EnumerateArray())
					{
						if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
							tiles.Add(Absolute(item.GetString()!, baseUri));
					}
				}
				if (tiles.Count == 0)
					throw new InvalidDataException("The TileJSON document lists no tile addresses.");

				var minZoom = Math.Clamp(ReadInt(root, "minzoom", DefaultMinZoom), 0, TileCoord.MaxZoom);
				var maxZoom = Math.Clamp(ReadInt(root, "maxzoom", DefaultMaxZoom), minZoom, TileCoord.MaxZoom);
				var attribution = root.TryGetProperty("attribution", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString() : null;
				return new TileJson(tiles, minZoom, maxZoom, attribution);
			}
		}

		private static int ReadInt(JsonElement root, string name, int fallback) =>
			root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number)
				? (int)Math.Round(number)
				: fallback;

		// Joined by hand rather than with Uri, which would escape the template's {z}/{x}/{y} braces.
		private static string Absolute(string address, Uri? baseUri)
		{
			if (baseUri is null || address.Contains("://", StringComparison.Ordinal))
				return address;
			var origin = baseUri.GetLeftPart(UriPartial.Authority);
			if (address.StartsWith('/'))
				return origin + address;
			var path = baseUri.AbsolutePath;
			return origin + path[..(path.LastIndexOf('/') + 1)] + address;
		}
	}
}
