using System;
using System.Collections.Generic;
using System.Numerics;
using NativeMaps.Core.Tiles;

namespace NativeMaps.Core.Cameras
{
	/// <summary>
	/// Where the map is looking: a center point, a zoom level, a rotation (bearing), a tilt (pitch) and the size of the
	/// view. It converts between screen pixels and world positions, applies pan, zoom, rotate and tilt gestures, and
	/// says which tiles cover the view.
	/// </summary>
	/// <remarks>
	/// Zoom follows the MapLibre convention: at zoom z the whole world is <see cref="TileSize"/> * 2^z pixels across.
	/// <para>
	/// The camera is a pinhole camera looking at the view's center. Untilted, it hangs straight above that point, at the
	/// distance where one world pixel at the center is exactly one screen pixel. Tilting swings it back toward the bottom
	/// of the screen around the center point, so the top of the view looks farther away. Rotating turns the map under it.
	/// The field of view matches MapLibre's (about 36.87 degrees top to bottom), so the same tilt looks the same.
	/// </para>
	/// Pixels are device-independent (DIPs); the view scales them for high-DPI screens. All maths is double precision,
	/// relative to the view center, so it stays exact at deep zooms.
	/// </remarks>
	public sealed class MapCamera
	{
		/// <summary>How many pixels one tile spans when the map's zoom equals the tile's zoom. Protomaps tiles are drawn at 512.</summary>
		public const double TileSize = 512;

		/// <summary>The vertical field of view in radians: atan(3/4) * 2, MapLibre's value.</summary>
		public const double FieldOfView = 0.6435011087932844;

		private WorldPoint _center = new(0.5, 0.5);
		private double _zoom;
		private double _minZoom;
		private double _maxZoom = 22;
		private double _bearing;
		private double _pitch;
		private double _maxPitch = 60;

		public double ViewportWidth { get; private set; } = 1;

		public double ViewportHeight { get; private set; } = 1;

		public double MinZoom
		{
			get => _minZoom;
			set
			{
				_minZoom = value;
				Zoom = _zoom;
			}
		}

		public double MaxZoom
		{
			get => _maxZoom;
			set
			{
				_maxZoom = value;
				Zoom = _zoom;
			}
		}

		/// <summary>The zoom level, kept between <see cref="MinZoom"/> and <see cref="MaxZoom"/>.</summary>
		public double Zoom
		{
			get => _zoom;
			set => _zoom = Math.Clamp(value, _minZoom, _maxZoom);
		}

		/// <summary>The compass direction at the top of the view, in degrees clockwise from north (0 to 360).</summary>
		public double Bearing
		{
			get => _bearing;
			set
			{
				var wrapped = value % 360.0;
				_bearing = wrapped < 0 ? wrapped + 360.0 : wrapped;
			}
		}

		/// <summary>The tilt in degrees: 0 looks straight down; larger values look toward the horizon.</summary>
		public double Pitch
		{
			get => _pitch;
			set => _pitch = Math.Clamp(value, 0, _maxPitch);
		}

		/// <summary>
		/// The steepest tilt allowed, 60 degrees by default (MapLibre's default too). Up to 60 the whole view stays on
		/// the ground; past it the top of the view would start to show the sky above the horizon, which is not drawn yet.
		/// </summary>
		public double MaxPitch
		{
			get => _maxPitch;
			set
			{
				_maxPitch = Math.Clamp(value, 0, 60);
				Pitch = _pitch;
			}
		}

		/// <summary>The world position at the middle of the view. X wraps around the world; Y stops at the top and bottom edges.</summary>
		public WorldPoint CenterWorld
		{
			get => _center;
			set => _center = new WorldPoint(Wrap(value.X), Math.Clamp(value.Y, 0.0, 1.0));
		}

		/// <summary>The place at the middle of the view.</summary>
		public GeoPoint Center
		{
			get => WebMercator.ToGeo(_center);
			set => CenterWorld = WebMercator.ToWorld(value);
		}

		/// <summary>How many pixels the whole world spans at the current zoom.</summary>
		public double WorldSize => TileSize * Math.Pow(2.0, _zoom);

		/// <summary>How far the camera is from the view's center point, in pixels; also the pinhole's focal length.</summary>
		public double CameraDistance => 0.5 * ViewportHeight / Math.Tan(FieldOfView / 2);

		/// <summary>
		/// The center and zoom that frame a box on the map in the view, inside <paramref name="padding"/>, at the current
		/// bearing: the box fills the padded area across or down, whichever it reaches first. The camera is not moved;
		/// set <see cref="CenterWorld"/> and <see cref="Zoom"/> from the result, or glide there.
		/// </summary>
		/// <param name="southWest">The box's south-west corner.</param>
		/// <param name="northEast">
		/// The box's north-east corner. Its longitude may go past 180 for a box that crosses the antimeridian (Alaska's
		/// is about 172 to 231).
		/// </param>
		/// <param name="maxZoom">A cap, so a tiny box does not zoom to street level.</param>
		/// <remarks>Tilt is not taken into account: the box is framed as if looking straight down.</remarks>
		public (WorldPoint Center, double Zoom) FitBounds(GeoPoint southWest, GeoPoint northEast, ViewPadding padding = default,
			double maxZoom = double.PositiveInfinity)
		{
			var a = WebMercator.ToWorld(southWest);
			var b = WebMercator.ToWorld(new GeoPoint(northEast.Longitude, northEast.Latitude));
			// ToWorld does not wrap longitude, so a box past 180 keeps its true width.
			var width = Math.Abs(b.X - a.X);
			var height = Math.Abs(a.Y - b.Y);
			var center = new WorldPoint((a.X + b.X) / 2, (a.Y + b.Y) / 2);

			// The box's extent along the view's axes once the map is turned to the bearing.
			var turn = _bearing * Math.PI / 180;
			var (cos, sin) = (Math.Abs(Math.Cos(turn)), Math.Abs(Math.Sin(turn)));
			var across = width * cos + height * sin;
			var down = width * sin + height * cos;
			var roomAcross = Math.Max(1, ViewportWidth - padding.Left - padding.Right);
			var roomDown = Math.Max(1, ViewportHeight - padding.Top - padding.Bottom);
			var worldSize = Math.Min(across > 0 ? roomAcross / across : double.PositiveInfinity,
				down > 0 ? roomDown / down : double.PositiveInfinity);
			var zoom = double.IsInfinity(worldSize) ? _maxZoom : Math.Log2(worldSize / TileSize);
			zoom = Math.Clamp(Math.Min(zoom, maxZoom), _minZoom, _maxZoom);

			// The padded area's middle is off the view's middle by half the difference in padding; shift the center the
			// other way, turned into world units by the bearing (screen up is the bearing's direction on the map).
			var shiftX = (padding.Right - padding.Left) / 2;
			var shiftY = (padding.Bottom - padding.Top) / 2;
			var size = TileSize * Math.Pow(2.0, zoom);
			var (c, s) = (Math.Cos(turn), Math.Sin(turn));
			center = new WorldPoint(center.X + (shiftX * c - shiftY * s) / size, center.Y + (shiftX * s + shiftY * c) / size);
			return (center, zoom);
		}

		public void SetViewport(double width, double height)
		{
			if (!(width > 0) || !(height > 0))
				throw new ArgumentOutOfRangeException(nameof(width), "The view must have a positive width and height.");
			ViewportWidth = width;
			ViewportHeight = height;
		}

		/// <summary>
		/// The ground position under a screen point, or false if the point looks above the horizon. X is not wrapped, so
		/// a point past the antimeridian gives X below 0 or above 1.
		/// </summary>
		public bool TryScreenToWorld(double screenX, double screenY, out WorldPoint world)
		{
			var d = CameraDistance;
			var (sinPitch, cosPitch) = Math.SinCos(_pitch * Math.PI / 180);

			// Solve the projection backwards for the ground point (u, v) in the rotated, center-relative frame.
			var a = (screenY - ViewportHeight / 2) / d;
			var denominator = cosPitch + a * sinPitch;
			if (denominator <= 1e-9)
			{
				world = default;
				return false;
			}
			var v = a * d / denominator;
			var depth = d - v * sinPitch;
			var u = (screenX - ViewportWidth / 2) * depth / d;

			var (dx, dy) = Unrotate(u, v);
			var worldSize = WorldSize;
			world = new WorldPoint(_center.X + dx / worldSize, _center.Y + dy / worldSize);
			return true;
		}

		/// <summary>The ground position under a screen point; throws if the point looks above the horizon (never within <see cref="MaxPitch"/>).</summary>
		public WorldPoint ScreenToWorld(double screenX, double screenY) =>
			TryScreenToWorld(screenX, screenY, out var world)
				? world
				: throw new InvalidOperationException("That point of the view looks above the horizon.");

		/// <summary>
		/// Where a world position lands on screen, or false if it is behind the camera (possible in a tilted view for
		/// ground below and behind the bottom edge). X is not wrapped.
		/// </summary>
		public bool TryWorldToScreen(WorldPoint point, out double screenX, out double screenY)
		{
			var worldSize = WorldSize;
			var (right, down, depth) = ToView((point.X - _center.X) * worldSize, (point.Y - _center.Y) * worldSize);
			var d = CameraDistance;
			if (depth <= d * 0.01)
			{
				screenX = screenY = 0;
				return false;
			}
			screenX = ViewportWidth / 2 + right * d / depth;
			screenY = ViewportHeight / 2 + down * d / depth;
			return true;
		}

		/// <summary>Where a world position lands on screen. X is not wrapped: pass X + 1 to place the next world copy east.</summary>
		public (double X, double Y) WorldToScreen(WorldPoint point)
		{
			var worldSize = WorldSize;
			var (right, down, depth) = ToView((point.X - _center.X) * worldSize, (point.Y - _center.Y) * worldSize);
			var d = CameraDistance;
			return (ViewportWidth / 2 + right * d / depth, ViewportHeight / 2 + down * d / depth);
		}

		/// <summary>Drags the map: the ground point under (<paramref name="fromX"/>, <paramref name="fromY"/>) moves to (<paramref name="toX"/>, <paramref name="toY"/>).</summary>
		public void Pan(double fromX, double fromY, double toX, double toY)
		{
			if (!TryScreenToWorld(fromX, fromY, out var from) || !TryScreenToWorld(toX, toY, out var to))
				return;
			CenterWorld = new WorldPoint(_center.X + from.X - to.X, _center.Y + from.Y - to.Y);
		}

		/// <summary>Zooms by <paramref name="zoomDelta"/> while keeping the place under (<paramref name="screenX"/>, <paramref name="screenY"/>) still, as a mouse-wheel zoom should.</summary>
		public void ZoomAround(double screenX, double screenY, double zoomDelta)
		{
			if (!TryScreenToWorld(screenX, screenY, out var before))
			{
				Zoom = _zoom + zoomDelta;
				return;
			}
			Zoom = _zoom + zoomDelta;
			// Moving the center moves every ground point under the screen by the same amount, so one correction is exact.
			var after = ScreenToWorld(screenX, screenY);
			CenterWorld = new WorldPoint(_center.X + before.X - after.X, _center.Y + before.Y - after.Y);
		}

		/// <summary>
		/// Which zoom of tiles to draw at the middle of the view: the whole part of the current zoom, limited to the zooms
		/// the tile source has. Past the source's deepest zoom its deepest tiles are simply drawn larger ("overzoom").
		/// </summary>
		public int GetTileZoom(int sourceMinZoom, int sourceMaxZoom)
		{
			// The small nudge stops 2.9999999 from rounding down after floating-point zoom arithmetic.
			var zoom = (int)Math.Floor(_zoom + 1e-9);
			return Math.Clamp(zoom, sourceMinZoom, Math.Min(sourceMaxZoom, TileCoord.MaxZoom));
		}

		/// <summary>
		/// The tiles that cover the view, nearest the camera first (load those first). Near the camera they are of the
		/// zoom from <see cref="GetTileZoom"/>; in a tilted view, distant ground is covered by coarser tiles, one zoom
		/// lower each time the distance from the camera doubles, just as it shrinks on screen.
		/// </summary>
		public IReadOnlyList<VisibleTile> GetVisibleTiles(int sourceMinZoom, int sourceMaxZoom)
		{
			var tileZoom = GetTileZoom(sourceMinZoom, sourceMaxZoom);
			var minZoom = Math.Min(sourceMinZoom, tileZoom);

			Span<WorldPoint> footprint = stackalloc WorldPoint[4];
			if (!TryScreenToWorld(0, 0, out footprint[0]) ||
				!TryScreenToWorld(ViewportWidth, 0, out footprint[1]) ||
				!TryScreenToWorld(ViewportWidth, ViewportHeight, out footprint[2]) ||
				!TryScreenToWorld(0, ViewportHeight, out footprint[3]))
			{
				return Array.Empty<VisibleTile>();
			}

			var search = new TileSearch(this, footprint.ToArray(), minZoom, tileZoom);
			double minX = double.MaxValue, maxX = double.MinValue;
			foreach (var corner in footprint)
			{
				minX = Math.Min(minX, corner.X);
				maxX = Math.Max(maxX, corner.X);
			}
			for (var copy = (int)Math.Floor(minX); copy <= (int)Math.Floor(maxX); copy++)
				search.Visit(new TileCoord(0, 0, 0), copy);

			search.Tiles.Sort((a, b) => a.Distance.CompareTo(b.Distance));
			var tiles = new VisibleTile[search.Tiles.Count];
			for (var i = 0; i < tiles.Length; i++)
				tiles[i] = search.Tiles[i].Tile;
			return tiles;
		}

		/// <summary>
		/// The matrix that takes a vertex in tile coordinates (0 to <paramref name="extent"/> across the tile) to Direct3D
		/// clip space, ready for a shader. System.Numerics convention: row vectors, position * matrix. Worked out in double
		/// precision relative to the view, so it stays exact at deep zooms where world positions in single precision would wobble.
		/// </summary>
		public Matrix4x4 GetTileToClip(VisibleTile tile, uint extent)
		{
			// The mapping from a ground point to clip space is affine (w included), so three samples pin it down:
			// the tile's corner, and one tile unit along each axis from it.
			var tilesPerSide = (double)(1L << tile.Tile.Z);
			var worldSize = WorldSize;
			var unit = worldSize / tilesPerSide / extent;
			var originX = ((tile.Tile.X + tile.WorldCopy * tilesPerSide) / tilesPerSide - _center.X) * worldSize;
			var originY = (tile.Tile.Y / tilesPerSide - _center.Y) * worldSize;

			var origin = ToClip(originX, originY);
			var alongX = ToClip(originX + unit, originY) - origin;
			var alongY = ToClip(originX, originY + unit) - origin;

			return new Matrix4x4(
				(float)alongX.X, (float)alongX.Y, (float)alongX.Z, (float)alongX.W,
				(float)alongY.X, (float)alongY.Y, (float)alongY.Z, (float)alongY.W,
				0, 0, 0, 0,
				(float)origin.X, (float)origin.Y, (float)origin.Z, (float)origin.W);
		}

		/// <summary>
		/// How many tile units one screen pixel spans at the view's center, for a tile of this zoom. Line widths are given in
		/// pixels; multiplying by this lays them on the ground, so they keep their width at the center and shrink with
		/// distance like everything else in a tilted view.
		/// </summary>
		public double GetTileUnitsPerPixel(VisibleTile tile, uint extent) => extent * (double)(1L << tile.Tile.Z) / WorldSize;

		// Center-relative world pixels to (right, down, depth) as seen from the camera.
		private (double Right, double Down, double Depth) ToView(double dx, double dy)
		{
			var (sinBearing, cosBearing) = Math.SinCos(_bearing * Math.PI / 180);
			var (sinPitch, cosPitch) = Math.SinCos(_pitch * Math.PI / 180);
			// Turn the map so the bearing direction points up the screen.
			var u = dx * cosBearing + dy * sinBearing;
			var v = -dx * sinBearing + dy * cosBearing;
			// Tilt: the camera sits behind the bottom of the view, looking at the center; ground farther up the screen is deeper.
			return (u, v * cosPitch, CameraDistance - v * sinPitch);
		}

		private (double Dx, double Dy) Unrotate(double u, double v)
		{
			var (sinBearing, cosBearing) = Math.SinCos(_bearing * Math.PI / 180);
			return (u * cosBearing - v * sinBearing, u * sinBearing + v * cosBearing);
		}

		// Center-relative world pixels to homogeneous clip space. Depth maps to z 0..1 between a near and far plane
		// well outside anything a view within MaxPitch can show; there is no depth test, so z only needs to stay in range.
		private Vector4D ToClip(double dx, double dy)
		{
			var (right, down, depth) = ToView(dx, dy);
			var d = CameraDistance;
			var near = d * 0.01;
			var far = d * 100;
			return new Vector4D(
				right * d / (ViewportWidth / 2),
				-down * d / (ViewportHeight / 2),
				far / (far - near) * (depth - near),
				depth);
		}

		private static double Wrap(double x)
		{
			var wrapped = x - Math.Floor(x);
			return wrapped >= 1.0 ? 0.0 : wrapped;
		}

		private readonly record struct Vector4D(double X, double Y, double Z, double W)
		{
			public static Vector4D operator -(Vector4D a, Vector4D b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z, a.W - b.W);
		}

		// Walks the tile tree from zoom 0, keeping tiles that touch the view's ground footprint and splitting them until
		// each is fine enough for its distance from the camera.
		private sealed class TileSearch
		{
			// A guard against pathological views; a full-screen tilted view needs well under a hundred.
			private const int MaxTiles = 1024;

			private readonly MapCamera _camera;
			private readonly WorldPoint[] _footprint;
			private readonly int _minZoom;
			private readonly int _maxZoom;
			private readonly double _cameraGroundX;
			private readonly double _cameraGroundY;
			private readonly double _cameraHeight;
			private readonly double _worldSize;

			public TileSearch(MapCamera camera, WorldPoint[] footprint, int minZoom, int maxZoom)
			{
				_camera = camera;
				_footprint = footprint;
				_minZoom = minZoom;
				_maxZoom = maxZoom;
				_worldSize = camera.WorldSize;
				var d = camera.CameraDistance;
				var (sinPitch, cosPitch) = Math.SinCos(camera._pitch * Math.PI / 180);
				// The point on the ground straight below the camera, and the camera's height above it.
				var (dx, dy) = camera.Unrotate(0, d * sinPitch);
				_cameraGroundX = camera._center.X * _worldSize + dx;
				_cameraGroundY = camera._center.Y * _worldSize + dy;
				_cameraHeight = d * cosPitch;
			}

			public List<(VisibleTile Tile, double Distance)> Tiles { get; } = new();

			public void Visit(TileCoord tile, int copy)
			{
				if (Tiles.Count >= MaxTiles)
					return;
				var tilesPerSide = (double)(1L << tile.Z);
				var minX = (tile.X + copy * tilesPerSide) / tilesPerSide;
				var minY = tile.Y / tilesPerSide;
				var size = 1 / tilesPerSide;
				if (!Overlaps(minX, minY, minX + size, minY + size))
					return;

				var distance = DistanceFromCamera(minX, minY, minX + size, minY + size);
				if (tile.Z < TargetZoom(distance) && tile.Z < TileCoord.MaxZoom)
				{
					for (var child = 0; child < 4; child++)
						Visit(new TileCoord(tile.Z + 1, tile.X * 2 + (child & 1), tile.Y * 2 + (child >> 1)), copy);
					return;
				}
				Tiles.Add((new VisibleTile(tile, copy), distance));
			}

			// The finest zoom a tile at this distance needs: one less per doubling of distance beyond the center's.
			private int TargetZoom(double distance)
			{
				var ratio = distance / _camera.CameraDistance;
				var drop = ratio > 1 ? (int)Math.Floor(Math.Log2(ratio)) : 0;
				return Math.Clamp(_maxZoom - drop, _minZoom, _maxZoom);
			}

			// The camera's distance to the nearest point of the tile, in pixels at the current zoom.
			private double DistanceFromCamera(double minX, double minY, double maxX, double maxY)
			{
				var nearestX = Math.Clamp(_cameraGroundX, minX * _worldSize, maxX * _worldSize) - _cameraGroundX;
				var nearestY = Math.Clamp(_cameraGroundY, minY * _worldSize, maxY * _worldSize) - _cameraGroundY;
				return Math.Sqrt(nearestX * nearestX + nearestY * nearestY + _cameraHeight * _cameraHeight);
			}

			// Whether the tile square and the footprint quadrilateral overlap (not just touch), by the separating axis test:
			// two convex shapes are apart exactly when some edge direction has their shadows not overlapping.
			private bool Overlaps(double minX, double minY, double maxX, double maxY)
			{
				const double touch = 1e-12;
				double footMinX = double.MaxValue, footMaxX = double.MinValue, footMinY = double.MaxValue, footMaxY = double.MinValue;
				foreach (var p in _footprint)
				{
					footMinX = Math.Min(footMinX, p.X);
					footMaxX = Math.Max(footMaxX, p.X);
					footMinY = Math.Min(footMinY, p.Y);
					footMaxY = Math.Max(footMaxY, p.Y);
				}
				if (footMaxX <= minX + touch || footMinX >= maxX - touch || footMaxY <= minY + touch || footMinY >= maxY - touch)
					return false;

				for (var i = 0; i < _footprint.Length; i++)
				{
					var a = _footprint[i];
					var b = _footprint[(i + 1) % _footprint.Length];
					var axisX = -(b.Y - a.Y);
					var axisY = b.X - a.X;
					double quadMin = double.MaxValue, quadMax = double.MinValue;
					foreach (var p in _footprint)
					{
						var projection = p.X * axisX + p.Y * axisY;
						quadMin = Math.Min(quadMin, projection);
						quadMax = Math.Max(quadMax, projection);
					}
					double squareMin = double.MaxValue, squareMax = double.MinValue;
					foreach (var (x, y) in new[] { (minX, minY), (maxX, minY), (maxX, maxY), (minX, maxY) })
					{
						var projection = x * axisX + y * axisY;
						squareMin = Math.Min(squareMin, projection);
						squareMax = Math.Max(squareMax, projection);
					}
					var scale = Math.Sqrt(axisX * axisX + axisY * axisY);
					if (scale == 0)
						continue;
					if (squareMax <= quadMin + touch * scale || squareMin >= quadMax - touch * scale)
						return false;
				}
				return true;
			}
		}
	}
}
