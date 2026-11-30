using System;
using System.Collections.Generic;
using System.IO;

namespace NativeMaps.Core.Mvt
{
	/// <summary>
	/// Walks a feature's properties without allocating: each step reads the next key index and value index and looks
	/// them up in the layer. Use it with <c>foreach</c>; it cannot be stored, since it reads straight from the tile's bytes.
	/// </summary>
	public ref struct MvtPropertyEnumerator
	{
		private readonly MvtLayer _layer;
		private ProtobufReader _reader;

		internal MvtPropertyEnumerator(MvtLayer layer, ReadOnlySpan<byte> tags)
		{
			_layer = layer;
			_reader = new ProtobufReader(tags);
			Current = default;
		}

		public KeyValuePair<string, MvtValue> Current { get; private set; }

		public readonly MvtPropertyEnumerator GetEnumerator() => this;

		public bool MoveNext()
		{
			if (_reader.IsAtEnd)
				return false;
			var keyIndex = _reader.ReadVarint();
			if (_reader.IsAtEnd)
				throw new InvalidDataException($"A feature in layer \"{_layer.Name}\" has a property key with no value.");
			var valueIndex = _reader.ReadVarint();
			Current = new KeyValuePair<string, MvtValue>(_layer.GetKey(keyIndex), _layer.GetValue(valueIndex));
			return true;
		}
	}
}
