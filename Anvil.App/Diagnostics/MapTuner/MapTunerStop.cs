using CommunityToolkit.Mvvm.ComponentModel;

namespace Anvil.Diagnostics
{
	/// <summary>One (zoom, value) stop of a zoom-varying value in the Map Tuner's stops editor, as text.</summary>
	public sealed partial class MapTunerStop : ObservableObject
	{
		public MapTunerStop(MapTunerLayerProperty owner, string zoom, string value)
		{
			Owner = owner;
			_zoomText = zoom;
			_valueText = value;
		}

		/// <summary>The property this stop belongs to (the editor's handlers reach the tuner through it).</summary>
		public MapTunerLayerProperty Owner { get; }

		private string _zoomText;

		public string ZoomText
		{
			get => _zoomText;
			set => SetProperty(ref _zoomText, value);
		}

		private string _valueText;

		public string ValueText
		{
			get => _valueText;
			set => SetProperty(ref _valueText, value);
		}
	}
}
