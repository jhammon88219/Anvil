using System;
using System.Collections.Generic;
using System.Linq;

namespace Anvil.Models
{
	/// <summary>
	/// One line round a whole watch. Its file has it county by county, and a wide line round each would be a mesh over the radar.
	/// Neighbouring counties share their border point for point (checked on live and archived watches, 2026-12-22), so a border
	/// that two of them have is inside the watch, and what is left is its edge.
	/// </summary>
	public static class WatchOutline
	{
		/// <param name="rings">The counties' rings, the first point not repeated at the end. The same ring twice counts once (a
		/// county that left the watch and came back).</param>
		/// <returns>The edge's rings, in the same form: one per separate part, and one per hole.</returns>
		public static IReadOnlyList<IReadOnlyList<T>> Outer<T>(IReadOnlyList<IReadOnlyList<T>> rings) where T : struct, IEquatable<T>
		{
			// A border met a second time (either way round) goes out again.
			var edges = new HashSet<(T, T)>();
			foreach (var ring in rings.Distinct(new SameRing<T>()))
			{
				for (var i = 0; i < ring.Count; i++)
				{
					var (a, b) = (ring[i], ring[(i + 1) % ring.Count]);
					if (a.Equals(b)) continue;
					if (!edges.Remove((a, b)) && !edges.Remove((b, a))) edges.Add((a, b));
				}
			}

			var next = new Dictionary<T, List<T>>();
			foreach (var (a, b) in edges)
			{
				Link(a, b);
				Link(b, a);
			}

			// Every point has an even number of edges, so a walk that uses each edge once always comes back to its start.
			var outer = new List<IReadOnlyList<T>>();
			foreach (var start in next.Keys)
			{
				while (next[start].Count > 0)
				{
					var walk = new List<T>();
					var at = start;
					do
					{
						walk.Add(at);
						var to = next[at][^1];
						next[at].RemoveAt(next[at].Count - 1);
						next[to].Remove(at);
						at = to;
					}
					while (!at.Equals(start));
					outer.Add(walk);
				}
			}
			return outer;

			void Link(T from, T to)
			{
				if (!next.TryGetValue(from, out var list)) next[from] = list = [];
				list.Add(to);
			}
		}

		private sealed class SameRing<T> : IEqualityComparer<IReadOnlyList<T>> where T : struct, IEquatable<T>
		{
			public bool Equals(IReadOnlyList<T>? x, IReadOnlyList<T>? y) => x is not null && y is not null && x.SequenceEqual(y);

			public int GetHashCode(IReadOnlyList<T> ring) => ring.Count == 0 ? 0 : HashCode.Combine(ring.Count, ring[0], ring[ring.Count / 2]);
		}
	}
}
