using CommunityToolkit.Mvvm.ComponentModel;

namespace Anvil.ViewModels
{
	/// <summary>
	/// The map's one status line: what NativeMaps is drawing (the basemap file or online tiles), or why it can't.
	/// Set by MainWindow.NativeMap.cs; shown on Settings -> Dev -> Map.
	/// </summary>
	/// <remarks>
	/// This used to be the dev switch between MapLibre in a WebView and NativeMaps. The WebView page was archived with
	/// radar engine V1 (2026-12-04, Archive/RadarEngineV1), so NativeMaps is the only map and only the status is left.
	/// </remarks>
	public sealed class MapEngineViewModel : ObservableObject
	{
		private string _status = "Starting NativeMaps...";

		/// <summary>One line on what the map is drawing (set by the view as it opens the basemap).</summary>
		public string Status
		{
			get => _status;
			set => SetProperty(ref _status, value);
		}
	}
}
