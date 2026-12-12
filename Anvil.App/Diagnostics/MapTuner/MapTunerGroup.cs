using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Anvil.Diagnostics
{
	/// <summary>
	/// One section of the Map Tuner's list: a title, an optional note, and its rows. A Palette-mode group holds palette
	/// values; a Layers-mode group holds layers (the other list is empty).
	/// </summary>
	public sealed partial class MapTunerGroup : ObservableObject
	{
		public MapTunerGroup(string title, string note, IReadOnlyList<MapTunerPaletteValue> values,
			IReadOnlyList<MapTunerLayer> layers, bool isExpanded)
		{
			Title = title;
			Note = note;
			Values = values;
			Layers = layers;
			_isExpanded = isExpanded;
		}

		public string Title { get; }

		/// <summary>A one-line note under the header, or empty.</summary>
		public string Note { get; }

		public bool HasNote => Note.Length > 0;

		public IReadOnlyList<MapTunerPaletteValue> Values { get; }

		public IReadOnlyList<MapTunerLayer> Layers { get; }

		/// <summary>The header's right-hand summary: "17 values, 2 edited" or "15 layers, 9 drawn, 1 edited".</summary>
		public string Summary
		{
			get
			{
				if (Values.Count > 0)
				{
					int editedValues = Values.Count(v => v.IsEdited);
					var text = Values.Count == 1 ? "1 value" : $"{Values.Count} values";
					return editedValues > 0 ? text + $", {editedValues} edited" : text;
				}
				int drawn = Layers.Count(l => l.IsDrawn);
				int edited = Layers.Count(l => l.IsEdited);
				var layers = (Layers.Count == 1 ? "1 layer" : $"{Layers.Count} layers") + $", {drawn} drawn";
				return edited > 0 ? layers + $", {edited} edited" : layers;
			}
		}

		private bool _isExpanded;

		public bool IsExpanded
		{
			get => _isExpanded;
			set => SetProperty(ref _isExpanded, value);
		}

		/// <summary>Re-reads the summary after an edit or a zoom change.</summary>
		public void RefreshSummary() => OnPropertyChanged(nameof(Summary));
	}
}
