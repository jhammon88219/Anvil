using System;
using System.Collections.Generic;
using System.Linq;
using NativeMaps.Core.Styles.StyleLayers;

namespace NativeMaps.Core.Styles
{
	/// <summary>A complete map look: an ordered list of style layers, drawn bottom to top.</summary>
	public sealed class MapStyle
	{
		private readonly StyleLayer[] _layers;

		public MapStyle(string name, IEnumerable<StyleLayer> layers)
		{
			ArgumentNullException.ThrowIfNull(layers);
			Name = name;
			_layers = layers.ToArray();
			var duplicate = _layers.GroupBy(l => l.Id).FirstOrDefault(g => g.Count() > 1);
			if (duplicate != null)
				throw new ArgumentException($"Two style layers share the id \"{duplicate.Key}\".", nameof(layers));
		}

		public string Name { get; }

		public IReadOnlyList<StyleLayer> Layers => _layers;
	}
}
