using System.Numerics;
using NativeMaps.Core.Cameras;
using NativeMaps.Core.Tiles;

namespace NativeMaps.Tests.Cameras
{
	public class MapCameraTests
	{
		private static MapCamera Camera(double zoom, double width = 800, double height = 600, GeoPoint? center = null, double bearing = 0, double pitch = 0)
		{
			var camera = new MapCamera { Zoom = zoom, Bearing = bearing, Pitch = pitch };
			camera.SetViewport(width, height);
			if (center is GeoPoint point)
				camera.Center = point;
			return camera;
		}

		private static readonly GeoPoint OklahomaCity = new(-97.5, 35.5);

		// Every orientation worth checking: flat, rotated, tilted, and both.
		public static TheoryData<double, double> Orientations => new()
		{
			{ 0, 0 },
			{ 90, 0 },
			{ 0, 45 },
			{ 37, 60 },
			{ 300, 20 },
		};

		[Fact]
		public void TheWorldDoublesInSizeWithEachZoom()
		{
			Assert.Equal(512, Camera(0).WorldSize);
			Assert.Equal(1024, Camera(1).WorldSize);
			Assert.Equal(512 * Math.Pow(2, 10.5), Camera(10.5).WorldSize, 6);
		}

		[Theory]
		[MemberData(nameof(Orientations))]
		public void TheCenterOfTheViewIsTheCameraCenter(double bearing, double pitch)
		{
			var camera = Camera(5, center: OklahomaCity, bearing: bearing, pitch: pitch);

			var world = camera.ScreenToWorld(400, 300);
			var (x, y) = camera.WorldToScreen(camera.CenterWorld);

			Assert.Equal(camera.CenterWorld.X, world.X, 12);
			Assert.Equal(camera.CenterWorld.Y, world.Y, 12);
			Assert.Equal(400, x, 9);
			Assert.Equal(300, y, 9);
		}

		[Theory]
		[MemberData(nameof(Orientations))]
		public void ScreenAndWorldRoundTrip(double bearing, double pitch)
		{
			var camera = Camera(9.3, center: OklahomaCity, bearing: bearing, pitch: pitch);

			foreach (var (sx, sy) in new[] { (0.0, 0.0), (800.0, 0.0), (800.0, 600.0), (0.0, 600.0), (123.0, 456.0) })
			{
				var (x, y) = camera.WorldToScreen(camera.ScreenToWorld(sx, sy));
				Assert.Equal(sx, x, 6);
				Assert.Equal(sy, y, 6);
			}
		}

		[Fact]
		public void BearingTurnsTheChosenDirectionToTheTopOfTheView()
		{
			// Bearing 90: the camera faces east, so a place east of the center shows straight above it.
			var camera = Camera(4, bearing: 90);
			var east = new WorldPoint(camera.CenterWorld.X + 100 / camera.WorldSize, camera.CenterWorld.Y);

			var (x, y) = camera.WorldToScreen(east);

			Assert.Equal(400, x, 6);
			Assert.Equal(200, y, 6);
		}

		[Fact]
		public void TiltSquashesTheFarSideAndStretchesTheNearSide()
		{
			var camera = Camera(4, pitch: 45);
			var center = camera.CenterWorld;
			var step = 100 / camera.WorldSize;

			var (_, northY) = camera.WorldToScreen(center with { Y = center.Y - step });
			var (_, southY) = camera.WorldToScreen(center with { Y = center.Y + step });

			// Flat, both would be exactly 100 pixels from the center. Tilted, both are foreshortened, and the far (north)
			// side more than the near (south) side, which is the look of perspective.
			Assert.InRange(300 - northY, 1, 99);
			Assert.InRange(southY - 300, 1, 99);
			Assert.True(southY - 300 > 300 - northY);
		}

		[Fact]
		public void TheTopOfATiltedViewSeesFurtherThanTheBottom()
		{
			var camera = Camera(10, pitch: 60, center: OklahomaCity);
			var center = camera.CenterWorld;

			var top = camera.ScreenToWorld(400, 0);
			var bottom = camera.ScreenToWorld(400, 600);

			Assert.True(center.Y - top.Y > 2 * (bottom.Y - center.Y));
		}

		[Theory]
		[MemberData(nameof(Orientations))]
		public void PanningMovesTheGrabbedPlaceWithThePointer(double bearing, double pitch)
		{
			var camera = Camera(8, center: OklahomaCity, bearing: bearing, pitch: pitch);
			var grabbed = camera.ScreenToWorld(100, 400);

			camera.Pan(100, 400, 150, 380);

			var (x, y) = camera.WorldToScreen(grabbed);
			Assert.Equal(150, x, 6);
			Assert.Equal(380, y, 6);
		}

		[Theory]
		[MemberData(nameof(Orientations))]
		public void ZoomingKeepsThePlaceUnderThePointerStill(double bearing, double pitch)
		{
			var camera = Camera(6, center: OklahomaCity, bearing: bearing, pitch: pitch);
			var under = camera.ScreenToWorld(620, 140);

			camera.ZoomAround(620, 140, 1.75);

			Assert.Equal(7.75, camera.Zoom, 12);
			var (x, y) = camera.WorldToScreen(under);
			Assert.Equal(620, x, 5);
			Assert.Equal(140, y, 5);
		}

		[Fact]
		public void ZoomStaysWithinItsLimits()
		{
			var camera = Camera(3);
			camera.MinZoom = 2;
			camera.MaxZoom = 10;

			camera.ZoomAround(0, 0, -5);
			Assert.Equal(2, camera.Zoom);
			camera.Zoom = 40;
			Assert.Equal(10, camera.Zoom);
		}

		[Fact]
		public void BearingWrapsAndPitchStopsAtItsLimit()
		{
			var camera = Camera(3);

			camera.Bearing = 370;
			Assert.Equal(10, camera.Bearing, 9);
			camera.Bearing = -30;
			Assert.Equal(330, camera.Bearing, 9);

			camera.Pitch = 75;
			Assert.Equal(60, camera.Pitch);
			camera.Pitch = -5;
			Assert.Equal(0, camera.Pitch);

			camera.MaxPitch = 85; // past 60 the sky would show; not allowed yet
			Assert.Equal(60, camera.MaxPitch);
			camera.MaxPitch = 30;
			camera.Pitch = 45;
			Assert.Equal(30, camera.Pitch);
		}

		[Fact]
		public void TheCenterWrapsEastWestAndStopsAtThePoles()
		{
			var camera = Camera(0);

			camera.CenterWorld = new WorldPoint(1.25, -3);
			Assert.Equal(new WorldPoint(0.25, 0), camera.CenterWorld);

			camera.CenterWorld = new WorldPoint(-0.25, 7);
			Assert.Equal(new WorldPoint(0.75, 1), camera.CenterWorld);
		}

		[Theory]
		[InlineData(0.0, 0)]
		[InlineData(3.0, 3)]
		[InlineData(3.99, 3)]
		[InlineData(17.5, 15)] // past the source's deepest zoom: overzoom its z15 tiles
		public void TileZoomIsTheWholeZoomWithinTheSource(double zoom, int expected)
		{
			Assert.Equal(expected, Camera(zoom).GetTileZoom(0, 15));
		}

		[Fact]
		public void FlatVisibleTilesCoverTheViewExactly()
		{
			// At zoom 3 a tile is exactly 512 pixels. A 1024 x 512 view centred on the corner of tiles 3 and 4 spans
			// columns 3.0 to 5.0 (exactly columns 3 and 4, not 5) and rows 3.5 to 4.5 (rows 3 and 4).
			var camera = Camera(3, 1024, 512);
			camera.CenterWorld = new WorldPoint(4.0 / 8, 4.0 / 8);

			var tiles = camera.GetVisibleTiles(0, 15);

			Assert.Equal(4, tiles.Count);
			Assert.All(tiles, t => Assert.Equal(0, t.WorldCopy));
			Assert.All(tiles, t => Assert.Equal(3, t.Tile.Z));
			Assert.Equal(new[] { 3, 4 }, tiles.Select(t => t.Tile.X).Distinct().Order());
			Assert.Equal(new[] { 3, 4 }, tiles.Select(t => t.Tile.Y).Distinct().Order());
		}

		[Fact]
		public void VisibleTilesStartNearestTheCamera()
		{
			var camera = Camera(5, 1600, 1200, OklahomaCity);

			var tiles = camera.GetVisibleTiles(0, 15);

			var center = camera.CenterWorld;
			Assert.Equal(new TileCoord(5, (int)(center.X * 32), (int)(center.Y * 32)), tiles[0].Tile);
		}

		[Fact]
		public void AcrossTheAntimeridianTilesComeFromTheNeighbouringWorldCopy()
		{
			var camera = Camera(2, 800, 400, new GeoPoint(179.9, 0));

			var tiles = camera.GetVisibleTiles(0, 15);

			Assert.Contains(tiles, t => t.WorldCopy == 0 && t.Tile.X == 3);
			Assert.Contains(tiles, t => t.WorldCopy == 1 && t.Tile.X == 0);
		}

		[Fact]
		public void ZoomedFarOutTheWorldRepeats()
		{
			var camera = Camera(0, 2000, 400);

			var tiles = camera.GetVisibleTiles(0, 15);

			Assert.All(tiles, t => Assert.Equal(new TileCoord(0, 0, 0), t.Tile));
			Assert.Equal(new[] { -2, -1, 0, 1, 2 }, tiles.Select(t => t.WorldCopy).Order());
		}

		[Fact]
		public void ATiltedViewUsesCoarserTilesInTheDistance()
		{
			var camera = Camera(12, 1600, 900, OklahomaCity, bearing: 20, pitch: 60);

			var tiles = camera.GetVisibleTiles(0, 15);

			Assert.Equal(12, tiles[0].Tile.Z);
			Assert.All(tiles, t => Assert.InRange(t.Tile.Z, 0, 12));
			Assert.Contains(tiles, t => t.Tile.Z <= 11);
		}

		[Theory]
		[MemberData(nameof(Orientations))]
		public void VisibleTilesCoverEveryPartOfTheView_WithoutOverlapping(double bearing, double pitch)
		{
			var camera = Camera(11.4, 1200, 800, OklahomaCity, bearing, pitch);
			var tiles = camera.GetVisibleTiles(0, 15);

			// No tile sits inside another.
			foreach (var a in tiles)
			{
				foreach (var b in tiles)
				{
					if (a.Equals(b) || a.WorldCopy != b.WorldCopy || a.Tile.Z >= b.Tile.Z)
						continue;
					var shift = b.Tile.Z - a.Tile.Z;
					Assert.False(b.Tile.X >> shift == a.Tile.X && b.Tile.Y >> shift == a.Tile.Y, $"{b} lies inside {a}");
				}
			}

			// Every sampled point of the view falls in some tile.
			for (var sx = 0.0; sx <= 1200; sx += 50)
			{
				for (var sy = 0.0; sy <= 800; sy += 50)
				{
					var world = camera.ScreenToWorld(sx, sy);
					Assert.Contains(tiles, t =>
					{
						var n = (double)(1L << t.Tile.Z);
						var minX = (t.Tile.X + t.WorldCopy * n) / n;
						var minY = t.Tile.Y / n;
						return world.X >= minX - 1e-9 && world.X <= minX + 1 / n + 1e-9 && world.Y >= minY - 1e-9 && world.Y <= minY + 1 / n + 1e-9;
					});
				}
			}
		}

		[Theory]
		[MemberData(nameof(Orientations))]
		public void TileToClipLandsWhereTheCameraSays(double bearing, double pitch)
		{
			const double width = 900, height = 700;
			var camera = Camera(9.6, width, height, OklahomaCity, bearing, pitch);
			var tile = camera.GetVisibleTiles(0, 15)[0];
			var matrix = camera.GetTileToClip(tile, 4096);
			var n = (double)(1L << tile.Tile.Z);

			foreach (var (u, v) in new[] { (0f, 0f), (4096f, 0f), (4096f, 4096f), (0f, 4096f), (1000f, 3000f) })
			{
				var clip = Vector4.Transform(new Vector4(u, v, 0, 1), matrix);
				// Steeply tilted, the tile under the camera reaches behind it; the GPU clips that part away (w below 0).
				if (clip.W <= 0)
					continue;
				var screenX = (clip.X / clip.W + 1) / 2 * width;
				var screenY = (1 - clip.Y / clip.W) / 2 * height;
				Assert.InRange(clip.Z / clip.W, 0, 1);

				var world = new WorldPoint((tile.Tile.X + u / 4096.0 + tile.WorldCopy * n) / n, (tile.Tile.Y + v / 4096.0) / n);
				var (x, y) = camera.WorldToScreen(world);
				Assert.Equal(x, screenX, 1);
				Assert.Equal(y, screenY, 1);
			}
		}

		[Fact]
		public void TileUnitsPerPixelMatchTheScale()
		{
			var camera = Camera(10);

			// At its own zoom a tile is 512 pixels across, so one pixel is 4096 / 512 = 8 tile units.
			Assert.Equal(8, camera.GetTileUnitsPerPixel(new VisibleTile(new TileCoord(10, 0, 0), 0), 4096), 9);
			// A parent tile drawn in its place is twice as big, so a pixel spans half as many of its units.
			Assert.Equal(4, camera.GetTileUnitsPerPixel(new VisibleTile(new TileCoord(9, 0, 0), 0), 4096), 9);
		}

		[Fact]
		public void RejectsAnEmptyViewport()
		{
			Assert.Throws<ArgumentOutOfRangeException>(() => new MapCamera().SetViewport(0, 100));
		}
	}
}
