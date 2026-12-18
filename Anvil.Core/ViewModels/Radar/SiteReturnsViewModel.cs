using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Anvil.Models;
using Anvil.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;

namespace Anvil.ViewModels
{
	/// <summary>
	/// The marks on the radar-site keys that say where there is something to look at: rain, snow, hail, or birds and bugs.
	/// For browsing on a day without warnings.
	/// </summary>
	/// <remarks>
	/// Runs only while NowCast is on and the setting is on; otherwise the marks come off and nothing is downloaded. The
	/// first look waits for the launch's first radar picture, so it never competes with it.
	/// </remarks>
	public sealed class SiteReturnsViewModel : ObservableObject
	{
		/// <summary>No first radar picture by then: look anyway.</summary>
		internal TimeSpan FirstPictureFallback { get; set; } = TimeSpan.FromSeconds(15);

		private readonly IMapService _mapService;
		private readonly ISiteReturnsService? _service;
		private readonly RadarViewModel _radar;
		private readonly AppSettings _settings;
		private readonly ILogger _logger;
		private readonly LiveFeedChannel _live; // when to check: Settings, Live data, Polling (5 min by default)
		private readonly TaskCompletionSource _firstPicture = new(TaskCreationOptions.RunContinuationsAsynchronously);
		private CancellationTokenSource? _run; // the running loop, or null
		private bool _isMapReady, _isModeActive;

		/// <param name="service">Null (tests) marks nothing.</param>
		public SiteReturnsViewModel(IMapService mapService, ISiteReturnsService? service, RadarViewModel radar, AppSettings settings,
			IDispatcher? dispatcher, ILogger logger, LiveFeedChannel? live = null)
		{
			// Not a map layer, so its id is in no layer order: the row sorts below the feeds.
			Status = new FeedStatus("sitereturns", "Site returns", dispatcher);
			_mapService = mapService;
			_service = service;
			_radar = radar;
			_settings = settings;
			_logger = logger;
			_live = live ?? LiveFeedChannel.Polling(LiveFeedKind.SiteReturns, LiveFeedKinds.DefaultPoll(LiveFeedKind.SiteReturns));
		}

		/// <summary>The NowCast activity expander's row: when the sites were last checked and when next. Shown while the
		/// switch is on (MapViewModel).</summary>
		public FeedStatus Status { get; }

		/// <summary>The on/off switch (Settings, Radar, Site keys). Saved.</summary>
		public bool IsShown
		{
			get => _settings.ShowSiteReturns;
			set
			{
				if (_settings.ShowSiteReturns == value) return;
				_settings.ShowSiteReturns = value;
				OnPropertyChanged();
				Reconcile();
			}
		}

		/// <summary>Whether NowCast is on. Set by <see cref="MapViewModel"/>.</summary>
		internal bool IsModeActive
		{
			get => _isModeActive;
			set
			{
				if (_isModeActive == value) return;
				_isModeActive = value;
				Reconcile();
			}
		}

		/// <summary>The map can be marked. Called once the launch has picked its site, if it loads one.</summary>
		internal void OnMapsReady()
		{
			_isMapReady = true;
			if (_radar.SelectedRadarOption?.Site is null) _firstPicture.TrySetResult();
			else _radar.FirstFrameShown += OnFirstPicture;
			Reconcile();
		}

		internal void Shutdown()
		{
			_isMapReady = false;
			_run?.Cancel();
			_run = null;
		}

		private void OnFirstPicture(object? sender, EventArgs e)
		{
			_radar.FirstFrameShown -= OnFirstPicture;
			_firstPicture.TrySetResult();
		}

		private void Reconcile()
		{
			var wanted = _isMapReady && _service is not null && _isModeActive && IsShown;
			if (wanted == _run is not null) return;
			if (wanted)
			{
				_run = new CancellationTokenSource();
				_ = RunAsync(_run.Token);
			}
			else
			{
				_run!.Cancel();
				_run = null;
				_ = _mapService.SetRadarSiteReturnsAsync(null);
			}
		}

		private async Task RunAsync(CancellationToken ct)
		{
			await Task.WhenAny(_firstPicture.Task, Task.Delay(FirstPictureFallback));
			await BackgroundRefresh.RunLiveAsync(_live, async _ =>
			{
				var failed = false;
				Status.Checking();
				try
				{
					var sites = _radar.RadarSiteRows.Where(r => r.Site.Class == RadarSiteClass.Operational).Select(r => r.Id).ToList();
					var returns = await _service!.GetAsync(sites, ct);
					if (ct.IsCancellationRequested) return TimeSpan.Zero; // switched off meanwhile: its marks are already gone
					// The service keeps each site's trouble to itself; not one recent answer means the bucket could not be reached.
					failed = returns.Count > 0 && returns.Values.All(r => r.Kind == SiteReturnsKind.NoData);
					if (failed) Status.Failed();
					else Status.Succeeded();
					await _mapService.SetRadarSiteReturnsAsync(returns);
					_logger.LogInformation("Site returns: {Counts}", string.Join(", ",
						returns.Values.GroupBy(r => r.Kind).OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count()}")));
				}
				catch (Exception ex) when (ex is not OperationCanceledException)
				{
					_logger.LogWarning(ex, "The site returns could not be refreshed");
					Status.Failed();
					failed = true;
				}
				return _live.Schedule(Status, failed); // a failure retries after a few seconds, then the usual interval
			}, ct);
		}
	}
}
