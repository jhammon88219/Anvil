using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Anvil.ViewModels
{
	/// <summary>
	/// NATIVE-MAP (bolt-on, dev switch): which renderer draws the main map, MapLibre in the WebView or NativeMaps
	/// (the sibling repo's native C# renderer), plus what NativeMaps can draw of Anvil so far. Settings → Dev → Map engine.
	/// </summary>
	/// <remarks>
	/// The WebView map never goes away: NativeMaps is drawn OVER it while picked, so every overlay keeps its state and
	/// switching back is instant. MainWindow.NativeMap.cs hands the camera, the basemap theme and the map file across.
	/// Not saved: every launch starts on <see cref="DefaultEngineIndex"/>, NativeMaps in a Debug build (the user's call,
	/// 2026-11-30, so it needn't be switched every run) and always MapLibre in Release (the Dev tab is Debug-only, so a
	/// Release build can never pick NativeMaps).
	/// ⚠️ <see cref="Layers"/> is HAND-KEPT: tick a layer's <c>IsDrawn</c> in the same change that ports it.
	/// </remarks>
	public sealed class MapEngineViewModel : ObservableObject
	{
		/// <summary>The engine a launch starts on: NativeMaps (1) in Debug, MapLibre (0) in Release.</summary>
#if DEBUG
		public const int DefaultEngineIndex = 1;
#else
		public const int DefaultEngineIndex = 0;
#endif

		/// <summary>The engine segments, in <see cref="EngineIndex"/> order.</summary>
		public IReadOnlyList<string> EngineLabels { get; } = ["MapLibre (WebView)", "NativeMaps"];

		private int _engineIndex = DefaultEngineIndex;

		/// <summary>0 = MapLibre, 1 = NativeMaps.</summary>
		public int EngineIndex
		{
			get => _engineIndex;
			set
			{
				if (SetProperty(ref _engineIndex, value)) OnPropertyChanged(nameof(IsNativeMaps));
			}
		}

		/// <summary>NativeMaps is drawing the main map.</summary>
		public bool IsNativeMaps => _engineIndex == 1;

		private string _status = DefaultEngineIndex == 1 ? "Starting NativeMaps..." : "MapLibre is drawing the map.";

		/// <summary>One line on what the picked engine is drawing (set by the view as it hands the map across).</summary>
		public string Status
		{
			get => _status;
			set => SetProperty(ref _status, value);
		}

		/// <summary>Every layer Anvil draws, and whether NativeMaps draws it yet.</summary>
		public IReadOnlyList<MapEngineLayer> Layers { get; } =
		[
			new("Basemap + themes", true),
			new("Place + road labels", true),
			new("Radar: reflectivity, CC, ZDR, width (V2)", true),
			new("Radar: velocity, SRV, KDP", false),
			new("Rings + ruler", true),
			new("Radar site markers", true),
			new("SPC outlook", true),
			new("Watches", true),
			new("Warnings", true),
			new("Storm reports", true),
			new("Storm cells", true),
			new("Damage surveys", true),
			new("Meso discussions", true),
			new("Tropical", true),
			new("Model field", true),
			new("Past alerts", true),
			new("States + isolation", true),
			new("County names", true),
			new("Location + place pins", true),
			new("Double / Quad panes", true),
			new("Online tiles", true),
		];
	}

	/// <summary>One row of the Map engine coverage list.</summary>
	public sealed record MapEngineLayer(string Name, bool IsDrawn)
	{
		public bool IsNotDrawn => !IsDrawn;
	}
}
