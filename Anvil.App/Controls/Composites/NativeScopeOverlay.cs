using CommunityToolkit.Mvvm.ComponentModel;

namespace Anvil.Controls.Composites
{
	/// <summary>
	/// NATIVE-MAP (bolt-on): what the native map's range-ring handle and range-ruler handles show (NativeMapHost.xaml's
	/// overlay), set by MainWindow.NativeMapScope.cs. Data only: where each handle is, its words, and its colours (the
	/// ink can be the user's Settings colour, so it is a value, not a theme resource).
	/// </summary>
	public sealed class NativeScopeOverlay : ObservableObject
	{
		private bool _handleShown, _rulerShown;
		private double _handleLongitude = double.NaN, _handleLatitude = double.NaN;
		private double _knobLongitude = double.NaN, _knobLatitude = double.NaN;
		private double _beadLongitude = double.NaN, _beadLatitude = double.NaN;
		private string _chipMain = "", _chipSub = "", _chipFaint = "", _chipNote = "";
		private double _knobSize = 32;
		private string _ink = "#E8EDF2", _casing = "#000000", _bead = "#4AA8FF";

		/// <summary>The distance labels' handle: whether it shows, and where (on the outer ring at the labels' bearing).</summary>
		public bool HandleShown { get => _handleShown; set => SetProperty(ref _handleShown, value); }
		public double HandleLongitude { get => _handleLongitude; set => SetProperty(ref _handleLongitude, value); }
		public double HandleLatitude { get => _handleLatitude; set => SetProperty(ref _handleLatitude, value); }

		/// <summary>The ruler's knob (the spoke's far end), bead (the measured point) and chip (its reading, at the bead).</summary>
		public bool RulerShown { get => _rulerShown; set => SetProperty(ref _rulerShown, value); }
		public double KnobLongitude { get => _knobLongitude; set => SetProperty(ref _knobLongitude, value); }
		public double KnobLatitude { get => _knobLatitude; set => SetProperty(ref _knobLatitude, value); }
		public double BeadLongitude { get => _beadLongitude; set => SetProperty(ref _beadLongitude, value); }
		public double BeadLatitude { get => _beadLatitude; set => SetProperty(ref _beadLatitude, value); }

		public string ChipMain { get => _chipMain; set => SetProperty(ref _chipMain, value); }
		public string ChipSub { get => _chipSub; set => SetProperty(ref _chipSub, value); }
		public string ChipFaint { get => _chipFaint; set => SetProperty(ref _chipFaint, value); }
		public string ChipNote { get => _chipNote; set => SetProperty(ref _chipNote, value); }

		/// <summary>Both knobs' size in pixels (Settings → Rings and Ruler → Knob size).</summary>
		public double KnobSize { get => _knobSize; set => SetProperty(ref _knobSize, value); }

		/// <summary>The knob discs' and bead ring's ink ("#RRGGBB"), the casing under them, and the bead's accent.</summary>
		public string Ink { get => _ink; set => SetProperty(ref _ink, value); }
		public string Casing { get => _casing; set => SetProperty(ref _casing, value); }
		public string Bead { get => _bead; set => SetProperty(ref _bead, value); }
	}
}
