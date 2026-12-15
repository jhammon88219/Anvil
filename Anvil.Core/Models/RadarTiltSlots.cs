using System;
using System.Collections.Generic;
using Anvil.Services;

namespace Anvil.Models
{
	/// <summary>One live (chunks) cut of a higher tilt: the volume it was scanned in, when that cut began, its file.</summary>
	public sealed record RadarLiveCut(DateTimeOffset VolumeStart, DateTimeOffset ScanTime, string Url);

	/// <summary>
	/// Where one loop frame's picture at a higher tilt comes from: the archive volume to cut (<paramref name="VolumeKey"/>),
	/// a live cut (<paramref name="LiveUrl"/>), or both, when the live feed already cut that same volume.
	/// </summary>
	public readonly record struct RadarTiltSlot(string? VolumeKey, string? LiveUrl);

	/// <summary>
	/// Lines a higher tilt up with the loop. The loop is always the BASE tilt's frames; a higher tilt has (as a rule) one cut
	/// per volume, so the frames of one volume share it.
	/// </summary>
	/// <remarks>
	/// <code>
	///   archive frame (and its rescans)  that volume's cut; a live cut of the same volume stands in for it
	///   held frame / live frame          the newest cut scanned before the next frame began, so the last frame always
	///                                    has the newest cut there is; with none, the newest archive volume's
	/// </code>
	/// </remarks>
	public static class RadarTiltSlots
	{
		/// <summary>An archive key and a live volume name the same volume within this (the engine's SameScanSlack).</summary>
		public static readonly TimeSpan SameVolumeSlack = TimeSpan.FromSeconds(30);

		/// <param name="keys">The loop's frame keys; held live frames are in it, the live frame after them is not.</param>
		/// <param name="times">Each frame's scan time, where known.</param>
		/// <param name="frameCount">Every frame, the live one included.</param>
		/// <param name="live">The tilt's live cuts, oldest first.</param>
		public static RadarTiltSlot[] For(IReadOnlyList<string> keys, IReadOnlyList<DateTimeOffset?> times, int frameCount,
			IReadOnlyList<RadarLiveCut> live)
		{
			var slots = new RadarTiltSlot[Math.Max(0, frameCount)];
			string? newestKey = null;
			DateTimeOffset? newestStart = null;
			for (var i = 0; i < slots.Length; i++)
			{
				if (i < keys.Count && !RadarFrameKey.IsHeld(keys[i]))
				{
					newestKey = RadarFrameKey.VolumeKey(keys[i]);
					newestStart = Level2RadarService.ParseVolumeTime(newestKey);
					slots[i] = new RadarTiltSlot(newestKey, LiveCutOf(newestStart, live));
					continue;
				}
				var next = i + 1 < slots.Length && i + 1 < times.Count ? times[i + 1] : null;
				RadarLiveCut? cut = null;
				for (var c = live.Count - 1; c >= 0 && cut is null; c--)
				{
					if (next is null || live[c].ScanTime < next) cut = live[c];
				}
				// A cut older than the newest archive volume is no better than that volume's own.
				slots[i] = cut is not null && (newestStart is not { } start || cut.ScanTime >= start)
					? new RadarTiltSlot(null, cut.Url)
					: new RadarTiltSlot(newestKey, LiveCutOf(newestStart, live));
			}
			return slots;
		}

		private static string? LiveCutOf(DateTimeOffset? volumeStart, IReadOnlyList<RadarLiveCut> live)
		{
			if (volumeStart is not { } start) return null;
			for (var c = live.Count - 1; c >= 0; c--)
			{
				if ((live[c].VolumeStart - start).Duration() <= SameVolumeSlack) return live[c].Url;
			}
			return null;
		}
	}
}
