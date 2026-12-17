using System;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Anvil.Services
{
	/// <summary>
	/// NATIVE-MAP (bolt-on): what the map PAGE has been told about the SPC outlook (outlook.js), kept in C# so the native
	/// map draws the same (MapOverlayOutlook). <see cref="MapService"/> updates it in the same calls that send
	/// the page showOutlook, clearOutlook, setOutlookOpacity and setOutlookHatching, so both outlook
	/// sections (ForeCast and PastCast) feed both maps.
	/// </summary>
	public sealed class MapOutlookMirror : ObservableObject
	{
		private string? _url;
		private double _opacity = 0.05;
		private bool _hatchingVisible = true;
		private double _hatchOpacity = 1;

		/// <summary>Runs a change on the UI thread; null runs it at once (tests).</summary>
		public Action<Action>? Post { get; set; }

		/// <summary>
		/// The outlook file drawn (the page's virtual-host URL), or null when none is. Raised on every show, even of the same
		/// URL: a refresh rewrites the same file.
		/// </summary>
		public string? Url => _url;

		/// <summary>The probability fills' opacity (the section's slider).</summary>
		public double Opacity { get => _opacity; private set => SetProperty(ref _opacity, value); }

		/// <summary>Whether the intensity (CIG) hatching and its outline are drawn (the legend's Show box).</summary>
		public bool HatchingVisible { get => _hatchingVisible; private set => SetProperty(ref _hatchingVisible, value); }

		/// <summary>The hatching's opacity (the legend's slider).</summary>
		public double HatchOpacity { get => _hatchOpacity; private set => SetProperty(ref _hatchOpacity, value); }

		public void Show(string url) => Run(() =>
		{
			_url = url;
			OnPropertyChanged(nameof(Url));
		});

		public void Clear() => Run(() =>
		{
			_url = null;
			OnPropertyChanged(nameof(Url));
		});

		public void SetOpacity(double opacity) => Run(() => Opacity = opacity);

		public void SetHatching(bool visible, double opacity) => Run(() =>
		{
			HatchingVisible = visible;
			HatchOpacity = opacity;
		});

		private void Run(Action change)
		{
			if (Post is { } post) post(change);
			else change();
		}
	}
}
