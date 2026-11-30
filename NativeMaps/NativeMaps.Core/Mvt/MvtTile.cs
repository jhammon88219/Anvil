using System;
using System.Collections.Generic;
using System.IO;

namespace NativeMaps.Core.Mvt
{
	/// <summary>
	/// A decoded Mapbox Vector Tile (spec 2.1): a list of named layers, each holding features.
	/// </summary>
	/// <remarks>
	/// Parsing is lazy. <see cref="Parse"/> only finds the layers and their names; a layer's keys, values and feature
	/// list are read the first time anything in it is asked for, and a feature's geometry only when it is decoded.
	/// A renderer that draws three of ten layers pays for three. The tile keeps a reference to the bytes it was
	/// parsed from, so they must not be changed afterwards.
	/// </remarks>
	public sealed class MvtTile
	{
		private const int LayerField = 3;
		private const int LayerNameField = 1;

		private readonly MvtLayer[] _layers;

		private MvtTile(MvtLayer[] layers) => _layers = layers;

		public IReadOnlyList<MvtLayer> Layers => _layers;

		/// <summary>The layer with this name, or null.</summary>
		public MvtLayer? GetLayer(string name)
		{
			foreach (var layer in _layers)
			{
				if (layer.Name == name)
					return layer;
			}
			return null;
		}

		/// <exception cref="InvalidDataException">The bytes are not a valid vector tile.</exception>
		public static MvtTile Parse(ReadOnlyMemory<byte> data)
		{
			var layers = new List<MvtLayer>();
			var reader = new ProtobufReader(data.Span);
			while (reader.TryReadTag(out var field, out var wireType))
			{
				if (field == LayerField && wireType == WireType.LengthDelimited)
				{
					var (start, length) = reader.ReadLengthDelimitedRange();
					var layerData = data.Slice(start, length);
					layers.Add(new MvtLayer(ReadLayerName(layerData.Span), layerData));
				}
				else
				{
					reader.SkipField(wireType);
				}
			}
			return new MvtTile(layers.ToArray());
		}

		private static string ReadLayerName(ReadOnlySpan<byte> layer)
		{
			var reader = new ProtobufReader(layer);
			while (reader.TryReadTag(out var field, out var wireType))
			{
				if (field == LayerNameField && wireType == WireType.LengthDelimited)
					return reader.ReadString();
				reader.SkipField(wireType);
			}
			throw new InvalidDataException("A vector tile layer has no name.");
		}
	}
}
