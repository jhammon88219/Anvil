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

		private static readonly WorldPoint[] WorldCorners = [new(0, 0), new(1, 0), new(1, 1), new(0, 1)];

		// The box round the world's four corners on screen (all of them in front of the camera).
		private static (double MinX, double MaxX, double MinY, double MaxY) WorldOnScreen(MapCamera camera)
		{
			var corners = WorldCorners.Select(camera.WorldToScreen).ToArray();
			return (corners.Min(c => c.X), corners.Max(c => c.X), corners.Min(c => c.Y), corners.Max(c => c.Y));
		}

		private static void AssertNear(WorldPoint expected, WorldPoint actual)
		{
			Assert.Equal(expected.X, actual.X, 9);
			Assert.Equal(expected.Y, actual.Y, 9);
		}

		[Fact]
		public void ZoomingOutStopsWhereTheWorldFillsItsShareOfTheView()
		{
			var camera = Camera(4, 1600, 900);

			camera.Zoom = -10;

			// 80 percent of the shorter side (900) is 720 pixels of world.
			Assert.Equal(720, camera.WorldSize, 6);
			Assert.Equal(Math.Log2(720.0 / 512), camera.LowestZoom, 9);
		}

		[Fact]
		public void TheZoomOutLimitFollowsTheViewSize()
		{
			var camera = Camera(4, 1600, 900);
			camera.Zoom = -10;

			camera.SetViewport(2000, 1200);

			// A bigger view raises the limit, and the zoom with it.
			Assert.Equal(0.8 * 1200, camera.WorldSize, 6);
		}

		[Fact]
		public void WorldFillZeroLeavesOnlyMinZoom()
		{
			var camera = Camera(4, 1600, 900);
			camera.WorldFill = 0;
			camera.MinZoom = -1;

			camera.Zoom = -10;

			Assert.Equal(-1, camera.Zoom);
		}

		[Fact]
		public void AWorldSmallerThanTheViewStaysWhollyInsideIt()
		{
			// Zoomed all the way out: 720 pixels of world in a 1600 x 900 view.
			var camera = Camera(-10, 1600, 900);

			camera.Pan(800, 450, -5000, 6000);

			var (minX, maxX, minY, maxY) = WorldOnScreen(camera);
			Assert.Equal(0, minX, 6);
			Assert.Equal(720, maxX, 6);
			Assert.Equal(900, maxY, 6);
			Assert.Equal(900 - 720, minY, 6);
		}

		[Fact]
		public void AZoomedInWorldCanBeDraggedUntilOnlyItsFloorShows()
		{
			// 8192 pixels of world in an 800 x 600 view: the floor is 0.8 * 600 = 480 pixels of map on each axis.
			var camera = Camera(4, 800, 600);

			// Looking far west and south of the world: it is held where 480 pixels of it still show at the right and top.
			camera.CenterWorld = new WorldPoint(-3, 5);

			var (minX, _, _, maxY) = WorldOnScreen(camera);
			Assert.Equal(800 - 480, minX, 6);
			Assert.Equal(480, maxY, 6);
			AssertNear(new WorldPoint(80.0 / 8192, 1 - 180.0 / 8192), camera.CenterWorld);
		}

		[Fact]
		public void WorldKeepSetsTheFloor()
		{
			var camera = Camera(4, 800, 600);
			camera.WorldKeep = 0.5;

			camera.CenterWorld = new WorldPoint(-3, 0.5);

			// Half of the shorter side (600) is 300 pixels of map left showing at the view's right.
			var (minX, _, _, _) = WorldOnScreen(camera);
			Assert.Equal(800 - 300, minX, 6);
		}

		[Fact]
		public void EachAxisKeepsItsOwnFloor()
		{
			// 1200 pixels of world in a 1600 x 900 view: bigger than the 720-pixel floor both ways.
			var camera = Camera(Math.Log2(1200.0 / 512), 1600, 900);

			// Looking far to the north-east of the world: it is held with 720 pixels showing at the view's left and bottom.
			camera.CenterWorld = new WorldPoint(5, -5);

			var (_, maxX, minY, _) = WorldOnScreen(camera);
			Assert.Equal(720, maxX, 6);
			Assert.Equal(900 - 720, minY, 6);
		}

		[Fact]
		public void AtAMediumZoomHawaiiCanBeDraggedToTheMiddleOfTheView()
		{
			// Zoom 3: 4096 pixels of world, Hawaii about 250 pixels in from its west edge, so under a pane at the view's left
			// while the map filled the view.
			var hawaii = new GeoPoint(-157.8, 21.3);
			var camera = Camera(3, 1600, 900, OklahomaCity);
			var (startX, startY) = camera.WorldToScreen(WebMercator.ToWorld(hawaii));

			camera.Pan(startX, startY, 800, 450);

			var (x, y) = camera.WorldToScreen(WebMercator.ToWorld(hawaii));
			Assert.Equal(800, x, 6);
			Assert.Equal(450, y, 6);
		}

		[Fact]
		public void AtAMediumZoomTheWorldsEdgeCanBeDraggedWellIntoView()
		{
			var camera = Camera(3, 1600, 900, OklahomaCity);

			camera.Pan(0, 450, 5000, 450); // a long drag to the right

			// The west edge stops where the 720-pixel floor of map is left: 880 pixels into the view.
			var (minX, _, _, _) = WorldOnScreen(camera);
			Assert.Equal(1600 - 720, minX, 6);
		}

		[Theory]
		[InlineData(-97.5, 35.5)] // Oklahoma City
		[InlineData(-157.8, 21.3)] // Hawaii, near the world's west edge
		[InlineData(-179, 80)] // the world's top-left corner
		[InlineData(179, -80)] // the world's bottom-right corner
		public void ZoomingInAtTheCursorKeepsThatPlaceUnderIt(double longitude, double latitude)
		{
			// Zoomed all the way out, with the world pushed against the view's left edge.
			var camera = Camera(-10, 1600, 900);
			camera.Pan(800, 450, -5000, 450);
			var place = WebMercator.ToWorld(new GeoPoint(longitude, latitude));
			var (cursorX, cursorY) = camera.WorldToScreen(place);

			// Wheel notches all the way to street level: the edge rule never pulls the place away from the cursor.
			while (camera.Zoom < 14)
			{
				camera.ZoomAround(cursorX, cursorY, 0.25);
				var (x, y) = camera.WorldToScreen(place);
				Assert.Equal(cursorX, x, 4);
				Assert.Equal(cursorY, y, 4);
			}
		}

		[Fact]
		public void ZoomingOutNearAnEdgeKeepsTheWorldInView()
		{
			var camera = Camera(6, 1600, 900, new GeoPoint(-179, 80));

			camera.ZoomAround(0, 0, -20);

			var (minX, maxX, minY, maxY) = WorldOnScreen(camera);
			Assert.Equal(camera.LowestZoom, camera.Zoom, 9);
			Assert.InRange(minX, -1e-6, 1600);
			Assert.InRange(maxX, 0, 1600 + 1e-6);
			Assert.InRange(minY, -1e-6, 900);
			Assert.InRange(maxY, 0, 900 + 1e-6);
		}

		[Theory]
		[MemberData(nameof(Orientations))]
		public void TheEdgeRuleHoldsTurnedAndIsJudgedFlatWhenTilted(double bearing, double pitch)
		{
			foreach (var zoom in new[] { 0.0, 1.2, 3.0 })
			{
				var camera = Camera(zoom, 1200, 800, bearing: bearing, pitch: pitch);
				foreach (var center in new[] { new WorldPoint(-4, -4), new WorldPoint(5, 0.5), new WorldPoint(0.5, 9) })
				{
					camera.CenterWorld = center;
					// The rule ignores tilt, so it is checked on the same view looked at straight down.
					camera.Pitch = 0;
					var (minX, maxX, minY, maxY) = WorldOnScreen(camera);
					camera.Pitch = pitch;
					AssertAxis(minX, maxX, 1200);
					AssertAxis(minY, maxY, 800);
				}
			}

			// At least the floor (0.8 of the shorter side, 800) of the world shows, or all of it when it is smaller.
			static void AssertAxis(double min, double max, double size)
			{
				const double slack = 1e-6;
				var keep = Math.Min(max - min, 0.8 * 800);
				Assert.True(max >= keep - slack, $"only {max} px of the world shows past the view's start");
				Assert.True(min <= size - keep + slack, $"only {size - min} px of the world shows before the view's end");
			}
		}

		[Fact]
		public void TiltingNeverMovesTheMap()
		{
			var camera = Camera(5, 1600, 900);
			camera.CenterWorld = new WorldPoint(0.27, 0.12); // far north, where a tilted view sees past the world's edge
			var before = camera.CenterWorld;

			camera.Pitch = 60;

			AssertNear(before, camera.CenterWorld);
		}

		[Fact]
		public void ATiltedMapPansAsFarAsAFlatOne()
		{
			var flat = Camera(5, 1600, 900);
			var tilted = Camera(5, 1600, 900, pitch: 60);
			var wanted = new WorldPoint(0.27, 0.02); // past where the flat rule stops a pan north

			flat.CenterWorld = wanted;
			tilted.CenterWorld = wanted;

			AssertNear(flat.CenterWorld, tilted.CenterWorld);
			Assert.True(tilted.CenterWorld.Y < 0.06, $"a tilted pan north stopped at y = {tilted.CenterWorld.Y}");
		}

		[Fact]
		public void TurningTheEdgeRuleOffOnlyKeepsTheCenterOnTheWorld()
		{
			var camera = Camera(0, 1600, 900);
			camera.KeepsWorldInView = false;

			camera.CenterWorld = new WorldPoint(1.25, -3);

			Assert.Equal(new WorldPoint(1, 0), camera.CenterWorld);
		}

		[Fact]
		public void SettleSaysWhereTheCameraWouldEndWithoutMovingIt()
		{
			var camera = Camera(4, 800, 600, OklahomaCity);
			var before = camera.CenterWorld;

			var (center, zoom) = camera.Settle(new WorldPoint(-3, 5), 4);

			Assert.Equal(before, camera.CenterWorld);
			Assert.Equal(4, zoom);
			AssertNear(new WorldPoint(80.0 / 8192, 1 - 180.0 / 8192), center);
		}

		[Fact]
		public void OnlyTheWorldItselfIsOnTheWorld()
		{
			Assert.True(MapCamera.IsOnWorld(new WorldPoint(0.3, 0.9)));
			Assert.False(MapCamera.IsOnWorld(new WorldPoint(-0.01, 0.5)));
			Assert.False(MapCamera.IsOnWorld(new WorldPoint(0.5, 1.2)));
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
		public void AtTheWorldsEastEdgeNoTilesComeFromBeyondIt()
		{
			var camera = Camera(2, 800, 400, new GeoPoint(179.9, 0));

			var tiles = camera.GetVisibleTiles(0, 15);

			Assert.Contains(tiles, t => t.Tile.X == 3);
			Assert.DoesNotContain(tiles, t => t.Tile.X == 0);
		}

		[Fact]
		public void ZoomedAllTheWayOutTheWorldIsDrawnOnce()
		{
			var camera = Camera(-5, 2000, 400);

			var tiles = camera.GetVisibleTiles(0, 15);

			Assert.Equal(new[] { new VisibleTile(new TileCoord(0, 0, 0)) }, tiles);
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
					if (a.Equals(b) || a.Tile.Z >= b.Tile.Z)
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
						var minX = t.Tile.X / n;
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

				var world = new WorldPoint((tile.Tile.X + u / 4096.0) / n, (tile.Tile.Y + v / 4096.0) / n);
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
			Assert.Equal(8, camera.GetTileUnitsPerPixel(new VisibleTile(new TileCoord(10, 0, 0)), 4096), 9);
			// A parent tile drawn in its place is twice as big, so a pixel spans half as many of its units.
			Assert.Equal(4, camera.GetTileUnitsPerPixel(new VisibleTile(new TileCoord(9, 0, 0)), 4096), 9);
		}

		[Fact]
		public void RejectsAnEmptyViewport()
		{
			Assert.Throws<ArgumentOutOfRangeException>(() => new MapCamera().SetViewport(0, 100));
		}
	}
}
