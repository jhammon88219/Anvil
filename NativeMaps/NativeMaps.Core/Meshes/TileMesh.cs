using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using NativeMaps.Core.Tessellation;
using NativeMaps.Core.Tiles;

namespace NativeMaps.Core.Meshes
{
	/// <summary>
	/// Everything needed to draw one tile, ready to copy into GPU buffers: fill triangles, line triangles, dot squares, the
	/// list of draws in style order, and the labels the tile could show. Coordinates are tile units, 0 to
	/// <see cref="Extent"/> across the tile.
	/// </summary>
	public sealed class TileMesh
	{
		/// <summary>Every mesh uses this extent; tile layers with another extent are rescaled while building.</summary>
		public const uint Extent = 4096;

		internal TileMesh(TileCoord tile, Vector2[] fillVertices, uint[] fillIndices, LineVertex[] lineVertices, uint[] lineIndices,
			CircleVertex[] circleVertices, uint[] circleIndices, PlacedIconVertex[] iconVertices, uint[] iconIndices,
			TileMeshDraw[] draws, TileLabel[] labels, TileLineLabel[] lineLabels)
		{
			IconVertices = iconVertices;
			IconIndices = iconIndices;
			Tile = tile;
			FillVertices = fillVertices;
			FillIndices = fillIndices;
			LineVertices = lineVertices;
			LineIndices = lineIndices;
			CircleVertices = circleVertices;
			CircleIndices = circleIndices;
			Draws = draws;
			Labels = labels;
			LineLabels = lineLabels;
		}

		public TileCoord Tile { get; }

		public ReadOnlyMemory<Vector2> FillVertices { get; }

		public ReadOnlyMemory<uint> FillIndices { get; }

		public ReadOnlyMemory<LineVertex> LineVertices { get; }

		public ReadOnlyMemory<uint> LineIndices { get; }

		/// <summary>Four corners per dot, for circle style layers; only the dots whose point lies inside this tile.</summary>
		public ReadOnlyMemory<CircleVertex> CircleVertices { get; }

		/// <summary>Two triangles per dot.</summary>
		public ReadOnlyMemory<uint> CircleIndices { get; }

		/// <summary>Every corner of every icon placed in this tile, for icon style layers; only icons whose point lies inside it.</summary>
		public ReadOnlyMemory<PlacedIconVertex> IconVertices { get; }

		/// <summary>The icons' triangles.</summary>
		public ReadOnlyMemory<uint> IconIndices { get; }

		public IReadOnlyList<TileMeshDraw> Draws { get; }

		/// <summary>The point labels the tile could show, for its symbol style layers. Placement each frame picks which to draw.</summary>
		public IReadOnlyList<TileLabel> Labels { get; }

		/// <summary>The labels the tile could write along lines (street names, say). Placement each frame picks where.</summary>
		public IReadOnlyList<TileLineLabel> LineLabels { get; }

		public bool IsEmpty => Draws.Count == 0 && Labels.Count == 0 && LineLabels.Count == 0;

		/// <summary>Roughly how much memory the mesh holds, for sizing caches.</summary>
		public long ByteSize =>
			(long)FillVertices.Length * Unsafe.SizeOf<Vector2>() + (long)LineVertices.Length * Unsafe.SizeOf<LineVertex>() +
			(long)CircleVertices.Length * Unsafe.SizeOf<CircleVertex>() + (long)IconVertices.Length * Unsafe.SizeOf<PlacedIconVertex>() +
			((long)FillIndices.Length + LineIndices.Length + CircleIndices.Length + IconIndices.Length) * sizeof(uint) +
			Labels.Count * 64L + LineLabels.Sum(l => 64L + l.Path.Count * 8L);

		/// <summary>A mesh with nothing to draw: the archive has no such tile, or none of its features are styled.</summary>
		public static TileMesh Empty(TileCoord tile) => new(tile, [], [], [], [], [], [], [], [], [], [], []);
	}
}
