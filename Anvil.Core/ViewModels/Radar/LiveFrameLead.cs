using System;
using Anvil.Services;

namespace Anvil.ViewModels
{
	/// <summary>
	/// Whether a new NowCast frame is ABOUT TO SHOW: the sweep on the loaded site's key runs while it is. From shortly before
	/// the frame is due until it is on screen, or from the check that looks for it when nothing says when it is due.
	/// </summary>
	/// <remarks>
	/// Not the radar engine: it only listens to <see cref="RadarViewModel.LiveFrameActivity"/> and
	/// <see cref="RadarViewModel.ExpectedNextScanAt"/>, and changes nothing about polling. Pure, the time is passed in.
	/// Most frames take two to four checks, so a check that finds nothing does not end the sweep while the frame is due.
	/// </remarks>
	public sealed class LiveFrameLead
	{
		/// <summary>The sweep starts this long before the frame is due (the mock-up the user picked, 2026-12-18).</summary>
		public static readonly TimeSpan Lead = TimeSpan.FromSeconds(8);

		/// <summary>A frame this late is not coming when the plan said (the poll gives up its quick checks then too).</summary>
		public static readonly TimeSpan Late = TimeSpan.FromSeconds(LivePollPlanner.LateCap);

		/// <summary>A found frame that has not shown after this long never will.</summary>
		public static readonly TimeSpan LongestBuild = TimeSpan.FromSeconds(45);

		private DateTimeOffset? _expected;
		private DateTimeOffset? _arrived;     // the due time of the frame that was found: over, until a new one is planned
		private DateTimeOffset? _buildingTo;  // a found frame is being built, until this time at the latest
		private bool _isChecking;

		/// <summary>When the next frame is due, or null when nothing says.</summary>
		public void Expect(DateTimeOffset? at) => _expected = at;

		/// <summary>Another site: nothing known carries over.</summary>
		public void Reset()
		{
			_expected = _arrived = _buildingTo = null;
			_isChecking = false;
		}

		/// <summary>A step of a live poll.</summary>
		public void Step(LiveFrameStage stage, DateTimeOffset now)
		{
			_isChecking = stage == LiveFrameStage.Checking;
			switch (stage)
			{
				case LiveFrameStage.Found:
					_arrived = _expected;
					_buildingTo = now + LongestBuild;
					break;
				case LiveFrameStage.Shown:
				case LiveFrameStage.Dropped:
					_buildingTo = null;
					break;
			}
		}

		/// <summary>Whether a new frame is about to show.</summary>
		public bool IsRunning(DateTimeOffset now)
		{
			if (_buildingTo is { } end && now < end) return true;
			if (_expected is not { } due) return _isChecking;
			if (due == _arrived || now < due - Lead) return false;
			return now < due + Late || _isChecking;
		}

		/// <summary>When <see cref="IsRunning"/> changes by itself, or null when only a new step can change it.</summary>
		public DateTimeOffset? NextChangeAt(DateTimeOffset now)
		{
			if (_buildingTo is { } end && now < end) return end;
			if (_expected is not { } due || due == _arrived) return null;
			if (now < due - Lead) return due - Lead;
			return now < due + Late ? due + Late : null;
		}
	}
}
