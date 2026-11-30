// A C# implementation of the earcut polygon triangulation algorithm.
// The algorithm and its structure follow mapbox/earcut (https://github.com/mapbox/earcut), used under its ISC licence:
//
//   ISC License
//   Copyright (c) 2016, Mapbox
//
//   Permission to use, copy, modify, and/or distribute this software for any purpose with or without fee is hereby
//   granted, provided that the above copyright notice and this permission notice appear in all copies.
//
//   THE SOFTWARE IS PROVIDED "AS IS" AND ISC DISCLAIMS ALL WARRANTIES WITH REGARD TO THIS SOFTWARE INCLUDING ALL
//   IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS. IN NO EVENT SHALL ISC BE LIABLE FOR ANY SPECIAL, DIRECT,
//   INDIRECT, OR CONSEQUENTIAL DAMAGES OR ANY DAMAGES WHATSOEVER RESULTING FROM LOSS OF USE, DATA OR PROFITS, WHETHER
//   IN AN ACTION OF CONTRACT, NEGLIGENCE OR OTHER TORTIOUS ACTION, ARISING OUT OF OR IN CONNECTION WITH THE USE OR
//   PERFORMANCE OF THIS SOFTWARE.

using System;
using System.Collections.Generic;
using System.Numerics;

namespace NativeMaps.Core.Tessellation
{
	/// <summary>
	/// Cuts a polygon (an outer ring plus optional holes) into triangles, because a GPU can only fill triangles.
	/// </summary>
	/// <remarks>
	/// The method is "ear clipping": a corner whose triangle with its two neighbours lies inside the polygon and holds
	/// no other point is an "ear"; cut it off, and repeat until one triangle is left. Holes are first joined to the
	/// outer ring by a thin two-way "bridge", turning the polygon into a single ring. For big rings, points are also
	/// sorted along a Z-order curve so the "no other point inside" check only looks at nearby points. When the data is
	/// messy (self-touching rings, as map data often is) it retries with clean-up passes rather than giving up. This is
	/// the algorithm MapLibre and Mapbox GL use.
	/// </remarks>
	public static class PolygonTriangulator
	{
		// Above this many points the Z-order index pays for itself.
		private const int HashThreshold = 80;

		/// <summary>
		/// Triangulates one polygon and appends its triangles to <paramref name="indices"/> as three point indexes each,
		/// offset by <paramref name="indexBase"/>.
		/// </summary>
		/// <param name="points">The outer ring, then each hole, one after another. Rings are not closed (no repeated first point).</param>
		/// <param name="holeStarts">Where each hole begins in <paramref name="points"/>; empty for no holes.</param>
		/// <param name="indexBase">Added to every index, for when the points will sit after others in a shared vertex buffer.</param>
		public static void Triangulate(ReadOnlySpan<Vector2> points, ReadOnlySpan<int> holeStarts, List<uint> indices, uint indexBase = 0)
		{
			var outerLength = holeStarts.Length > 0 ? holeStarts[0] : points.Length;
			var outerNode = LinkedList(points, 0, outerLength, clockwise: true);
			if (outerNode == null || outerNode.Next == outerNode.Prev)
				return;

			if (holeStarts.Length > 0)
				outerNode = EliminateHoles(points, holeStarts, outerNode);

			double minX = 0, minY = 0, invSize = 0;
			if (points.Length > HashThreshold)
			{
				minX = points[0].X;
				minY = points[0].Y;
				double maxX = minX, maxY = minY;
				for (var i = 1; i < outerLength; i++)
				{
					var p = points[i];
					if (p.X < minX) minX = p.X;
					if (p.Y < minY) minY = p.Y;
					if (p.X > maxX) maxX = p.X;
					if (p.Y > maxY) maxY = p.Y;
				}
				// The Z-order index works on 15-bit integers spanning the polygon's bounding box.
				invSize = Math.Max(maxX - minX, maxY - minY);
				invSize = invSize != 0 ? 32767 / invSize : 0;
			}

			var output = new Output(indices, indexBase);
			EarcutLinked(outerNode, output, minX, minY, invSize, 0);
		}

		private readonly struct Output(List<uint> indices, uint indexBase)
		{
			public void Add(Node a, Node b, Node c)
			{
				indices.Add(indexBase + (uint)a.I);
				indices.Add(indexBase + (uint)b.I);
				indices.Add(indexBase + (uint)c.I);
			}
		}

		private sealed class Node(int i, double x, double y)
		{
			public readonly int I = i;
			public readonly double X = x;
			public readonly double Y = y;
			public Node Prev = null!;
			public Node Next = null!;
			public int Z;
			public Node? PrevZ;
			public Node? NextZ;
			public bool Steiner;
		}

		// A circular doubly linked list of a ring's points, in the requested winding order.
		private static Node? LinkedList(ReadOnlySpan<Vector2> points, int start, int end, bool clockwise)
		{
			Node? last = null;
			if (clockwise == (SignedArea(points, start, end) > 0))
			{
				for (var i = start; i < end; i++)
					last = InsertNode(i, points[i], last);
			}
			else
			{
				for (var i = end - 1; i >= start; i--)
					last = InsertNode(i, points[i], last);
			}

			if (last != null && SamePosition(last, last.Next))
			{
				RemoveNode(last);
				last = last.Next;
			}
			return last;
		}

		// Removes repeated and collinear points.
		private static Node? FilterPoints(Node? start, Node? end = null)
		{
			if (start == null)
				return null;
			end ??= start;

			var p = start;
			bool again;
			do
			{
				again = false;
				if (!p.Steiner && (SamePosition(p, p.Next) || Area(p.Prev, p, p.Next) == 0))
				{
					RemoveNode(p);
					p = end = p.Prev;
					if (p == p.Next)
						break;
					again = true;
				}
				else
				{
					p = p.Next;
				}
			}
			while (again || p != end);

			return end;
		}

		// The main loop: cut ears until none are left, falling back to clean-up passes when stuck.
		private static void EarcutLinked(Node? ear, Output output, double minX, double minY, double invSize, int pass)
		{
			if (ear == null)
				return;

			if (pass == 0 && invSize != 0)
				IndexCurve(ear, minX, minY, invSize);

			var stop = ear;
			while (ear.Prev != ear.Next)
			{
				var prev = ear.Prev;
				var next = ear.Next;

				if (invSize != 0 ? IsEarHashed(ear, minX, minY, invSize) : IsEar(ear))
				{
					output.Add(prev, ear, next);
					RemoveNode(ear);
					// Skipping the next point leaves fewer thin sliver triangles.
					ear = next.Next;
					stop = next.Next;
					continue;
				}

				ear = next;
				if (ear == stop)
				{
					// A full lap found no ear. Try, in order: removing collinear points; curing small self-intersections;
					// splitting the ring in two.
					if (pass == 0)
					{
						EarcutLinked(FilterPoints(ear), output, minX, minY, invSize, 1);
					}
					else if (pass == 1)
					{
						var cured = CureLocalIntersections(FilterPoints(ear)!, output);
						EarcutLinked(cured, output, minX, minY, invSize, 2);
					}
					else if (pass == 2)
					{
						SplitEarcut(ear, output, minX, minY, invSize);
					}
					break;
				}
			}
		}

		private static bool IsEar(Node ear)
		{
			var a = ear.Prev;
			var b = ear;
			var c = ear.Next;
			if (Area(a, b, c) >= 0)
				return false; // a reflex corner is never an ear

			double ax = a.X, bx = b.X, cx = c.X, ay = a.Y, by = b.Y, cy = c.Y;
			var x0 = Math.Min(ax, Math.Min(bx, cx));
			var y0 = Math.Min(ay, Math.Min(by, cy));
			var x1 = Math.Max(ax, Math.Max(bx, cx));
			var y1 = Math.Max(ay, Math.Max(by, cy));

			var p = c.Next;
			while (p != a)
			{
				if (p.X >= x0 && p.X <= x1 && p.Y >= y0 && p.Y <= y1 &&
					PointInTriangle(ax, ay, bx, by, cx, cy, p.X, p.Y) &&
					Area(p.Prev, p, p.Next) >= 0)
				{
					return false;
				}
				p = p.Next;
			}
			return true;
		}

		private static bool IsEarHashed(Node ear, double minX, double minY, double invSize)
		{
			var a = ear.Prev;
			var b = ear;
			var c = ear.Next;
			if (Area(a, b, c) >= 0)
				return false;

			double ax = a.X, bx = b.X, cx = c.X, ay = a.Y, by = b.Y, cy = c.Y;
			var x0 = Math.Min(ax, Math.Min(bx, cx));
			var y0 = Math.Min(ay, Math.Min(by, cy));
			var x1 = Math.Max(ax, Math.Max(bx, cx));
			var y1 = Math.Max(ay, Math.Max(by, cy));

			// Only points whose Z-order falls within the triangle's bounding box can be inside it.
			var minZ = ZOrder(x0, y0, minX, minY, invSize);
			var maxZ = ZOrder(x1, y1, minX, minY, invSize);

			var p = ear.PrevZ;
			var n = ear.NextZ;

			while (p != null && p.Z >= minZ && n != null && n.Z <= maxZ)
			{
				if (BlocksEar(p, a, c, ax, ay, bx, by, cx, cy, x0, y0, x1, y1))
					return false;
				p = p.PrevZ;
				if (BlocksEar(n, a, c, ax, ay, bx, by, cx, cy, x0, y0, x1, y1))
					return false;
				n = n.NextZ;
			}
			while (p != null && p.Z >= minZ)
			{
				if (BlocksEar(p, a, c, ax, ay, bx, by, cx, cy, x0, y0, x1, y1))
					return false;
				p = p.PrevZ;
			}
			while (n != null && n.Z <= maxZ)
			{
				if (BlocksEar(n, a, c, ax, ay, bx, by, cx, cy, x0, y0, x1, y1))
					return false;
				n = n.NextZ;
			}
			return true;
		}

		private static bool BlocksEar(Node p, Node a, Node c, double ax, double ay, double bx, double by, double cx, double cy, double x0, double y0, double x1, double y1) =>
			p.X >= x0 && p.X <= x1 && p.Y >= y0 && p.Y <= y1 && p != a && p != c &&
			PointInTriangle(ax, ay, bx, by, cx, cy, p.X, p.Y) &&
			Area(p.Prev, p, p.Next) >= 0;

		// Cuts off a triangle wherever two edges a step apart cross each other.
		private static Node? CureLocalIntersections(Node start, Output output)
		{
			var p = start;
			do
			{
				var a = p.Prev;
				var b = p.Next.Next;
				if (!SamePosition(a, b) && Intersects(a, p, p.Next, b) && LocallyInside(a, b) && LocallyInside(b, a))
				{
					output.Add(a, p, b);
					RemoveNode(p);
					RemoveNode(p.Next);
					p = start = b;
				}
				p = p.Next;
			}
			while (p != start);

			return FilterPoints(p);
		}

		// Last resort: find a diagonal inside the polygon, split along it, and triangulate each half.
		private static void SplitEarcut(Node start, Output output, double minX, double minY, double invSize)
		{
			var a = start;
			do
			{
				var b = a.Next.Next;
				while (b != a.Prev)
				{
					if (a.I != b.I && IsValidDiagonal(a, b))
					{
						var c = SplitPolygon(a, b);
						var first = FilterPoints(a, a.Next);
						var second = FilterPoints(c, c.Next);
						EarcutLinked(first, output, minX, minY, invSize, 0);
						EarcutLinked(second, output, minX, minY, invSize, 0);
						return;
					}
					b = b.Next;
				}
				a = a.Next;
			}
			while (a != start);
		}

		// Joins every hole to the outer ring, left to right, giving one ring with no holes.
		private static Node EliminateHoles(ReadOnlySpan<Vector2> points, ReadOnlySpan<int> holeStarts, Node outerNode)
		{
			var queue = new List<Node>(holeStarts.Length);
			for (var i = 0; i < holeStarts.Length; i++)
			{
				var start = holeStarts[i];
				var end = i < holeStarts.Length - 1 ? holeStarts[i + 1] : points.Length;
				var list = LinkedList(points, start, end, clockwise: false);
				if (list == null)
					continue;
				if (list == list.Next)
					list.Steiner = true;
				queue.Add(GetLeftmost(list));
			}
			queue.Sort((a, b) => a.X.CompareTo(b.X));

			foreach (var hole in queue)
				outerNode = EliminateHole(hole, outerNode);
			return outerNode;
		}

		private static Node EliminateHole(Node hole, Node outerNode)
		{
			var bridge = FindHoleBridge(hole, outerNode);
			if (bridge == null)
				return outerNode;

			var bridgeReverse = SplitPolygon(bridge, hole);
			FilterPoints(bridgeReverse, bridgeReverse.Next);
			return FilterPoints(bridge, bridge.Next)!;
		}

		// David Eberly's method: cast a ray left from the hole's leftmost point, and connect to the best visible outer point.
		private static Node? FindHoleBridge(Node hole, Node outerNode)
		{
			var p = outerNode;
			double hx = hole.X, hy = hole.Y;
			var qx = double.NegativeInfinity;
			Node? m = null;

			do
			{
				if (hy <= p.Y && hy >= p.Next.Y && p.Next.Y != p.Y)
				{
					var x = p.X + (hy - p.Y) * (p.Next.X - p.X) / (p.Next.Y - p.Y);
					if (x <= hx && x > qx)
					{
						qx = x;
						m = p.X < p.Next.X ? p : p.Next;
						if (x == hx)
							return m; // the hole touches the outer edge here
					}
				}
				p = p.Next;
			}
			while (p != outerNode);

			if (m == null)
				return null;

			// If points sit inside the triangle (hole point, ray hit, chosen endpoint), pick the one at the smallest
			// angle to the ray instead, so the bridge crosses nothing.
			var stop = m;
			double mx = m.X, my = m.Y;
			var tanMin = double.PositiveInfinity;
			p = m;
			do
			{
				if (hx >= p.X && p.X >= mx && hx != p.X &&
					PointInTriangle(hy < my ? hx : qx, hy, mx, my, hy < my ? qx : hx, hy, p.X, p.Y))
				{
					var tan = Math.Abs(hy - p.Y) / (hx - p.X);
					if (LocallyInside(p, hole) &&
						(tan < tanMin || (tan == tanMin && (p.X > m.X || (p.X == m.X && SectorContainsSector(m, p))))))
					{
						m = p;
						tanMin = tan;
					}
				}
				p = p.Next;
			}
			while (p != stop);

			return m;
		}

		private static bool SectorContainsSector(Node m, Node p) =>
			Area(m.Prev, m, p.Prev) < 0 && Area(p.Next, m, m.Next) < 0;

		// Links the ring's points in Z-order (in PrevZ/NextZ) alongside their ring order.
		private static void IndexCurve(Node start, double minX, double minY, double invSize)
		{
			var p = start;
			do
			{
				if (p.Z == 0)
					p.Z = ZOrder(p.X, p.Y, minX, minY, invSize);
				p.PrevZ = p.Prev;
				p.NextZ = p.Next;
				p = p.Next;
			}
			while (p != start);

			p.PrevZ!.NextZ = null;
			p.PrevZ = null;
			SortLinked(p);
		}

		// Simon Tatham's merge sort for linked lists, on the Z links.
		private static Node? SortLinked(Node? list)
		{
			var inSize = 1;
			int numMerges;
			do
			{
				var p = list;
				list = null;
				Node? tail = null;
				numMerges = 0;

				while (p != null)
				{
					numMerges++;
					var q = p;
					var pSize = 0;
					for (var i = 0; i < inSize; i++)
					{
						pSize++;
						q = q.NextZ;
						if (q == null)
							break;
					}
					var qSize = inSize;

					while (pSize > 0 || (qSize > 0 && q != null))
					{
						Node e;
						if (pSize != 0 && (qSize == 0 || q == null || p!.Z <= q.Z))
						{
							e = p!;
							p = p!.NextZ;
							pSize--;
						}
						else
						{
							e = q!;
							q = q!.NextZ;
							qSize--;
						}

						if (tail != null)
							tail.NextZ = e;
						else
							list = e;
						e.PrevZ = tail;
						tail = e;
					}
					p = q;
				}

				tail!.NextZ = null;
				inSize *= 2;
			}
			while (numMerges > 1);

			return list;
		}

		// Interleaves the bits of x and y (scaled to 15 bits) so points near each other get near numbers.
		private static int ZOrder(double x, double y, double minX, double minY, double invSize)
		{
			var ix = (int)((x - minX) * invSize);
			var iy = (int)((y - minY) * invSize);

			ix = (ix | (ix << 8)) & 0x00FF00FF;
			ix = (ix | (ix << 4)) & 0x0F0F0F0F;
			ix = (ix | (ix << 2)) & 0x33333333;
			ix = (ix | (ix << 1)) & 0x55555555;

			iy = (iy | (iy << 8)) & 0x00FF00FF;
			iy = (iy | (iy << 4)) & 0x0F0F0F0F;
			iy = (iy | (iy << 2)) & 0x33333333;
			iy = (iy | (iy << 1)) & 0x55555555;

			return ix | (iy << 1);
		}

		private static Node GetLeftmost(Node start)
		{
			var p = start;
			var leftmost = start;
			do
			{
				if (p.X < leftmost.X || (p.X == leftmost.X && p.Y < leftmost.Y))
					leftmost = p;
				p = p.Next;
			}
			while (p != start);
			return leftmost;
		}

		private static bool PointInTriangle(double ax, double ay, double bx, double by, double cx, double cy, double px, double py) =>
			(cx - px) * (ay - py) >= (ax - px) * (cy - py) &&
			(ax - px) * (by - py) >= (bx - px) * (ay - py) &&
			(bx - px) * (cy - py) >= (cx - px) * (by - py);

		// A diagonal is usable if it stays inside the polygon and crosses no edge.
		private static bool IsValidDiagonal(Node a, Node b) =>
			a.Next.I != b.I && a.Prev.I != b.I && !IntersectsPolygon(a, b) &&
			((LocallyInside(a, b) && LocallyInside(b, a) && MiddleInside(a, b) &&
				(Area(a.Prev, a, b.Prev) != 0 || Area(a, b.Prev, b) != 0)) ||
			 (SamePosition(a, b) && Area(a.Prev, a, a.Next) > 0 && Area(b.Prev, b, b.Next) > 0));

		// Twice the signed area of triangle pqr; the sign gives the turn direction.
		private static double Area(Node p, Node q, Node r) =>
			(q.Y - p.Y) * (r.X - q.X) - (q.X - p.X) * (r.Y - q.Y);

		private static bool SamePosition(Node a, Node b) => a.X == b.X && a.Y == b.Y;

		private static bool Intersects(Node p1, Node q1, Node p2, Node q2)
		{
			var o1 = Math.Sign(Area(p1, q1, p2));
			var o2 = Math.Sign(Area(p1, q1, q2));
			var o3 = Math.Sign(Area(p2, q2, p1));
			var o4 = Math.Sign(Area(p2, q2, q1));

			if (o1 != o2 && o3 != o4)
				return true;
			if (o1 == 0 && OnSegment(p1, p2, q1))
				return true;
			if (o2 == 0 && OnSegment(p1, q2, q1))
				return true;
			if (o3 == 0 && OnSegment(p2, p1, q2))
				return true;
			if (o4 == 0 && OnSegment(p2, q1, q2))
				return true;
			return false;
		}

		// For collinear p, q, r: whether q lies on segment pr.
		private static bool OnSegment(Node p, Node q, Node r) =>
			q.X <= Math.Max(p.X, r.X) && q.X >= Math.Min(p.X, r.X) && q.Y <= Math.Max(p.Y, r.Y) && q.Y >= Math.Min(p.Y, r.Y);

		private static bool IntersectsPolygon(Node a, Node b)
		{
			var p = a;
			do
			{
				if (p.I != a.I && p.Next.I != a.I && p.I != b.I && p.Next.I != b.I && Intersects(p, p.Next, a, b))
					return true;
				p = p.Next;
			}
			while (p != a);
			return false;
		}

		private static bool LocallyInside(Node a, Node b) =>
			Area(a.Prev, a, a.Next) < 0
				? Area(a, b, a.Next) >= 0 && Area(a, a.Prev, b) >= 0
				: Area(a, b, a.Prev) < 0 || Area(a, a.Next, b) < 0;

		private static bool MiddleInside(Node a, Node b)
		{
			var p = a;
			var inside = false;
			var px = (a.X + b.X) / 2;
			var py = (a.Y + b.Y) / 2;
			do
			{
				if (((p.Y > py) != (p.Next.Y > py)) && p.Next.Y != p.Y &&
					(px < (p.Next.X - p.X) * (py - p.Y) / (p.Next.Y - p.Y) + p.X))
				{
					inside = !inside;
				}
				p = p.Next;
			}
			while (p != a);
			return inside;
		}

		// Joins a and b with a two-way bridge. Within one ring this splits it in two; between a hole and the outer ring
		// it merges them into one. Returns the copy of b on the new side.
		private static Node SplitPolygon(Node a, Node b)
		{
			var a2 = new Node(a.I, a.X, a.Y);
			var b2 = new Node(b.I, b.X, b.Y);
			var an = a.Next;
			var bp = b.Prev;

			a.Next = b;
			b.Prev = a;

			a2.Next = an;
			an.Prev = a2;

			b2.Next = a2;
			a2.Prev = b2;

			bp.Next = b2;
			b2.Prev = bp;

			return b2;
		}

		private static Node InsertNode(int i, Vector2 point, Node? last)
		{
			var p = new Node(i, point.X, point.Y);
			if (last == null)
			{
				p.Prev = p;
				p.Next = p;
			}
			else
			{
				p.Next = last.Next;
				p.Prev = last;
				last.Next.Prev = p;
				last.Next = p;
			}
			return p;
		}

		private static void RemoveNode(Node p)
		{
			p.Next.Prev = p.Prev;
			p.Prev.Next = p.Next;
			if (p.PrevZ != null)
				p.PrevZ.NextZ = p.NextZ;
			if (p.NextZ != null)
				p.NextZ.PrevZ = p.PrevZ;
		}

		private static double SignedArea(ReadOnlySpan<Vector2> points, int start, int end)
		{
			double sum = 0;
			for (int i = start, j = end - 1; i < end; j = i++)
				sum += ((double)points[j].X - points[i].X) * ((double)points[i].Y + points[j].Y);
			return sum;
		}
	}
}
