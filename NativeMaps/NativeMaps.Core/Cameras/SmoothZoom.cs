using System;

namespace NativeMaps.Core.Cameras
{
	/// <summary>
	/// Glides the camera's zoom toward a target instead of jumping, keeping one screen point still, the way a mouse
	/// wheel zoom feels in a web map. Each wheel notch moves the target; every frame moves part of the remaining way.
	/// </summary>
	/// <remarks>
	/// The glide is exponential: each frame closes the same fraction of the gap per unit of time, so it starts quick and
	/// settles gently, and quick notches in a row simply push the target further without restarting anything. With a
	/// time constant of 0.08 s, about 95 percent of a zoom step is done after a quarter of a second. Because it works
	/// from elapsed time, it looks the same on a 60 Hz and a 144 Hz screen.
	/// </remarks>
	public sealed class SmoothZoom
	{
		/// <summary>How quickly the zoom closes on its target, in seconds (the time to close about 63 percent of the gap).</summary>
		public const double TimeConstant = 0.08;

		/// <summary>
		/// The slowest the glide ever closes, in zoom steps per second. A pure exponential glide spends its last fifth of a
		/// second creeping the final few pixels, which reads as the map and the keys on it "hunting" for their spot after
		/// the wheel stops (Anvil bug U12). Below this speed the glide keeps this pace instead and lands, about 0.1 s sooner.
		/// </summary>
		public const double MinSpeed = 0.15;

		// Close enough to call it done; well below a visible change.
		private const double Settled = 1e-3;

		private double? _target;
		private double _anchorX;
		private double _anchorY;

		/// <summary>True while the zoom is still gliding; keep drawing frames until it is false.</summary>
		public bool IsActive => _target != null;

		/// <summary>Moves the target by <paramref name="zoomDelta"/>, zooming around the screen point (<paramref name="anchorX"/>, <paramref name="anchorY"/>).</summary>
		public void ZoomBy(MapCamera camera, double zoomDelta, double anchorX, double anchorY)
		{
			ArgumentNullException.ThrowIfNull(camera);
			var start = _target ?? camera.Zoom;
			// LowestZoom, not MinZoom: a target past the zoom-out limit could never be reached, and the glide would not end.
			_target = Math.Clamp(start + zoomDelta, camera.LowestZoom, camera.MaxZoom);
			_anchorX = anchorX;
			_anchorY = anchorY;
		}

		/// <summary>Stops gliding where the camera is now (for example when a drag starts).</summary>
		public void Stop() => _target = null;

		/// <summary>Advances the glide by <paramref name="seconds"/> of elapsed time. Returns whether it is still gliding.</summary>
		public bool Step(MapCamera camera, double seconds)
		{
			ArgumentNullException.ThrowIfNull(camera);
			if (_target is not double target)
				return false;

			var gap = target - camera.Zoom;
			seconds = Math.Max(0, seconds);
			var slowest = MinSpeed * seconds;
			if (Math.Abs(gap) < Settled || Math.Abs(gap) <= slowest)
			{
				camera.ZoomAround(_anchorX, _anchorY, gap);
				_target = null;
				return false;
			}

			var fraction = 1 - Math.Exp(-seconds / TimeConstant);
			var move = gap * fraction;
			if (Math.Abs(move) < slowest)
				move = Math.CopySign(slowest, gap);
			camera.ZoomAround(_anchorX, _anchorY, move);
			return true;
		}
	}
}
