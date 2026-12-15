using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Anvil.Services
{
	/// <summary>
	/// NATIVE-MAP (bolt-on), RADAR ENGINE V2 (docs/radar-engine-v2-plan.md): what the map PAGE has been told about the
	/// radar loop, kept in C# so the native map draws the same frames (MapOverlayRadar). <see cref="MapService"/>
	/// updates it in the same calls that send the page radarBeginLoop, radarAddFrame, radarShowFrame, radarRemap,
	/// radarRetile, clearLevel2Radar, setRadarOpacity and setRadarProduct, so V1 (sealed) is not touched. Since cutover phase
	/// 5 it is also what the page is told again when it takes the radar back (MapService.SetRadarOnPageAsync), so it keeps
	/// every radar command's last state, the storm motion asked for and Inspect included.
	/// </summary>
	/// <remarks>
	/// Mirrors radar.js's loop bookkeeping (beginLoop / addFrame / showFrame / remap / clear): a frame is the URL of a
	/// cached tilt file at an index, the shown index is the scrubber's, and a remap moves URLs to new indices. A retile
	/// re-adds every index at the new tilt's URL, and until each lands the native view keeps what it shows (radar.js keeps
	/// its stale frames up the same way); <see cref="Retiled"/> records which indices were re-cut, for the readiness report.
	/// </remarks>
	public sealed class MapRadarMirror : ObservableObject
	{
		private readonly List<string?> _frames = new();
		private readonly string[] _products = Enumerable.Repeat("reflectivity", Models.PaneLayoutInfo.MaxPanes).ToArray();
		private (double Latitude, double Longitude)? _site;
		private int _shownIndex = -1;
		private double _opacity = 1;
		private int _loop;

		/// <summary>Runs a change on the UI thread; null runs it at once (tests).</summary>
		public Action<Action>? Post { get; set; }

		/// <summary>The loaded site's antenna, or null with no loop.</summary>
		public (double Latitude, double Longitude)? Site { get => _site; private set => SetProperty(ref _site, value); }

		/// <summary>Each frame's cached tilt URL by index (null = not added yet).</summary>
		public IReadOnlyList<string?> Frames => _frames;

		/// <summary>The frame the scrubber is on (-1 = none).</summary>
		public int ShownIndex { get => _shownIndex; private set => SetProperty(ref _shownIndex, value); }

		/// <summary>The shown frame's URL, or null when it has not been added.</summary>
		public string? ShownUrl => _shownIndex >= 0 && _shownIndex < _frames.Count ? _frames[_shownIndex] : null;

		public double Opacity { get => _opacity; private set => SetProperty(ref _opacity, value); }

		/// <summary>Each pane's product id ("reflectivity", "velocity", ...), by pane.</summary>
		public IReadOnlyList<string> PaneProducts => _products;

		// -- Higher tilts. Frames above are always the BASE tilt's; a pane on another one draws from its tilt's own files. --
		private readonly float?[] _paneTilts = new float?[Models.PaneLayoutInfo.MaxPanes];
		private readonly Dictionary<float, IReadOnlyList<string?>> _tiltFrames = new();

		/// <summary>Each pane's tilt, by pane; null = the base tilt, which draws <see cref="Frames"/>.</summary>
		public IReadOnlyList<float?> PaneTilts => _paneTilts;

		/// <summary>Each higher tilt's files by frame index: null = not here yet, "" = that frame's volume has no such cut.</summary>
		public IReadOnlyDictionary<float, IReadOnlyList<string?>> TiltFrames => _tiltFrames;

		/// <summary>The file <paramref name="tilt"/> draws at a frame index: null = not here yet, "" = nothing to draw.</summary>
		public string? UrlAt(float? tilt, int index)
		{
			var frames = tilt is { } angle ? _tiltFrames.GetValueOrDefault(angle) : _frames;
			return frames is not null && index >= 0 && index < frames.Count ? frames[index] : null;
		}

		/// <summary>Whether the loop, or a higher tilt of it, still holds this file.</summary>
		public bool Holds(string url) => _frames.Contains(url) || _tiltFrames.Values.Any(frames => frames.Contains(url));

		public void SetPaneTilt(int pane, float? tilt) => Run(() =>
		{
			if (pane < 0 || pane >= _paneTilts.Length || _paneTilts[pane] == tilt)
				return;
			_paneTilts[pane] = tilt;
			OnPropertyChanged(nameof(PaneTilts));
		});

		/// <summary>A higher tilt's files by frame index; an empty list lets the tilt go.</summary>
		public void SetTiltFrames(float tilt, IReadOnlyList<string?> urls) => Run(() =>
		{
			if (urls.Count == 0)
			{
				if (!_tiltFrames.Remove(tilt))
					return;
			}
			else if (_tiltFrames.TryGetValue(tilt, out var held) && held.SequenceEqual(urls))
			{
				return;
			}
			else
			{
				_tiltFrames[tilt] = urls.ToArray();
			}
			OnPropertyChanged(nameof(TiltFrames));
		});

		/// <summary>Counts loops: a new one (begin or clear) means nothing decoded for the old one is wanted.</summary>
		public int Loop { get => _loop; private set => SetProperty(ref _loop, value); }

		private (double SpeedMs, double DirectionDeg)? _stormMotion;

		/// <summary>
		/// The storm motion SRV subtracts (speed m/s, the heading it moves toward in degrees), or null until the loop's motion
		/// is known, or when it came back insufficient: then no SRV is built and velocity stands in (radar.js
		/// srvMotionReady). Reported by the page (radar.js publishAutoMotion); cleared by a new loop, as radar.js beginLoop
		/// forgets _autoMotion. A tilt change keeps it (one motion per loop).
		/// </summary>
		public (double SpeedMs, double DirectionDeg)? StormMotion { get => _stormMotion; private set => SetProperty(ref _stormMotion, value); }

		/// <summary>The page reported the loop's storm motion (radarStormMotion).</summary>
		public void SetStormMotion(double speedMs, double directionDeg, bool insufficient) => Run(() =>
		{
			StormMotion = insufficient ? null : (speedMs, directionDeg);
			StormMotionKnown = true;
		});

		private bool _stormMotionKnown;

		/// <summary>
		/// Whether this loop's storm motion has been reported at all, a value or insufficient (radar.js _autoMotion set).
		/// While it has not and one is being worked out (<see cref="StormMotionTilts"/>), the second wave waits.
		/// </summary>
		public bool StormMotionKnown { get => _stormMotionKnown; private set => SetProperty(ref _stormMotionKnown, value); }

		private bool _velocityPrefetch;

		/// <summary>
		/// V1 armed the velocity prefetch (prefetchRadarVelocity, right after first paint): velocity and SRV are built on
		/// every frame whatever the panes show (radar.js velPrefetch, Rule 3). Reset by a new loop.
		/// </summary>
		public bool VelocityPrefetch { get => _velocityPrefetch; private set => SetProperty(ref _velocityPrefetch, value); }

		/// <summary>MapService.PrefetchRadarVelocityAsync.</summary>
		public void PrefetchVelocity() => Run(() => VelocityPrefetch = true);

		private int _expectedFrames;

		/// <summary>The loop's intended frame count, as the host gave it at the start (or a remap's new count); 0 = unknown.</summary>
		public int ExpectedFrames { get => _expectedFrames; private set => SetProperty(ref _expectedFrames, value); }

		private IReadOnlyList<string> _stormMotionTilts = [];

		/// <summary>
		/// The tilt files V1 last asked the page to compute the loop's own storm motion from (computeStormMotion: the newest
		/// volume's base tilt, then its higher velocity cuts), empty until it asks; cleared by a new loop.
		/// </summary>
		public IReadOnlyList<string> StormMotionTilts { get => _stormMotionTilts; private set => SetProperty(ref _stormMotionTilts, value); }

		/// <summary>
		/// V1 asked for the local (VAD) storm motion from these tilt files (MapService.ComputeStormMotionAsync). A later ask
		/// replaces an external motion handed over before it, as on the page (the last answer to land is the one used).
		/// </summary>
		public void ComputeStormMotion(IReadOnlyList<string> tiltUrls) => Run(() =>
		{
			ExternalStormMotion = null;
			StormMotionTilts = tiltUrls.ToList();
		});

		private RadarExternalMotion? _externalStormMotion;

		/// <summary>
		/// The storm motion V1 last handed over from outside the radar (setStormMotion: NVW, tracked cells), or null when it
		/// asked for the radar's own instead; cleared by a new loop. Raised on every hand-over, a repeat included (the page
		/// echoes each one).
		/// </summary>
		public RadarExternalMotion? ExternalStormMotion
		{
			get => _externalStormMotion;
			private set
			{
				_externalStormMotion = value;
				OnPropertyChanged();
			}
		}

		/// <summary>V1 handed over a storm motion from outside the radar (MapService.SetStormMotionAsync).</summary>
		public void SetExternalStormMotion(RadarExternalMotion motion) => Run(() => ExternalStormMotion = motion);

		private bool _inspecting;

		/// <summary>V1 turned the page's Inspect on or off (setRadarInspect); kept so the page can be told again.</summary>
		public bool Inspecting { get => _inspecting; private set => SetProperty(ref _inspecting, value); }

		/// <summary>MapService.SetRadarInspectAsync.</summary>
		public void SetInspecting(bool on) => Run(() => Inspecting = on);

		private (int Index, int Seq)? _paintWatch;
		private int _paintWatchSeq;

		/// <summary>
		/// The frame index V1 last asked to hear about once a newer version of it is drawn (watchRadarPaint, armed for a
		/// new live frame), with a count that rises on every arming so re-arming the same index is still a change. Null
		/// until armed; cleared by a new loop.
		/// </summary>
		public (int Index, int Seq)? PaintWatch { get => _paintWatch; private set => SetProperty(ref _paintWatch, value); }

		/// <summary>V1 armed the paint report for <paramref name="index"/> (MapService.WatchRadarPaintAsync).</summary>
		public void WatchPaint(int index) => Run(() => PaintWatch = (index, ++_paintWatchSeq));

		private readonly Dictionary<int, string> _retiled = new();

		/// <summary>
		/// The indices a tilt change re-cut, each with the file it held at that moment (radar.js retile marks every frame it
		/// holds stale at once). A frame stays stale while it still holds that old file, and after the host hands it the new
		/// tilt's file until that file is decoded; the reader pairs this with "decoded yet". Kept until the next retile or loop.
		/// </summary>
		public IReadOnlyDictionary<int, string> Retiled => _retiled;

		/// <summary>radar.js retile: the frames below <paramref name="count"/> that the loop holds are re-cut.</summary>
		public void Retile(int count) => Run(() =>
		{
			_retiled.Clear();
			for (var i = 0; i < Math.Min(count, _frames.Count); i++)
			{
				if (_frames[i] is { } url)
					_retiled[i] = url;
			}
			OnPropertyChanged(nameof(Retiled));
		});

		public void BeginLoop(double latitude, double longitude, int expectedFrames = 0) => Run(() =>
		{
			_frames.Clear();
			_tiltFrames.Clear();
			_retiled.Clear();
			PaintWatch = null;
			VelocityPrefetch = false;
			ExpectedFrames = Math.Max(0, expectedFrames);
			StormMotionKnown = false;
			StormMotion = null;
			StormMotionTilts = [];
			if (_externalStormMotion is not null) ExternalStormMotion = null;
			Site = (latitude, longitude);
			Loop++;
			ShownIndex = -1;
			OnPropertyChanged(nameof(Frames));
			OnPropertyChanged(nameof(ShownUrl));
		});

		public void AddFrame(string url, int index) => Run(() =>
		{
			if (index < 0)
				return;
			while (_frames.Count <= index)
				_frames.Add(null);
			_frames[index] = url;
			// Re-cut, but handed the very file it held (the volume has no other cut for the new tilt): radar.js decodes it
			// again and it is current once that lands; the file is decoded already, so it is current now.
			if (_retiled.TryGetValue(index, out var old) && old == url)
				_retiled.Remove(index);
			OnPropertyChanged(nameof(Frames));
			if (index == _shownIndex)
				OnPropertyChanged(nameof(ShownUrl));
		});

		public void ShowFrame(int index) => Run(() =>
		{
			ShownIndex = index;
			OnPropertyChanged(nameof(ShownUrl));
		});

		/// <summary>
		/// A remap renamed a frame (from file, to file): a HELD live scan the archive now has keeps its decode but names the
		/// archive file (radar.js remap: "keeps its geometry but now NAMES the archive file"). Raised on the UI thread, inside
		/// <see cref="Remap"/>, before <see cref="Frames"/> changes, so a decode kept by file can move to the new name.
		/// </summary>
		public event Action<string, string>? FrameRenamed;

		/// <summary>radar.js remap: <paramref name="mappingJson"/> is [[from, to], ...] or [from, to, url] for a held frame now named by its archive file.</summary>
		public void Remap(int newCount, string mappingJson) => Run(() =>
		{
			List<JsonElement>? pairs;
			try
			{
				pairs = JsonSerializer.Deserialize<List<JsonElement>>(mappingJson);
			}
			catch (JsonException)
			{
				return;
			}
			var remapped = Enumerable.Repeat<string?>(null, Math.Max(0, newCount)).ToList();
			var retiled = new Dictionary<int, string>();
			var renames = new List<(string From, string To)>();
			var tilts = _tiltFrames.ToDictionary(t => t.Key, _ => new string?[Math.Max(0, newCount)]);
			var shown = -1;
			foreach (var pair in pairs ?? [])
			{
				if (pair.ValueKind != JsonValueKind.Array || pair.GetArrayLength() < 2)
					continue;
				var from = pair[0].GetInt32();
				var to = pair[1].GetInt32();
				if (to >= 0 && to < remapped.Count && from >= 0 && from < _frames.Count && _frames[from] is { } url)
				{
					remapped[to] = pair.GetArrayLength() > 2 && pair[2].ValueKind == JsonValueKind.String ? pair[2].GetString() : url;
					if (remapped[to] is { } renamed && renamed != url)
						renames.Add((url, renamed));
				}
				// The higher tilts' files move with their frames.
				foreach (var (tilt, urls) in tilts)
				{
					if (to >= 0 && to < urls.Length)
						urls[to] = UrlAt(tilt, from);
				}
				if (from == _shownIndex && to >= 0)
					shown = to;
				// A re-cut frame stays re-cut at its new index (radar.js moves the frame object, stale flag and all).
				if (_retiled.TryGetValue(from, out var old) && to >= 0 && to < remapped.Count)
					retiled[to] = old;
			}
			_frames.Clear();
			_frames.AddRange(remapped);
			foreach (var (tilt, urls) in tilts)
				_tiltFrames[tilt] = urls;
			_retiled.Clear();
			foreach (var (index, old) in retiled)
				_retiled[index] = old;
			// Before ANY change is announced (each one can start decodes), so a decode can follow its frame to the new name.
			foreach (var (from, to) in renames)
				FrameRenamed?.Invoke(from, to);
			ExpectedFrames = Math.Max(0, newCount); // radar.js remap: _expectedFrames = newCount
			if (shown < 0)
				shown = remapped.FindLastIndex(u => u is not null);
			ShownIndex = shown;
			OnPropertyChanged(nameof(Frames));
			OnPropertyChanged(nameof(ShownUrl));
		});

		public void Clear() => Run(() =>
		{
			_frames.Clear();
			_tiltFrames.Clear();
			_retiled.Clear();
			PaintWatch = null;
			VelocityPrefetch = false;
			ExpectedFrames = 0;
			StormMotionKnown = false;
			StormMotion = null;
			StormMotionTilts = [];
			if (_externalStormMotion is not null) ExternalStormMotion = null;
			Site = null;
			Loop++;
			ShownIndex = -1;
			OnPropertyChanged(nameof(Frames));
			OnPropertyChanged(nameof(ShownUrl));
		});

		public void SetOpacity(double opacity) => Run(() => Opacity = Math.Clamp(opacity, 0, 1));

		public void SetProduct(int pane, string product) => Run(() =>
		{
			if (pane < 0 || pane >= _products.Length || _products[pane] == product)
				return;
			_products[pane] = product;
			OnPropertyChanged(nameof(PaneProducts));
		});

		private void Run(Action change)
		{
			if (Post is { } post) post(change);
			else change();
		}
	}

	/// <summary>
	/// A storm motion from outside the radar, as V1 hands it to the page (MapService.SetStormMotionAsync): speed m/s, the
	/// heading it moves toward, its source ("NVW", "Tracked cells", ...), the profile's levels and top, and its tier.
	/// </summary>
	public sealed record RadarExternalMotion(double SpeedMs, double DirectionDeg, string Source, int Levels, double TopM, string Tier);
}
