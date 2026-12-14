using System;
using System.Threading;
using System.Threading.Tasks;
using Anvil.Models;
using Anvil.Services;

namespace Anvil.ViewModels
{
	public sealed partial class RadarViewModel
	{
		// -- SITE LOAD announcements (the activity band, 2026-12-14, canvas "Activity band site-load phases") ----------
		// A NowCast loop's first load: Finding -> Downloading -> Building -> Shown, or NotFound / Failed / Dropped. The
		// engine only NOTES facts here (the newest frame's key, the loop begun, a failure, a frame ready); a ticker on the UI
		// thread reads the same state the scrubber's dots read (the service's download meter, the frame's arrival) and
		// raises a step when it changes. Truth only: the stage names what is really happening, and the bytes are the
		// service's own count. Nothing here touches the load itself.

		/// <summary>A NowCast site load's progress, click to the newest frame on screen. Raised on the UI thread.</summary>
		public event EventHandler<SiteLoadActivity>? SiteLoadActivity;

		/// <summary>How often the ticker re-reads the download meter (the loading screen's own tick).</summary>
		internal const int SiteLoadTickMs = LoopGateCellsTickMs;

		/// <summary>A load with no answer by then is dropped quietly - the band never sits on a stage that stopped being
		/// true (a page that never reports the frame, a lost map).</summary>
		internal int SiteLoadGiveUpMs { get; set; } = 60_000;

		private string? _siteLoadSite;           // the load being announced; null = none
		private DateTimeOffset _siteLoadStart;
		private volatile string? _siteLoadKey;   // the newest frame's key, noted by the head start OFF the UI thread
		private int _siteLoadIndex = -1;         // the newest frame's slot, once this load's loop has begun
		private int _siteLoadToken;              // ends an older ticker
		private SiteLoadActivity? _siteLoadLast; // the last step raised, so an unchanged tick raises nothing

		// From StartRadarLoopAsync, on the UI thread, once per NowCast load. `ct` is the load's own token: a new site, None,
		// PastCast or a reload cancels it, which drops the announcement.
		internal void BeginSiteLoad(string siteId, CancellationToken ct)
		{
			var token = ++_siteLoadToken;
			if (!_isMapReady)
			{
				// Nothing will be drawn: say nothing, and end an earlier announcement that can no longer finish.
				if (_siteLoadSite is { } old) EndSiteLoad(new SiteLoadActivity(SiteLoadStage.Dropped, old, null));
				return;
			}
			_siteLoadSite = siteId;
			_siteLoadStart = DateTimeOffset.UtcNow;
			_siteLoadKey = null;
			_siteLoadIndex = -1;
			_siteLoadLast = null;
			RaiseSiteLoad(new SiteLoadActivity(SiteLoadStage.Finding, siteId, null));
			_ = RunSiteLoadTickAsync(token, ct);
		}

		// From the head start (any thread): the newest frame's download is about to begin under this key.
		internal void NoteSiteLoadKey(string key) => _siteLoadKey = key;

		// From LoadLoopCoreAsync right after the loop began: the newest frame's slot in this load.
		internal void NoteSiteLoadLoopBegun(int index)
		{
			if (_siteLoadSite is not null) _siteLoadIndex = index;
		}

		// From OnRadarFrameReady: the newest frame reached the screen.
		internal void NoteSiteLoadFrameReady(int index)
		{
			if (_siteLoadSite is not { } site || _siteLoadIndex < 0 || index != _siteLoadIndex) return;
			EndSiteLoad(new SiteLoadActivity(SiteLoadStage.Shown, site, SiteLoadScanTime(), Elapsed: DateTimeOffset.UtcNow - _siteLoadStart));
		}

		// From LoadLoopCoreAsync: the listing failed or was empty (NotFound), or the newest frame did not land (Failed).
		internal void FailSiteLoad(SiteLoadStage stage)
		{
			if (_siteLoadSite is not { } site) return;
			EndSiteLoad(new SiteLoadActivity(stage, site, stage == SiteLoadStage.NotFound ? null : SiteLoadScanTime()));
		}

		private void EndSiteLoad(SiteLoadActivity last)
		{
			_siteLoadSite = null;
			_siteLoadToken++; // the ticker stops at its next wake
			RaiseSiteLoad(last);
		}

		private void RaiseSiteLoad(SiteLoadActivity a)
		{
			_siteLoadLast = a;
			SiteLoadActivity?.Invoke(this, a);
		}

		private async Task RunSiteLoadTickAsync(int token, CancellationToken ct)
		{
			try
			{
				while (true)
				{
					await Task.Delay(SiteLoadTickMs, _shutdown.Token);
					if (token != _siteLoadToken || _siteLoadSite is not { } site) return;
					if (ct.IsCancellationRequested || !_isMapReady
						|| (DateTimeOffset.UtcNow - _siteLoadStart).TotalMilliseconds > SiteLoadGiveUpMs)
					{
						EndSiteLoad(new SiteLoadActivity(SiteLoadStage.Dropped, site, null));
						return;
					}
					var step = SiteLoadStep(site);
					if (step != _siteLoadLast) RaiseSiteLoad(step);
				}
			}
			catch (OperationCanceledException)
			{
				// The app is closing.
			}
		}

		// What is true about the newest frame right now.
		private SiteLoadActivity SiteLoadStep(string site)
		{
			var i = _siteLoadIndex;
			if (i >= 0 && i < _frameTimes.Length && _frameTimes[i] is not null)
			{
				return new SiteLoadActivity(SiteLoadStage.Building, site, SiteLoadScanTime());
			}
			var key = SiteLoadKey();
			if (key is null) return new SiteLoadActivity(SiteLoadStage.Finding, site, null);
			var time = Level2RadarService.ParseVolumeTime(key);
			return _radarService.TryGetDownloadProgress(key, out var bytes, out var expected)
				? new SiteLoadActivity(SiteLoadStage.Downloading, site, time, bytes, expected)
				: new SiteLoadActivity(SiteLoadStage.Downloading, site, time);
		}

		// The loop's own key once it has begun (a tilt load has no head start), else the head start's.
		private string? SiteLoadKey() =>
			_siteLoadIndex >= 0 && _siteLoadIndex < _loadedKeys.Length ? _loadedKeys[_siteLoadIndex] : _siteLoadKey;

		private DateTimeOffset? SiteLoadScanTime()
		{
			var i = _siteLoadIndex;
			if (i >= 0 && i < _frameTimes.Length && _frameTimes[i] is { } real) return real;
			return SiteLoadKey() is { } key ? Level2RadarService.ParseVolumeTime(key) : null;
		}
	}
}
