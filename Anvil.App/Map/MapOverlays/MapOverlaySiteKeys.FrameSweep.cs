// The sweep on the loaded site's key while a new NowCast frame is about to show: MapSiteKeyFrameSweep (XAML, in
// NativeMapHost) is how it looks, Core LiveFrameLead is when. This listens to the radar and starts and stops it. It reads the
// radar engine's events and changes nothing in it.

using System;
using System.ComponentModel;
using System.Linq;
using Anvil.Services;
using Anvil.ViewModels;
using Microsoft.UI.Dispatching;

namespace Anvil.Map.MapOverlays
{
	public sealed partial class MapOverlaySiteKeys
	{
		private readonly LiveFrameLead _frameLead = new();
		private DispatcherQueueTimer? _frameLeadTimer;
		private RadarSiteKey? _sweptKey;  // the key the sweep is running on
		private bool _isSiteLoading;      // the loading ring has the key

		private void WatchFrameLead(RadarViewModel radar)
		{
			_frameLeadTimer = _dispatcher.CreateTimer();
			_frameLeadTimer.IsRepeating = false;
			_frameLeadTimer.Tick += (_, _) => UpdateFrameSweep();
			radar.LiveFrameActivity += OnLiveFrameActivity;
			radar.PropertyChanged += OnRadarChanged;
			_frameLead.Expect(radar.ExpectedNextScanAt);
		}

		private void OnRadarChanged(object? sender, PropertyChangedEventArgs e)
		{
			switch (e.PropertyName)
			{
				case nameof(RadarViewModel.SelectedRadarOption):
					_frameLead.Reset();
					break;
				case nameof(RadarViewModel.ExpectedNextScanAt):
				case nameof(RadarViewModel.IsPastEventMode):
					break;
				default:
					return;
			}
			_frameLead.Expect(_viewModel.Radar.ExpectedNextScanAt);
			UpdateFrameSweep();
		}

		private void OnLiveFrameActivity(object? sender, LiveFrameActivity live)
		{
			_frameLead.Step(live.Stage, DateTimeOffset.UtcNow);
			// Only a frame that was drawn gets the blue wash: scrubbed back to an older frame, there is nothing new to see.
			if (live is { Stage: LiveFrameStage.Shown, Drawn: true }) EndFrameSweep(isShown: true);
			UpdateFrameSweep();
		}

		// Starts or stops the sweep for how things are now, and looks again when that changes by itself.
		private void UpdateFrameSweep()
		{
			if (_frameLeadTimer is not { } timer || _markers is not { } markers) return;
			timer.Stop();
			var now = DateTimeOffset.UtcNow;
			var key = _viewModel.Radar.IsLivePolling && !_isSiteLoading && _host.View is not null
				? markers.Keys.FirstOrDefault(k => k.IsShown && k.IsSelected) : null;
			if (key is null || !_frameLead.IsRunning(now)) EndFrameSweep(isShown: false);
			else if (key != _sweptKey)
			{
				_sweptKey = key;
				_host.StartSiteKeySweep(key);
			}
			if (_frameLead.NextChangeAt(now) is not { } next) return;
			// A little after the moment itself, so a timer that fires early does not have to run again.
			timer.Interval = next - now + TimeSpan.FromMilliseconds(20);
			timer.Start();
		}

		private void EndFrameSweep(bool isShown)
		{
			if (_sweptKey is null) return;
			_sweptKey = null;
			_host.StopSiteKeySweep(isShown);
		}

		// The loading ring and the sweep never share the key.
		private void SetSiteLoading(bool isLoading)
		{
			_isSiteLoading = isLoading;
			UpdateFrameSweep();
		}
	}
}
