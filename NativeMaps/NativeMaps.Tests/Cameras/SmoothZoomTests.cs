using NativeMaps.Core.Cameras;

namespace NativeMaps.Tests.Cameras
{
	public class SmoothZoomTests
	{
		private static MapCamera Camera()
		{
			var camera = new MapCamera { Zoom = 5, Pitch = 30, Bearing = 15 };
			camera.SetViewport(800, 600);
			camera.Center = new GeoPoint(-97.5, 35.5);
			return camera;
		}

		private static int Run(SmoothZoom zoom, MapCamera camera, double frameSeconds, double totalSeconds)
		{
			var frames = 0;
			for (var t = 0.0; t < totalSeconds - 1e-9 && zoom.Step(camera, frameSeconds); t += frameSeconds)
				frames++;
			return frames;
		}

		[Fact]
		public void GlidesToTheTargetWithoutOvershooting()
		{
			var camera = Camera();
			var zoom = new SmoothZoom();
			zoom.ZoomBy(camera, 1, 400, 300);

			var previous = camera.Zoom;
			while (zoom.Step(camera, 1.0 / 60))
			{
				Assert.True(camera.Zoom > previous && camera.Zoom <= 6);
				previous = camera.Zoom;
			}

			Assert.False(zoom.IsActive);
			Assert.Equal(6, camera.Zoom, 9);
		}

		[Fact]
		public void TheAnchorStaysUnderThePointerThroughoutTheGlide()
		{
			var camera = Camera();
			var under = camera.ScreenToWorld(650, 120);
			var zoom = new SmoothZoom();
			zoom.ZoomBy(camera, -1.5, 650, 120);

			while (zoom.Step(camera, 1.0 / 60))
			{
				var (x, y) = camera.WorldToScreen(under);
				Assert.Equal(650, x, 4);
				Assert.Equal(120, y, 4);
			}
		}

		[Fact]
		public void NotchesInARowAddUp()
		{
			var camera = Camera();
			var zoom = new SmoothZoom();
			zoom.ZoomBy(camera, 0.5, 400, 300);
			zoom.Step(camera, 1.0 / 60);
			zoom.ZoomBy(camera, 0.5, 400, 300);
			zoom.ZoomBy(camera, 0.5, 400, 300);

			Run(zoom, camera, 1.0 / 60, 5);

			Assert.Equal(6.5, camera.Zoom, 9);
		}

		[Fact]
		public void LooksTheSameAtAnyFrameRate()
		{
			var at60 = Camera();
			var zoom60 = new SmoothZoom();
			zoom60.ZoomBy(at60, 2, 400, 300);
			for (var i = 0; i < 5; i++)
				zoom60.Step(at60, 1.0 / 60);

			var at144 = Camera();
			var zoom144 = new SmoothZoom();
			zoom144.ZoomBy(at144, 2, 400, 300);
			for (var i = 0; i < 12; i++)
				zoom144.Step(at144, 1.0 / 144);

			// After exactly 1/12 s of either.
			Assert.Equal(at60.Zoom, at144.Zoom, 3);
		}

		[Fact]
		public void MostOfAStepIsDoneInAQuarterSecond()
		{
			var camera = Camera();
			var zoom = new SmoothZoom();
			zoom.ZoomBy(camera, 1, 400, 300);

			for (var i = 0; i < 15; i++)
				zoom.Step(camera, 1.0 / 60);

			Assert.InRange(camera.Zoom, 5.9, 6);
		}

		[Fact]
		public void AWheelNotchLandsWithoutALongCreep()
		{
			// Anvil bug U12: a pure exponential glide crept its last pixels for half a second after each notch.
			var camera = Camera();
			var zoom = new SmoothZoom();
			zoom.ZoomBy(camera, 0.5, 400, 300);

			var frames = Run(zoom, camera, 1.0 / 60, 5);

			Assert.InRange(frames, 15, 24);
			Assert.False(zoom.IsActive);
			Assert.Equal(5.5, camera.Zoom, 9);
		}

		[Fact]
		public void TheTargetStaysWithinTheCamerasLimits()
		{
			var camera = Camera();
			camera.MaxZoom = 6;
			var zoom = new SmoothZoom();
			zoom.ZoomBy(camera, 5, 400, 300);

			Run(zoom, camera, 1.0 / 60, 5);

			Assert.Equal(6, camera.Zoom, 9);
		}

		[Fact]
		public void StopLeavesTheZoomWhereItIs()
		{
			var camera = Camera();
			var zoom = new SmoothZoom();
			zoom.ZoomBy(camera, 1, 400, 300);
			zoom.Step(camera, 1.0 / 60);
			var reached = camera.Zoom;

			zoom.Stop();

			Assert.False(zoom.IsActive);
			Assert.False(zoom.Step(camera, 1.0 / 60));
			Assert.Equal(reached, camera.Zoom);
		}
	}
}
