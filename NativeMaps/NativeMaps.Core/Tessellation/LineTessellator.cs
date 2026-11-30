using System;
using System.Collections.Generic;
using System.Numerics;

namespace NativeMaps.Core.Tessellation
{
	/// <summary>
	/// Turns a line (a road, a river, a border) into triangles the GPU can fill: a strip of quads along the line, two
	/// vertices at each point, one on each side.
	/// </summary>
	/// <remarks>
	/// At a corner the two sides meet at a "miter": the point where the offset edges of both segments cross. On sharp
	/// corners that point shoots far out, so past <see cref="MiterLimit"/> times the half width the corner is cut flat
	/// instead (a "bevel"): each segment ends square and a small triangle fills the gap on the outside of the turn.
	/// Line ends are square and flush with the end point ("butt" caps). A closed ring is drawn as a line back to its
	/// start, so its first corner is a butt join rather than a miter.
	/// Not thread-safe: it reuses one scratch list. Use one per thread.
	/// </remarks>
	public sealed class LineTessellator
	{
		/// <summary>MapLibre's default: corners sharper than about 60 degrees become bevels.</summary>
		public const float MiterLimit = 2f;

		private readonly List<Vector2> _points = new();

		/// <summary>
		/// Appends the triangles for one line to <paramref name="vertices"/> and <paramref name="indices"/>. Indexes count
		/// from the start of <paramref name="vertices"/>, so many lines can share one vertex buffer.
		/// </summary>
		public void Tessellate(ReadOnlySpan<Vector2> line, bool closed, List<LineVertex> vertices, List<uint> indices)
		{
			_points.Clear();
			foreach (var point in line)
			{
				if (_points.Count == 0 || _points[^1] != point)
					_points.Add(point);
			}
			if (closed && _points.Count > 2)
			{
				if (_points[^1] == _points[0])
					_points.RemoveAt(_points.Count - 1);
				_points.Add(_points[0]);
			}
			if (_points.Count < 2)
				return;

			var points = _points;
			var along = 0f; // the distance from the line's start to the current point, for dashes
			var (prevLeft, prevRight) = AddPair(vertices, points[0], Normal(points[0], points[1]), along);

			for (var i = 1; i < points.Count - 1; i++)
			{
				var point = points[i];
				along += Vector2.Distance(points[i - 1], point);
				var normalIn = Normal(points[i - 1], point);
				var normalOut = Normal(point, points[i + 1]);

				// The miter direction halves the angle between the two normals; its length grows as the corner sharpens.
				var sum = normalIn + normalOut;
				var sumLength = sum.Length();
				if (sumLength > 1e-6f)
				{
					var miter = sum / sumLength;
					var scale = 1f / Vector2.Dot(miter, normalIn);
					if (scale <= MiterLimit)
					{
						var (left, right) = AddPair(vertices, point, miter * scale, along);
						AddQuad(indices, prevLeft, prevRight, left, right);
						(prevLeft, prevRight) = (left, right);
						continue;
					}
				}

				// Bevel: end the incoming segment square, start the outgoing one square, and fill the outer gap.
				var (endLeft, endRight) = AddPair(vertices, point, normalIn, along);
				AddQuad(indices, prevLeft, prevRight, endLeft, endRight);
				var (startLeft, startRight) = AddPair(vertices, point, normalOut, along);
				var center = (uint)vertices.Count;
				vertices.Add(new LineVertex(point, Vector2.Zero, along));

				// Turning toward the left side means the right side is on the outside of the corner, and the reverse.
				var turn = Cross(point - points[i - 1], points[i + 1] - point);
				if (turn > 0)
				{
					indices.Add(center);
					indices.Add(endRight);
					indices.Add(startRight);
				}
				else
				{
					indices.Add(center);
					indices.Add(endLeft);
					indices.Add(startLeft);
				}
				(prevLeft, prevRight) = (startLeft, startRight);
			}

			along += Vector2.Distance(points[^2], points[^1]);
			var lastNormal = Normal(points[^2], points[^1]);
			var (lastLeft, lastRight) = AddPair(vertices, points[^1], lastNormal, along);
			AddQuad(indices, prevLeft, prevRight, lastLeft, lastRight);
		}

		// The unit vector at a right angle to segment a-b, on its left side.
		private static Vector2 Normal(Vector2 a, Vector2 b)
		{
			var direction = Vector2.Normalize(b - a);
			return new Vector2(-direction.Y, direction.X);
		}

		private static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;

		private static (uint Left, uint Right) AddPair(List<LineVertex> vertices, Vector2 point, Vector2 extrusion, float along)
		{
			var left = (uint)vertices.Count;
			vertices.Add(new LineVertex(point, extrusion, along));
			vertices.Add(new LineVertex(point, -extrusion, along));
			return (left, left + 1);
		}

		private static void AddQuad(List<uint> indices, uint prevLeft, uint prevRight, uint left, uint right)
		{
			indices.Add(prevLeft);
			indices.Add(prevRight);
			indices.Add(left);
			indices.Add(prevRight);
			indices.Add(right);
			indices.Add(left);
		}
	}
}
