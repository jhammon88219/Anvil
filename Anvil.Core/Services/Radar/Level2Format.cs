using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Anvil.Models;

namespace Anvil.Services
{
	/// <summary>
	/// NEXRAD Level II byte-format reader: the pure, stateless knowledge of how to read a
	/// DECOMPRESSED AR2V volume - Message-31 radial primitives (elevation, moments, VCP, collection
	/// time), the latest-sweep selection for the live chunks, and the lowest-tilt archive extraction.
	/// Extracted from Level2RadarService, which is left with fetch / cache / list / orchestrate. All
	/// members are static; diagnostics go to the static RadarDiagnostics (same namespace).
	/// </summary>
	internal static class Level2Format
	{
		// From the decoded records, picks the LATEST complete lowest-tilt SURVEILLANCE (reflectivity)
		// sweep - the freshest base scan available. In SAILS precip VCPs the 0.5 deg tilt is re-scanned
		// mid-volume under its own, HIGHER elevation NUMBER but at the same elevation ANGLE, so we
		// must key on angle, not number (keying on elevation-number 1 only ever found the volume-start
		// scan and missed the SAILS re-scans - the "stuck several minutes behind during an outbreak"
		// bug, verified against live KILX/KSHV volumes). We also require the cut to be a SURVEILLANCE
		// cut (reflectivity present, NO velocity): split-cut precip VCPs scan 0.5 deg twice - a long-PRT
		// surveillance cut (the reflectivity we render) and a short-PRT Doppler cut (velocity + range-
		// folded reflectivity we don't want), at the same angle but different elevation numbers; the
		// Doppler one carries a velocity moment, the surveillance one doesn't. Clear-air VCPs have a
		// single combined cut at the bottom, so when no velocity-free cut exists we fall back to the
		// latest low-tilt reflectivity cut. Returns the minimal single-tilt buffer (24-byte header +
		// leading metadata records + that cut's radials), its actual radial time, the count of such
		// low-tilt sweeps (SAILS indicator), and the VCP number.
		//
		// <paramref name="targetAngle"/> selects WHICH tilt to serve; null (the default) means the lowest,
		// i.e. everything above describes the null case. A radar scans BOTTOM-UP over the volume, so a
		// tilt's freshness floor is set by when the antenna reaches it: the lowest few tilts are cut in
		// the first ~2 min and can be served ~2-3 min old, while the top tilts aren't scanned until ~4+
		// min in, by which point their best-case age has converged on the archive's latency and there's
		// nothing left to win. Callers therefore only ask for low tilts here (see RadarViewModel's
		// LiveTiltCount). Everything below is angle-agnostic - only the reference angle changes - so the
		// SAILS-aware "latest complete sweep" selection and the Doppler-companion pairing apply to any
		// tilt. Returns null data when the requested tilt hasn't been scanned yet in this volume, which
		// is normal early in a volume and simply leaves the caller on its previous frame.
		//
		// NB the SAILS re-scan only ever repeats the BASE tilt, so a higher tilt has exactly one cut per
		// volume; the "latest of several" logic collapses to "the one, if complete". That asymmetry is
		// physical, not a limitation here: it's why the base tilt refreshes every ~1-2 min and a higher
		// tilt only once per ~4.5-min volume.
		internal static (byte[]? data, bool complete, bool velComplete, DateTimeOffset? dataTime, int sweeps, int vcp)
			SelectLatestSweep(byte[] header, List<(byte[] block, int elev)> blocks, byte[] icao, float? targetAngle = null)
		{
			var firstRadial = FirstRadialIndex(blocks);
			if (firstRadial < 0)
			{
				return (null, false, false, null, 0, 0);
			}

			// Authoritative VCP from the leading metadata record's Message 5. Fall back to the
			// best-effort Message-31 VOL-block read only if Message 5 didn't yield a real VCP. (Message 5
			// may return an UNLISTED number - it passed IsPlausibleUnlisted - and that stands; the radial
			// fallback stays known-only, since it has no table to vouch for an unfamiliar number.)
			var vcp = ReadVcpFromMetadata(blocks);
			if (vcp == 0)
			{
				var radialVcp = ReadVcp(blocks[firstRadial].block, icao);
				if (IsKnownVcp(radialVcp))
				{
					vcp = radialVcp;
				}
			}

			var cuts = GroupCuts(blocks, icao, firstRadial);

			// Lowest tilt = the minimum angle among reflectivity cuts (the 0.5 deg base; a SAILS
			// re-scan shares that exact angle). A cut at that tilt is the same physical 0.5 deg scan.
			const float tiltTol = SailsTiltTol;
			var refCuts = cuts.Where(c => c.hasRef && !float.IsNaN(c.angle)).ToList();
			if (refCuts.Count == 0)
			{
				return (null, false, false, null, 0, vcp);
			}

			// The BASE angle is always the lowest reflectivity cut. Keep it even when serving a higher
			// tilt: the SAILS sweep count below describes re-scans of the BASE tilt (a property of the
			// VCP, not of the tilt we're rendering), and anchoring it on a higher target would both fail
			// ReadSailsSweepsFromMetadata's reality check and mis-describe the volume.
			var baseAngle = refCuts.Min(c => c.angle);

			// refAngle = the tilt we actually serve. For a target, take the NEAREST reflectivity cut
			// rather than a tolerance window on the designed value, because designed and observed angles
			// differ systematically (KTLX's designed 0.88 deg scans at 0.75 deg - see docs/radar-tilts.md).
			// Too far from any cut means the antenna hasn't reached that tilt yet in this volume.
			var refAngle = baseAngle;
			if (targetAngle is { } target)
			{
				var nearest = refCuts.OrderBy(c => Math.Abs(c.angle - target)).First();
				if (Math.Abs(nearest.angle - target) > TiltMatchTol)
				{
					RadarDiagnostics.Log("svc", "sweep",
						("icao", System.Text.Encoding.ASCII.GetString(icao)), ("vcp", vcp),
						("msg", $"tilt {target:0.00}° not scanned yet (nearest cut {nearest.angle:0.00}°)"));
					return (null, false, false, null, 0, vcp);
				}
				refAngle = nearest.angle;
			}

			bool LowTilt((int start, int end, float angle, bool hasRef, bool hasVel) c)
				=> c.hasRef && !float.IsNaN(c.angle) && Math.Abs(c.angle - refAngle) <= tiltTol;

			// Prefer surveillance cuts (reflectivity, no velocity); clear-air has one combined cut. TDWR serves its Doppler
			// cuts alone and never its low-PRF surveillance cut (IsTdwrVcp) - the 1-minute surface scans become live frames.
			var tdwr = IsTdwrVcp(vcp);
			var surveillance = cuts.Where(c => !tdwr && LowTilt(c) && !c.hasVel).ToList();
			var pool = surveillance.Count > 0 ? surveillance : cuts.Where(c => LowTilt(c) && (!tdwr || c.hasVel)).ToList();

			// Designed 0.5 deg base-scan count from the VCP's elevation table (Message 5) - the PLANNED
			// SAILS count, which the observed completed-cut count under-reports mid-volume because the
			// re-scans haven't run yet when we poll a still-scanning live volume. Validated against
			// BASE angle (its lowest tilt must match the actually-observed one) so a bad parse can't
			// override with a plausible-but-wrong number. Prefer it when sane; clamp to a plausible
			// range (SAILS tops out at x3 = 4 base scans); else fall back to observed.
			//
			// Anchored on baseAngle, NOT refAngle: SAILS re-scans only ever repeat the BASE tilt, so this
			// count describes the volume regardless of which tilt we're serving. Passing a higher refAngle
			// would fail the reality check (returning 0) and drop the mode line to a bare VCP.
			var designedSweeps = ReadSailsSweepsFromMetadata(blocks, baseAngle);
			var basePool = cuts.Where(c => c.hasRef && !float.IsNaN(c.angle)
				&& Math.Abs(c.angle - baseAngle) <= tiltTol && !c.hasVel).ToList();
			var sweeps = designedSweeps is >= 1 and <= 6
				? designedSweeps
				: Math.Max(basePool.Count, 1);

			// FINISHED = the radar marked the cut's last radial END OF ELEVATION / END OF VOLUME (EndsItsCut), or a later
			// cut follows it (the antenna moved on - the fallback for anything without the status). The trailing
			// in-progress cut of a live volume is still excluded, so we never serve a half-scanned sweep.
			// Important: The status check is the ~12-15 s win (2026-10-08): waiting for a LATER cut held every live frame until
			// the next cut's first chunk landed - in clear air a 72 s sweep's first chunk, ~12-15 s after the frame
			// was really there (the live-poll timing log, tools/live_poll_report.py, measured it at a median 15.5 s).
			bool Finished(int end) =>
				end < blocks.Count || (end > 0 && EndsItsCut(blocks[end - 1].block, icao, blocks[end - 1].elev));

			var ready = pool.Where(c => Finished(c.end)).ToList();
			if (ready.Count == 0)
			{
				return (null, false, false, null, sweeps, vcp);
			}

			// Pick the cut to render and emit its PAIRED Doppler (velocity) cut so the decoded volume
			// carries both moments. In a split-cut precip VCP the 0.5 deg tilt is the surveillance cut
			// (reflectivity, no velocity) immediately followed by its Doppler companion (velocity), at
			// the same angle but the next elevation NUMBER. Writing the companion right AFTER the
			// surveillance keeps the surveillance the LOWER number, so the JS `Math.min(elevations)`
			// still picks it for reflectivity and the higher-numbered Doppler supplies velocity.
			// Clear-air VCPs have one combined cut (it carries velocity itself), so no companion.
			//
			// Pick the surveillance cut (reflectivity) to serve and its paired Doppler cut (velocity).
			// We prefer the LATEST surveillance whose Doppler companion is a COMPLETE, full-circle
			// sweep. Chasing the freshest SAILS re-scan instead serves whatever fraction of its Doppler
			// has scanned so far, and because the chunk cap freezes the in-progress volume and a
			// same-timestamp refresh is skipped, that partial wedge (e.g. a ~90 deg quarter circle) never
			// fills in - the broken frame in the log/screenshot (`vel 240rad span120`). Stepping back
			// at most one sub-scan (~1-3 min) to a complete pair keeps FULL velocity AND full
			// reflectivity. Only if NO surveillance yet has a complete companion do we fall back to the
			// freshest partial one, so the newest frame still shows velocity rather than going blank.
			// The companion is the adjacent same-angle velocity cut, written AFTER the surveillance so
			// its higher elevation number leaves the JS reflectivity pick (Math.min) on the surveillance.
			var selected = ready[^1];
			(int start, int end)? velCut = null;
			(int start, int end)? velCut2 = null; // a dual-PRF pass's second Doppler cut (FindSecondDoppler)
			bool PairPlanned(int surveillanceStart) => PlannedDopplerCuts(blocks, blocks[surveillanceStart].elev) >= 2;

			// The Doppler companion of a surveillance cut, if any - identified by VELOCITY at the SAME
			// angle (NOT reflectivity: a short-PRT Doppler's range-folded reflectivity can fail the
			// HasMoment gate-count check). Normally the immediately-following cut, but a stray 1-block
			// "orphan" cut (elevation number 0 / unparseable angle - a transition radial) can wedge
			// between the surveillance and its Doppler on SAILS/MRLE supplemental base scans (measured
			// KDVN: `#7@0.44[38..44]R #0@?[44..45] #8@0.44[45..51]RV`). Walk PAST those NaN-angle orphans
			// so those scans still pair - otherwise only the volume's FIRST base scan (the one with no
			// orphan) ever paired, freezing the displayed frame on the oldest scan for the whole volume.
			// Stop at the first cut with a REAL angle: if it's the same-angle velocity cut it's the
			// companion; otherwise the antenna has moved to another tilt and there's no companion.
			// `requireComplete` additionally demands a FINISHED, full sweep (its end status, or a later cut follows it).
			(int start, int end)? DopplerCompanion(int surveillanceStart, bool requireComplete) =>
				FindDopplerCompanion(cuts, surveillanceStart, refAngle, Finished, requireComplete);

			if (surveillance.Count > 0)
			{
				foreach (var requireComplete in new[] { true, false })
				{
					for (var s = ready.Count - 1; s >= 0; s--)
					{
						if (DopplerCompanion(ready[s].start, requireComplete) is { } comp)
						{
							// A dual-PRF pass WAITS for its second Doppler cut (~20 s after the first): a complete pass means both.
							var second = FindSecondDoppler(cuts, comp, refAngle, Finished, requireComplete: true);
							if (requireComplete && second is null && PairPlanned(ready[s].start))
							{
								continue;
							}
							selected = ready[s];
							velCut = comp;
							velCut2 = second;
							break;
						}
					}

					if (velCut is not null)
					{
						break;
					}
				}
			}

			var dataTime = ReadCollectionTime(blocks[selected.start].block, icao);
			var data = BuildSingleTilt(header, blocks, firstRadial, (selected.start, selected.end), velCut, velCut2);

			// Velocity is "complete" when its full sweep is present: a split-cut's paired Doppler is a
			// FINISHED (not still-scanning) cut - its end status, or a later cut - OR, for clear-air, the selected
			// combined cut itself carries velocity. A partial Doppler (a still-scanning wedge, e.g. 120 of 720 radials) is
			// NOT complete; the live builder uses this to fall back to the previous (finished) volume
			// rather than serve a mostly-empty velocity frame.
			// A dual-PRF pass is complete only with BOTH Doppler cuts finished: waiting ~20 s for the pair beats serving a
			// frame that never gets it.
			var velComplete = surveillance.Count == 0
				? selected.hasVel
				: velCut is { } vchk && Finished(vchk.end) && (velCut2 is not null || !PairPlanned(selected.start));
			RadarDiagnostics.Log("svc", "sweep",
				("icao", System.Text.Encoding.ASCII.GetString(icao)), ("vcp", vcp),
				("velComplete", velComplete),
				("tilt", Math.Round(refAngle, 2)),
				("msg", $"sweeps={sweeps} (obs={basePool.Count} designed={designedSweeps}) refCuts={refCuts.Count} surv={surveillance.Count} @ {refAngle:0.00}° " +
					$"{(targetAngle is { } tlog ? $"(target {tlog:0.00}°, base {baseAngle:0.00}°) " : "")}" +
					$"sel=[{selected.start}..{selected.end}]({selected.end - selected.start}blk,{selected.angle:0.00}°) " +
					$"vel={(velCut is { } vlog ? $"[{vlog.start}..{vlog.end}]({vlog.end - vlog.start}blk,{(velComplete ? "complete" : "PARTIAL")})" : "NONE")} " +
					(velCut2 is { } v2log ? $"vel2=[{v2log.start}..{v2log.end}] " : "") +
					$"blocks={blocks.Count} t={(dataTime is { } d3 ? d3.ToString("HH:mm:ss") : "?")}"));

			return (data, true, velComplete, dataTime, sweeps, vcp);
		}

		// A SAILS / MRLE re-scan reads the base angle within antenna jitter - the tolerance that makes a cut "the same
		// physical 0.5 deg tilt" (SelectLatestSweep, ListBasePasses).
		internal const float SailsTiltTol = 0.12f;

		// Group consecutive same-elevation-NUMBER records into cuts, capturing each cut's elevation ANGLE (median over
		// its records - ignores the few settling radials at a cut's start) and which moments it carries.
		internal static List<(int start, int end, float angle, bool hasRef, bool hasVel)> GroupCuts(
			List<(byte[] block, int elev)> blocks, byte[] icao, int firstRadial)
		{
			var cuts = new List<(int start, int end, float angle, bool hasRef, bool hasVel)>();
			var i = firstRadial;
			while (i < blocks.Count)
			{
				var start = i;
				var num = blocks[i].elev;
				var angles = new List<float>();
				var hasRef = false;
				var hasVel = false;
				while (i < blocks.Count && blocks[i].elev == num)
				{
					var a = ElevationAngleOf(blocks[i].block, icao);
					if (!float.IsNaN(a))
					{
						angles.Add(a);
					}
					hasRef |= HasMoment(blocks[i].block, Dref);
					hasVel |= HasMoment(blocks[i].block, Dvel);
					i++;
				}
				angles.Sort();
				var angle = angles.Count > 0 ? angles[angles.Count / 2] : float.NaN;
				cuts.Add((start, i, angle, hasRef, hasVel));
			}
			return cuts;
		}

		// The Doppler companion of a surveillance cut (see SelectLatestSweep's DopplerCompanion note): the next REAL-angle
		// cut, walking past NaN-angle orphans, if it carries velocity at the same angle - and, when `requireComplete`, is
		// finished. A different tilt first means there is no companion.
		internal static (int start, int end)? FindDopplerCompanion(
			List<(int start, int end, float angle, bool hasRef, bool hasVel)> cuts, int surveillanceStart, float refAngle,
			Func<int, bool> finished, bool requireComplete)
		{
			var si = cuts.FindIndex(c => c.start == surveillanceStart);
			if (si < 0) return null;
			for (var ni = si + 1; ni < cuts.Count; ni++)
			{
				var next = cuts[ni];
				if (float.IsNaN(next.angle))
				{
					continue; // orphan filler (stray transition radial) - skip to the real next cut
				}
				var sameAngle = Math.Abs(next.angle - refAngle) <= SailsTiltTol;
				if (!(sameAngle && next.hasVel) || (requireComplete && !finished(next.end)))
				{
					return null; // a different tilt (no companion), or (when required) still mid-scan
				}
				return (next.start, next.end);
			}
			return null;
		}

		// -- THE SECOND DOPPLER CUT (dual-PRF passes, VCP 112) ----------------------------------------------------------
		// A dual-PRF pattern scans each low tilt as a surveillance cut + TWO Doppler cuts at different PRFs. One cut alone
		// either folds strong winds (low Nyquist) or blanks a ring of range-folded gates (short unambiguous range); the
		// decoder combines the two gate by gate, so a pass's frame carries both. The second cut is the next REAL-angle cut
		// after the companion, at the same angle, carrying velocity - the same test as the companion, one step further.
		internal static (int start, int end)? FindSecondDoppler(
			List<(int start, int end, float angle, bool hasRef, bool hasVel)> cuts, (int start, int end) companion, float refAngle,
			Func<int, bool> finished, bool requireComplete)
		{
			var ci = cuts.FindIndex(c => c.start == companion.start);
			if (ci < 0) return null;
			for (var ni = ci + 1; ni < cuts.Count; ni++)
			{
				var next = cuts[ni];
				if (float.IsNaN(next.angle)) continue; // orphan filler, as in FindDopplerCompanion
				var sameAngle = Math.Abs(next.angle - refAngle) <= SailsTiltTol;
				if (!(sameAngle && next.hasVel) || (requireComplete && !finished(next.end))) return null;
				return (next.start, next.end);
			}
			return null;
		}

		/// <summary>Whether a cached frame's leading metadata (the bytes after its 24-byte header) plans a dual-PRF base pass -
		/// two Doppler cuts after the first base surveillance cut. Frames cut before those were kept hold only the first.</summary>
		internal static bool PlansDualPrfBasePass(byte[] cachedFramePrefix)
		{
			if (cachedFramePrefix.Length <= 24) return false;
			var blocks = new List<(byte[] block, int elev)> { (cachedFramePrefix[24..], 0) };
			var passes = PlannedBasePassNumbers(blocks);
			return passes.Count > 0 && PlannedDopplerCuts(blocks, passes[0]) >= 2;
		}

		/// <summary>The plan's Doppler cut count after the pass whose surveillance cut has elevation number
		/// <paramref name="passNumber"/>: the consecutive same-angle waveform-2 cuts that follow it (2 = a dual-PRF pair,
		/// VCP 112). 0 when the plan doesn't read or the number isn't in it - the caller then takes what the volume scanned.</summary>
		internal static int PlannedDopplerCuts(List<(byte[] block, int elev)> blocks, int passNumber)
		{
			if (!ScanPlan.TryRead(blocks, out _, out var plan) || plan.Count == 0) return 0;
			var i = plan.FindIndex(c => c.Number == passNumber);
			if (i < 0) return 0;
			var n = 0;
			for (var j = i + 1; j < plan.Count && plan[j].Waveform == 2 && Math.Abs(plan[j].Angle - plan[i].Angle) <= SailsTiltTol; j++) n++;
			return n;
		}

		// The single-tilt buffer every frame is: 24-byte header + the leading metadata the decoder needs + the
		// surveillance cut + its Doppler companion, written AFTER (higher elevation number -> the JS reflectivity pick,
		// Math.min, stays on the surveillance while the Doppler supplies velocity).
		// A dual-PRF pass's SECOND Doppler cut follows the first (higher elevation number again), so findVelocityElevation's
		// "first cut with velocity" still lands on the companion and a decoder that knows nothing of pairs is unaffected.
		private static byte[] BuildSingleTilt(byte[] header, List<(byte[] block, int elev)> blocks, int firstRadial,
			(int start, int end) surveillance, (int start, int end)? doppler, (int start, int end)? doppler2 = null)
		{
			using var output = new MemoryStream(8 * 1024 * 1024);
			output.Write(header, 0, header.Length);
			for (var m = 0; m < firstRadial; m++) // leading metadata (Msg 5/13/15/18/...) the decoder needs
			{
				output.Write(blocks[m].block, 0, blocks[m].block.Length);
			}
			for (var k = surveillance.start; k < surveillance.end; k++) // surveillance (reflectivity) cut
			{
				output.Write(blocks[k].block, 0, blocks[k].block.Length);
			}
			if (doppler is { } vc) // paired Doppler (velocity) cut, written after -> higher elevation
			{
				for (var k = vc.start; k < vc.end; k++)
				{
					output.Write(blocks[k].block, 0, blocks[k].block.Length);
				}
				if (doppler2 is { } v2)
				{
					for (var k = v2.start; k < v2.end; k++)
					{
						output.Write(blocks[k].block, 0, blocks[k].block.Length);
					}
				}
			}
			return output.ToArray();
		}

		// -- EVERY 0.5 deg PASS OF A VOLUME (SAILS / MRLE rescans) --------------------------------------------------------
		// A SAILS / MESO-SAILS / MRLE volume scans the base tilt 2-4 times: the volume-start pass, then 1-3 RESCANS at
		// the same angle under higher elevation numbers. The loop used to show only the first (TryExtractLowestTilt keeps
		// the volume-start pair), so under MESO-SAILS x3 three of every four low-level scans never became frames -
		// measured 2026-10-08 (TiltCheck -- --sails): Enid 2026 / Sulphur 2024 hold 4 complete pairs ~99 s apart per
		// volume, Enderlin 2025 (MRLE) 2, clear air 1. Each pass is a frame of its own now (RadarFrameKey).

		/// <summary>One 0.5 deg pass: its surveillance cut, its Doppler companion (null for a clear-air combined cut, or a
		/// surveillance pass whose companion is missing), its real collection time (the first VALID radial header - not
		/// ReadCollectionTime, which reads the metadata block's stray ICAO on a volume's first cut and gets null), and WHICH
		/// pass it is (1-based, the frame key's <c>#N</c>): its place in the volume's PLAN - so a pass the volume lacks
		/// leaves its own number empty instead of sliding every later pass down one.</summary>
		internal sealed record BasePass((int Start, int End) Surveillance, (int Start, int End)? Doppler, DateTimeOffset? Time, int Pass,
			(int Start, int End)? Doppler2 = null);

		/// <summary>Every FINISHED base-tilt pass in <paramref name="blocks"/>, in scan order - SelectLatestSweep's cut
		/// grouping and companion pairing (requireComplete), so a pass here is a frame the live selector would serve.</summary>
		/// <remarks>Important: WHICH cuts are base passes comes from the PLAN's elevation NUMBERS (Message 5, the same rule as
		/// <see cref="PlannedBasePasses"/>) whenever it reads - never from measured angles alone. Measured angles jitter
		/// ~0.1 deg: KTLH 2026-10-10 05:38:38 read its volume-start pass at 0.57 deg and SAILS 1 at 0.44 deg, so "within SailsTiltTol
		/// of the lowest measured angle" dropped pass 1, every later pass took the number before it (#2 showed SAILS 2's
		/// scan), the planned #4 came back empty and its scrubber cell never filled. The window can't simply widen: KEVX's
		/// VCP 112 plans a separate 0.44 deg tilt only 0.13 deg above its 0.31 deg base. The angle rule stays the fallback for a
		/// volume with no readable plan, numbering its passes in scan order as before.</remarks>
		internal static List<BasePass> ListBasePasses(List<(byte[] block, int elev)> blocks, byte[] icao)
		{
			var passes = new List<BasePass>();
			var firstRadial = FirstRadialIndex(blocks);
			if (firstRadial < 0) return passes;
			var cuts = GroupCuts(blocks, icao, firstRadial);
			var refCuts = cuts.Where(c => c.hasRef && !float.IsNaN(c.angle)).ToList();
			if (refCuts.Count == 0) return passes;
			var baseAngle = refCuts.Min(c => c.angle);
			bool LowTilt((int start, int end, float angle, bool hasRef, bool hasVel) c)
				=> c.hasRef && !float.IsNaN(c.angle) && Math.Abs(c.angle - baseAngle) <= SailsTiltTol;
			bool Finished(int end) =>
				end < blocks.Count || (end > 0 && EndsItsCut(blocks[end - 1].block, icao, blocks[end - 1].elev));

			// The plan's base-pass elevation numbers, if the plan reads AND the volume scanned at least one of them.
			var planned = PlannedBasePassNumbers(blocks);
			var byPlan = planned.Count > 0 && cuts.Any(c => c.hasRef && planned.Contains(blocks[c.start].elev));
			var candidates = byPlan
				? cuts.Where(c => c.hasRef && planned.Contains(blocks[c.start].elev)).ToList()
				: cuts.Where(LowTilt).ToList();

			var surveillance = candidates.Where(c => !c.hasVel).ToList();
			var combined = surveillance.Count == 0; // clear-air: one combined (reflectivity + velocity) cut per pass
			var inScanOrder = 0;
			// By PLAN every candidate is a pass: one that carries velocity itself stands alone (clear air; TDWR's surface
			// scans), one without pairs with its Doppler companion. Skipping the velocity-carrying ones here is what kept
			// TDWR's 1-minute scans out of the loop. Without a plan, the scan-order rule stays as it was.
			foreach (var s in byPlan || combined ? candidates : surveillance)
			{
				inScanOrder++;
				if (!Finished(s.end)) continue;
				// The companion is judged against the pass's OWN measured angle when the plan picked it (back-to-back cuts of
				// one tilt agree to a few hundredths), not the lowest angle in the volume, which may be another pass's jitter.
				var pairAngle = byPlan && !float.IsNaN(s.angle) ? s.angle : baseAngle;
				var standsAlone = byPlan ? s.hasVel : combined;
				var doppler = standsAlone ? null : FindDopplerCompanion(cuts, s.start, pairAngle, Finished, requireComplete: true);
				// A dual-PRF pass is FINISHED only with its second Doppler cut while that cut is still COMING (begun, or nothing
				// after the companion yet): a frame served before it would draw without the pair (a blank range-folded ring, more
				// folds) and never be re-cut. A volume that simply lacks it keeps the pass on one cut - never loses the frame.
				(int start, int end)? doppler2 = null;
				if (doppler is { } d1)
				{
					doppler2 = FindSecondDoppler(cuts, d1, pairAngle, Finished, requireComplete: true);
					if (doppler2 is null && byPlan && PlannedDopplerCuts(blocks, blocks[s.start].elev) >= 2
						&& (FindSecondDoppler(cuts, d1, pairAngle, Finished, requireComplete: false) is not null || d1.end >= blocks.Count))
					{
						continue;
					}
				}
				var pass = byPlan ? planned.IndexOf(blocks[s.start].elev) + 1 : inScanOrder;
				if (passes.Any(p => p.Pass == pass)) continue; // one cut split in two (a stray orphan mid-sweep): keep the first
				passes.Add(new BasePass((s.start, s.end), doppler, FirstRadialTime(blocks, s.start, s.end, icao), pass,
					doppler2 is { } d2 ? (d2.start, d2.end) : null));
			}
			return passes;
		}

		/// <summary>The collection time of the first radial in records [start, end) whose header validates (ms-of-day,
		/// date, azimuth, angle, and the cut's own elevation number) - skips the metadata block a volume's first cut can
		/// begin on.</summary>
		internal static DateTimeOffset? FirstRadialTime(List<(byte[] block, int elev)> blocks, int start, int end, byte[] icao)
		{
			for (var k = start; k < end; k++)
			{
				var b = blocks[k].block;
				for (var p = 0; p + 28 <= b.Length; p++)
				{
					if (b[p] != icao[0] || b[p + 1] != icao[1] || b[p + 2] != icao[2] || b[p + 3] != icao[3]) continue;
					var ms = ((uint)b[p + 4] << 24) | ((uint)b[p + 5] << 16) | ((uint)b[p + 6] << 8) | b[p + 7];
					var julian = (b[p + 8] << 8) | b[p + 9];
					if (ms > 86_400_000 || julian <= 0 || b[p + 22] != blocks[k].elev) continue;
					var az = System.Buffers.Binary.BinaryPrimitives.ReadSingleBigEndian(b.AsSpan(p + 12, 4));
					var angle = System.Buffers.Binary.BinaryPrimitives.ReadSingleBigEndian(b.AsSpan(p + 24, 4));
					if (!(az >= 0f && az < 360f) || !(angle >= -2f && angle <= 75f)) continue;
					return new DateTimeOffset(1970, 1, 1, 0, 0, 0, TimeSpan.Zero).AddDays(julian - 1).AddMilliseconds(ms);
				}
			}
			return null;
		}

		/// <summary>Every 0.5 deg pass of a WHOLE modern (bzip2 LDM) archive volume as its own single-tilt buffer, in scan
		/// order - pass 1 is the volume start (what TryExtractLowestTilt also cuts), 2.. the rescans. Empty when the volume
		/// isn't LDM (a legacy .gz volume gunzips to an uncompressed AR2V: it stays one frame per volume).</summary>
		/// <remarks>Each entry carries its <c>Pass</c> number (see <see cref="BasePass"/>): write and look it up by THAT, never
		/// by its position in this list - a pass the volume lacks leaves a gap in the numbers, not a shift.</remarks>
		/// <param name="onlyPass">Cut just this pass (1-based; the first-paint frame of a SAILS volume): the others are
		/// left for a later call. Null = every pass.</param>
		/// <param name="allowTargeted">False = always unpack the whole volume (the tests' reference cut).</param>
		internal static List<(byte[] Data, DateTimeOffset? Time, int Pass)> TryExtractBasePasses(byte[] raw, string siteId, int? onlyPass = null,
			bool allowTargeted = true)
		{
			var result = new List<(byte[] Data, DateTimeOffset? Time, int Pass)>();
			if (raw.Length < 28) return result;
			// Timing (read-only): decompressMs = the bzip2 records unpacked; cutMs = finding + building the passes.
			// records = the volume's records, decoded = how many of them were unpacked (all of them when not targeted).
			var clock = System.Diagnostics.Stopwatch.StartNew();
			byte[] icao = Array.Empty<byte>();
			var records = 0;
			var blocks = allowTargeted ? TryDecompressBasePassRecords(raw, siteId, onlyPass, out icao, out records) : null;
			var targeted = blocks is not null;
			blocks ??= DecompressRecords(raw, siteId, out icao);
			if (!targeted) records = blocks.Count;
			var decompressMs = clock.ElapsedMilliseconds;
			var firstRadial = FirstRadialIndex(blocks);
			if (firstRadial < 0) return result;
			var header = raw[..24];
			foreach (var p in ListBasePasses(blocks, icao))
			{
				if (onlyPass is { } only && p.Pass != only) continue;
				result.Add((BuildSingleTilt(header, blocks, firstRadial, p.Surveillance, p.Doppler,
					p.Doppler2 is { } d2 ? (d2.Start, d2.End) : null), p.Time, p.Pass));
			}
			RadarDiagnostics.Log("svc", "extract.passes", ("site", siteId), ("passes", result.Count),
				("records", records), ("decoded", blocks.Count), ("targeted", targeted), ("onlyPass", onlyPass ?? 0),
				("outMb", Math.Round(blocks.Sum(b => (long)b.block.Length) / 1048576.0, 1)),
				("decompressMs", decompressMs), ("cutMs", clock.ElapsedMilliseconds - decompressMs),
				("msg", string.Join(" ", result.Select(r => $"#{r.Pass} " + (r.Time is { } t ? t.ToString("HH:mm:ss") : "?")))));
			return result;
		}

		// -- TARGETED PASS UNPACK (2026-12-06) -----------------------------------------------------------------------------
		// A SAILS volume's passes are a small part of it: KGSP's 4 passes are 48 of its 118 records, and the first-paint
		// frame (the last pass) is 12. Unpacking all of them took 1.3-2.2 s of a site click's 2.2-4.9 s first paint, and
		// 2.3-3.9 s per backfill volume. Every archive volume measured that day (KTLX VCP 35, KCAE + KGSP VCP 212) packs
		// exactly 120 radials per record, so a sweep is 6 records (super-res, 720 radials) or 3 (360), one cut after
		// another in plan order, after the leading metadata. So the plan says which records hold each pass.
		// Important: The plan is only a prediction. EVERY record unpacked is checked against it: each has the cut number predicted
		// for its place, the record just before a pass belongs to an earlier cut, the one just after to a later cut. Any
		// miss (a dropped radial, a restarted or shortened volume, TDWR, a cut missing) returns null and the caller
		// unpacks the whole volume, exactly as before. The records kept, and the neighbours that proved the edges, go to
		// ListBasePasses unchanged, so the cut files are byte-identical to the whole-volume cut's.

		/// <summary>Only the records the volume's base passes need (all of them, or <paramref name="onlyPass"/>'s): the
		/// leading metadata, each pass's cuts, and the record either side of each pass, in file order. Null when the
		/// volume doesn't match its plan; the caller then unpacks the whole volume.</summary>
		internal static List<(byte[] block, int elev)>? TryDecompressBasePassRecords(byte[] raw, string siteId, int? onlyPass,
			out byte[] icao, out int records)
		{
			icao = Encoding.ASCII.GetBytes(siteId);
			var spans = RecordSpans(raw, 24);
			records = spans.Count;
			const int RadialsPerRecord = 120, MaxMetadataRecords = 4;
			// A packed record under this is checked for radials before it is counted. A 120-radial record packed to
			// 38-460 KB in the volumes measured; the radial-free one was under 1 KB.
			const int SmallRecordBytes = 16 * 1024;
			try
			{
				// 1. The leading metadata and the first radial record, in order: the data ICAO resolves on the first
				//    reflectivity record, exactly as DecompressRecords does, so every elevation number reads the same.
				var head = new List<(byte[] block, int elev)>();
				var resolved = false;
				var firstRadial = -1;
				for (var i = 0; i < Math.Min(spans.Count, MaxMetadataRecords + 1) && firstRadial < 0; i++)
				{
					var block = Bzip2Records.Decompress(raw, spans[i].Offset, spans[i].Size);
					if (!resolved && HasMoment(block, Dref))
					{
						if (IndexOf(block, icao) < 0 && TryDetectIcao(block, out var real)) icao = real;
						resolved = true;
					}
					var elev = ElevationOf(block, icao);
					head.Add((block, elev));
					if (elev >= 1 && (HasMoment(block, Dref) || HasMoment(block, Dvel))) firstRadial = i;
				}
				if (firstRadial < 0 || !resolved) return null;
				var metadata = head.GetRange(0, firstRadial);

				// 2. The plan: each cut's records (6 or 3) and where it starts.
				var halfDegree = new List<bool>();
				if (!ScanPlan.TryRead(metadata, out var vcp, out var plan, halfDegree) || IsTdwrVcp(vcp)
					|| halfDegree.Count != plan.Count) return null;
				for (var k = 0; k < plan.Count; k++) if (plan[k].Number != k + 1) return null;

				// 2b. The radial records, in file order. A volume can carry a tiny record with no radials mid-scan (KTLX
				//     2024-05-07 04:47: one of 2 KB between cuts 12 and 13), which moves every later record one place. A
				//     small record is unpacked here (it costs nothing) and, when it holds no radials, left out of the
				//     count. It still goes to ListBasePasses when it sits inside a range kept below, as in the whole walk.
				var early = new Dictionary<int, byte[]>(); // small records already unpacked
				var notRadial = new HashSet<int>();
				var radial = new List<int>(); // position -> record
				for (var r = firstRadial; r < spans.Count; r++)
				{
					if (r > firstRadial && spans[r].Size < SmallRecordBytes)
					{
						var block = Bzip2Records.Decompress(raw, spans[r].Offset, spans[r].Size);
						early[r] = block;
						var elev = ElevationOf(block, icao);
						if (!(elev >= 1 && (HasMoment(block, Dref) || HasMoment(block, Dvel)))) { notRadial.Add(r); continue; }
					}
					radial.Add(r);
				}
				var cutStart = new int[plan.Count + 2]; // POSITIONS in radial, by cut number; [Count + 1] = past the last cut
				cutStart[1] = 0;
				for (var k = 0; k < plan.Count; k++)
				{
					cutStart[k + 2] = cutStart[k + 1] + (halfDegree[k] ? 720 : 360) / RadialsPerRecord;
				}
				int PredictedCut(int position)
				{
					for (var n = 1; n <= plan.Count; n++) if (position < cutStart[n + 1]) return n;
					return plan.Count + 1; // past the plan
				}

				// 3. Each wanted pass: its surveillance cut and the same-angle Doppler cuts after it (PlannedDopplerCuts' rule).
				var baseNumbers = PlannedBasePassNumbers(metadata);
				if (baseNumbers.Count == 0) return null;
				var wanted = new SortedSet<int>();
				var groups = new List<(int First, int Last)>();
				for (var p = 0; p < baseNumbers.Count; p++)
				{
					if (onlyPass is { } only && p + 1 != only) continue;
					var first = baseNumbers[p];
					var last = first;
					for (var j = first; j < plan.Count && plan[j].Waveform == 2
						&& Math.Abs(plan[j].Angle - plan[first - 1].Angle) <= SailsTiltTol; j++) last = plan[j].Number;
					var lo = cutStart[first];
					var hi = cutStart[last + 1];
					if (hi > radial.Count) return null; // the volume ends early: not the plan's shape
					// Every record from the radial one before the pass to the radial one after it, in file order, so a
					// record without radials in between is kept exactly where the whole walk has it.
					var from = lo - 1 >= 0 ? radial[lo - 1] : radial[lo];
					var to = hi < radial.Count ? radial[hi] : spans.Count - 1;
					for (var r = from; r <= to; r++) wanted.Add(r);
					groups.Add((first, last));
				}
				if (groups.Count == 0) return null;

				// 4. Unpack those records (the first radial one and the small ones are already in hand), several at once.
				// Important: Only when wanted: a stray record of pass 1 would read to ListBasePasses as a pass of its own.
				var unpacked = new Dictionary<int, byte[]>();
				if (wanted.Remove(firstRadial)) unpacked[firstRadial] = head[firstRadial].block;
				foreach (var (r, block) in early) if (wanted.Remove(r)) unpacked[r] = block;
				var order = wanted.ToList();
				var k2 = 0;
				foreach (var block in Inflated(order.Select(r => new RecordInflate(raw, spans[r].Offset, spans[r].Size)).ToList()))
				{
					unpacked[order[k2++]] = block;
				}
				if (k2 != order.Count) return null; // a record would not inflate

				// 5. Check every record against the plan; the edges against their neighbours.
				var positionOf = new Dictionary<int, int>(radial.Count);
				for (var p = 0; p < radial.Count; p++) positionOf[radial[p]] = p;
				var kept = new List<(byte[] block, int elev)>(metadata);
				foreach (var (r, block) in unpacked.OrderBy(u => u.Key))
				{
					var elev = ElevationOf(block, icao);
					if (notRadial.Contains(r)) { kept.Add((block, elev)); continue; } // proven radial-free in 2b
					var p = positionOf[r];
					var inPass = groups.Any(g => p >= cutStart[g.First] && p < cutStart[g.Last + 1]);
					if (inPass ? elev != PredictedCut(p) : elev < 1) return null;
					kept.Add((block, elev));
				}
				foreach (var g in groups)
				{
					var before = cutStart[g.First] - 1;
					if (before >= 0 && ElevationOf(unpacked[radial[before]], icao) >= g.First) return null;
					var after = cutStart[g.Last + 1];
					if (after < radial.Count && ElevationOf(unpacked[radial[after]], icao) <= g.Last) return null;
				}
				return kept;
			}
			catch
			{
				return null; // a record that won't inflate, or anything unexpected: the whole-volume walk decides
			}
		}

		/// <summary>A whole LDM volume's records, each decompressed, with its elevation number - TryExtractLowestTilt's
		/// walk (same data-ICAO detection) without stopping at the base tilt. Stops at a malformed record.</summary>
		internal static List<(byte[] block, int elev)> DecompressRecords(byte[] raw, string siteId, out byte[] icao)
		{
			icao = Encoding.ASCII.GetBytes(siteId);
			var blocks = new List<(byte[] block, int elev)>();
			var resolved = false;
			foreach (var block in DecompressedRecords(raw, 24))
			{
				if (!resolved && HasMoment(block, Dref))
				{
					if (IndexOf(block, icao) < 0 && TryDetectIcao(block, out var real)) icao = real;
					resolved = true;
				}
				blocks.Add((block, ElevationOf(block, icao)));
			}
			return blocks;
		}

		/// <summary>How many records <see cref="DecompressedRecords"/> decompresses ahead of the one its caller is reading.
		/// Half the cores: the loop fetches several frames at once, and each of their walks wants cores too.</summary>
		internal static readonly int RecordLookahead = Math.Clamp(Environment.ProcessorCount / 2, 2, 8);

		/// <summary>A modern volume's bzip2 LDM records from <paramref name="start"/> on (each a 4-byte control word, its
		/// size, then a bzip2 stream), decompressed, in file order. Ends at the first malformed record: a size that is
		/// zero or runs past the data, or a block that will not inflate. That is the walk's rule as it always was.</summary>
		/// <remarks>Each record is its own bzip2 stream, so the next <see cref="RecordLookahead"/> records inflate on other
		/// cores while the caller reads this one. Decompression is the slow part of a site click's first frame (2.25 s
		/// for KIWA's 82 records one after another, 2026-12-02). The caller sees exactly the records, in exactly the
		/// order, a one-at-a-time walk gives. A caller that stops early (the lowest-tilt walk at the next tilt) leaves at
		/// most the lookahead's records inflated for nothing. The reading thread inflates a record itself when no worker
		/// has started it, so a busy thread pool can slow this down but never stall it.</remarks>
		internal static IEnumerable<byte[]> DecompressedRecords(byte[] raw, int start) =>
			Inflated(RecordSpans(raw, start).Select(s => new RecordInflate(raw, s.Offset, s.Size)).ToList());

		/// <summary>Where each bzip2 LDM record's stream sits in <paramref name="raw"/> from <paramref name="start"/> on:
		/// read from the 4-byte size words alone, nothing decompressed. Ends at the first malformed size, as the walk does.</summary>
		internal static List<(int Offset, int Size)> RecordSpans(byte[] raw, int start)
		{
			var spans = new List<(int Offset, int Size)>();
			var pos = start;
			while (pos + 4 <= raw.Length)
			{
				var size = Math.Abs((raw[pos] << 24) | (raw[pos + 1] << 16) | (raw[pos + 2] << 8) | raw[pos + 3]);
				pos += 4;
				if (size <= 0 || pos + size > raw.Length) break;
				spans.Add((pos, size));
				pos += size;
			}
			return spans;
		}

		// The records, decompressed and handed back in order, the next few inflating on other cores meanwhile (see
		// DecompressedRecords). Ends at the first record that will not inflate.
		private static IEnumerable<byte[]> Inflated(List<RecordInflate> records)
		{
			// A wide walk (a held load, or the first-paint frame: RadarCpuWork.OnWideJob) keeps one record per core inflating.
			var wide = RadarCpuWork.Wide || RadarCpuWork.OnWideJob;
			var lookahead = wide ? Environment.ProcessorCount : RecordLookahead;
			var queued = 0;
			for (var i = 0; i < records.Count; i++)
			{
				// Keep the records after this one inflating, then take this one (inflating it here if no worker has).
				for (; queued < records.Count && queued <= i + lookahead; queued++)
				{
					if (queued > i)
					{
						records[queued].Wide = wide; // before it is queued: its helper reads it
						ThreadPool.QueueUserWorkItem(static r => r.RunAhead(), records[queued], preferLocal: false);
					}
				}
				var block = records[i].Take();
				if (block is null) yield break;
				yield return block;
			}
		}

		/// <summary>One LDM record's decompression, run by whichever thread gets to it first: a pool worker ahead of the
		/// walk, or the walk itself when it arrives first.</summary>
		private sealed class RecordInflate(byte[] raw, int offset, int size)
		{
			private int _claimed;
			private byte[]? _block;
			private readonly ManualResetEventSlim _done = new(false);

			// THE HELPERS FOLLOW RadarCpuWork's RULE (startup freeze hunt, 2026-12-03): several walks run at once at launch,
			// and each queued its lookahead on the pool at NORMAL priority with no shared cap, so three walks put up to 12
			// more threads on 8 cores beside the UI thread, and a map draw took 269 ms with the CPU at 86%. Now every
			// walk shares ONE cap (the cores RadarCpuWork's threads leave, less one for the UI) and helpers run
			// BELOW NORMAL, so Windows runs the UI thread first. A helper that finds the cap full leaves its record to
			// the walk's own thread, which inflates it when it gets there.
			// While a held load has made the map input-free (RadarCpuWork.Wide), the UI no longer needs a core kept free,
			// so helpers may use every core. So may a wide walk's helpers (the first-paint frame, RadarCpuWork.OnWideJob).
			private static readonly int NarrowHelperCap = Math.Max(1, Environment.ProcessorCount - RadarCpuWork.Threads - 1);
			private static int HelperCap => RadarCpuWork.Wide ? Environment.ProcessorCount : NarrowHelperCap;
			private static int s_helpersRunning;

			/// <summary>Set by a wide walk before it queues this record: its helper may take any core.</summary>
			public bool Wide { get; set; }

			public void RunAhead()
			{
				if (Interlocked.Increment(ref s_helpersRunning) > (Wide ? Environment.ProcessorCount : HelperCap))
				{
					Interlocked.Decrement(ref s_helpersRunning);
					return;
				}
				var thread = Thread.CurrentThread;
				var priority = thread.Priority;
				try
				{
					thread.Priority = ThreadPriority.BelowNormal;
					Run();
				}
				finally
				{
					thread.Priority = priority;
					Interlocked.Decrement(ref s_helpersRunning);
				}
			}

			public void Run()
			{
				if (Interlocked.Exchange(ref _claimed, 1) != 0) return;
				try
				{
					_block = Bzip2Records.Decompress(raw, offset, size); // reuses its tables: see Bzip2Records
				}
				catch
				{
					_block = null; // a malformed record: the walk ends here
				}
				finally
				{
					_done.Set();
				}
			}

			/// <summary>The decompressed record, or null when it is malformed.</summary>
			public byte[]? Take()
			{
				Run();
				_done.Wait();
				return _block;
			}
		}

		/// <summary>How many 0.5 deg passes the volume's Message 5 PLANS: its non-Doppler cuts at the lowest planned angle
		/// (a split cut's CD half is waveform 2). 1 when the table can't be read - the volume is then one frame, as before.
		/// Read from the leading metadata record alone, so an 8 KB range read (or any cached tilt) answers it.</summary>
		internal static int PlannedBasePasses(List<(byte[] block, int elev)> metadataBlocks)
		{
			var numbers = PlannedBasePassNumbers(metadataBlocks);
			return numbers.Count == 0 ? 1 : Math.Clamp(numbers.Count, 1, MaxBasePasses);
		}

		/// <summary>The elevation NUMBERS of the 0.5 deg passes Message 5 plans, in scan order (pass 1 first) - the ONE rule both
		/// <see cref="PlannedBasePasses"/> (the frame count) and <see cref="ListBasePasses"/> (which cuts those frames are)
		/// read, so a frame's <c>#N</c> and the cut extracted for it can't disagree. Empty when the table can't be read or
		/// plans more than <see cref="MaxBasePasses"/> (a misparse).</summary>
		internal static List<int> PlannedBasePassNumbers(List<(byte[] block, int elev)> blocks)
		{
			if (!ScanPlan.TryRead(blocks, out var vcp, out var plan) || plan.Count == 0) return new List<int>();
			// Important: The extractor's own tolerance (SailsTiltTol), never a looser one: KEVX's VCP 112 (2026-10-08) plans a 0.44 deg
			// tilt beside its 0.31 deg base, and a 0.25 deg window counted it as a third pass the volume never scanned - four
			// phantom frames that never arrived, so the loop never filled and scrubbing never unlocked. PLANNED angles are
			// exact (no antenna jitter), so this window is safe here in a way it is not on measured angles.
			var lowest = plan.Min(c => c.Angle);
			// A pass is a base-angle cut that is not the other half of a pair: NEXRAD's split cut drops its Doppler half
			// (waveform 2); TDWR drops its low-PRF surveillance cut (waveform 1) instead - see IsTdwrVcp.
			var tdwr = IsTdwrVcp(vcp);
			var numbers = plan.Where(c => (tdwr ? c.Waveform != 1 : c.Waveform != 2) && Math.Abs(c.Angle - lowest) <= SailsTiltTol)
				.Select(c => c.Number).ToList();
			return numbers.Count <= MaxBasePasses ? numbers : new List<int>();
		}

		// SAILS x3 = 4 passes; TDWR's hazardous mode (VCP 80) = 6 surface scans. A larger count is a misparse.
		internal const int MaxBasePasses = 6;

		// Important: TDWR'S BASE TILT IS A DIFFERENT SHAPE FROM NEXRAD'S. It opens with a low-PRF surveillance cut (waveform 1,
		// reflectivity only, 300 m gates to ~417 km), then scans the same angle as a Doppler cut (waveform 3, reflectivity +
		// velocity, 150 m gates to ~89 km) - once per volume in monitor mode (VCP 90), and every ~60 s in hazardous mode
		// (VCP 80, cuts 2/6/10/14/18/22). Measured TOKC 2026-04-24 (TiltCheck -- --passes). The NEXRAD rule (surveillance cut
		// + its Doppler companion = one pass) made VCP 80 one frame per 6 minutes and VCP 90 plan a second frame it never
		// cut. So for TDWR every base-angle Doppler cut is a pass on its own and the low-PRF cut is not used: every frame
		// reaches the same 89 km, so the loop and its range ring don't change size each minute, and velocity only exists
		// out there anyway. That is also how the product set splits TDWR reflectivity: 0-48 nmi at fine resolution from the
		// surface scans, 0-225 nmi as a separate long-range product (icd/2620070C section 1.2.2) - never blended in one loop.
		internal static bool IsTdwrVcp(int vcp) => VcpCatalog.Find(vcp)?.Network == VcpNetwork.Tdwr;

		// THE RADAR'S OWN "THIS CUT IS FINISHED": the Message 31 radial STATUS byte (ICAO+21) on a cut's LAST radial is
		// 2 = END OF ELEVATION or 4 = END OF VOLUME (0 start, 1 intermediate, 3 start of volume, 5 start of the last
		// elevation). Verified on EVERY cut of real live volumes (TiltCheck -- --regime, 2026-10-08: KTLX VCP 35, KTBW +
		// KAMX VCP 212, an AVSET-shortened volume included). Walks the block BACKWARDS to the last radial of THIS cut's
		// elevation number, so a chunk that also holds the next cut's first radials still answers for the right cut.
		// A header is trusted only when it looks real (ms-of-day, azimuth, angle in range, the cut's number).
		internal static bool EndsItsCut(byte[] block, byte[] icao, int elevationNumber)
		{
			if (elevationNumber < 1 || icao.Length < 4) return false;
			for (var p = block.Length - 28; p >= 0; p--)
			{
				if (block[p] != icao[0] || block[p + 1] != icao[1] || block[p + 2] != icao[2] || block[p + 3] != icao[3]) continue;
				var ms = ((uint)block[p + 4] << 24) | ((uint)block[p + 5] << 16) | ((uint)block[p + 6] << 8) | block[p + 7];
				if (ms > 86_400_000 || block[p + 22] != elevationNumber) continue;
				var az = System.Buffers.Binary.BinaryPrimitives.ReadSingleBigEndian(block.AsSpan(p + 12, 4));
				var angle = System.Buffers.Binary.BinaryPrimitives.ReadSingleBigEndian(block.AsSpan(p + 24, 4));
				if (!(az >= 0f && az < 360f) || !(angle >= -2f && angle <= 75f)) continue;
				return block[p + 21] is RadialEndOfElevation or RadialEndOfVolume; // the cut's LAST radial in this block
			}
			return false;
		}

		internal const byte RadialEndOfElevation = 2, RadialEndOfVolume = 4;

		// Level II message framing within a decompressed record (per the format ICD, matching
		// the vendored decoder's constants): every non-Message-31 record is a fixed 2432-byte
		// frame made of a 12-byte legacy CTM header + a 16-byte message header + the body. So
		// the message-type byte sits at frame offset 12+3 = 15, and a message body begins at
		// frame offset 12+16 = 28.
		internal const int CtmHeaderSize = 12;
		internal const int MessageHeaderSize = 16;
		internal const int RadarDataSize = 2432; // fixed frame size for non-Message-31 records

		// Authoritative VCP from Message 5 (RDA Volume Coverage Pattern Data), which lives in the
		// volume's leading metadata record. That record holds only non-Message-31 messages, so
		// they sit at exact 2432-byte strides; the radial data (Message 31) is variable-length and
		// always comes AFTER the metadata. So walk blocks in order at 2432 strides, stop the moment
		// a Message-31 (radial) frame appears - Message 5 can't be past it, and the stride no longer
		// holds in radial data - and otherwise return the first type-5 (or its reserved twin type-7)
		// message's pattern_number: the 3rd halfword of the body (message_size, pattern_type,
		// pattern_number, ...), at frame offset 28+4 = 32. Returns 0 if no recognizable VCP is found.
		//
		// NOTE: this deliberately does NOT key off `firstRadial` / block elevations. The metadata
		// record contains the ICAO string at offsets whose byte-22 can read as a bogus elevation,
		// so ElevationOf flags a metadata block as a radial and `firstRadial` collapses to 0 - which
		// is exactly what made an earlier firstRadial-gated version silently scan nothing.
		//
		// `start` (here and on the other metadata readers below) is where the first frame sits in each block. A cached
		// tilt passes 24 to step over its file header. Do not slice the header off instead: slicing an array copies it,
		// and a tilt is ~10 MB (bugs.md U20).
		internal static int ReadVcpFromMetadata(List<(byte[] block, int elev)> blocks, int start = 0)
		{
			foreach (var (block, _) in blocks)
			{
				for (var pos = start; pos + CtmHeaderSize + MessageHeaderSize + 6 <= block.Length; pos += RadarDataSize)
				{
					var msgType = block[pos + CtmHeaderSize + 3];
					if (msgType == 31)
					{
						return 0; // reached radial data; the leading metadata (with Message 5) is behind us
					}
					if (msgType is not (5 or 7))
					{
						continue;
					}
					var body = pos + CtmHeaderSize + MessageHeaderSize;
					var vcp = (block[body + 4] << 8) | block[body + 5];
					if (IsKnownVcp(vcp) || IsPlausibleUnlisted(vcp, ReadCuts(block, body)))
					{
						return vcp;
					}
				}
			}
			return 0;
		}

		// Highest pattern number the RDA accepts (ICD command-message range 1..767).
		internal const int MaxVcpNumber = 767;

		// One Message 5 body's designed cut table, as (angledeg, waveform) in table order. Null when
		// num_elevations is out of range; Complete=false when the block ends before the last cut (the
		// known-VCP path tolerates that, an unlisted number does not).
		private static (List<(double angle, int waveform)> cuts, bool complete)? ReadCuts(byte[] block, int body)
		{
			if (body + 8 > block.Length)
			{
				return null;
			}
			var numElev = (short)((block[body + 6] << 8) | block[body + 7]);
			if (numElev is <= 0 or > 40)
			{
				return null;
			}
			const int cutsStart = 22, stride = 46;
			var cuts = new List<(double angle, int waveform)>(numElev);
			for (var k = 0; k < numElev; k++)
			{
				var off = body + cutsStart + k * stride;
				if (off + 4 > block.Length)
				{
					return (cuts, false);
				}
				var raw = (short)((block[off] << 8) | block[off + 1]);
				cuts.Add((raw / 8.0 * 0.043945, block[off + 3]));
			}
			return (cuts, true);
		}

		// Important: THE GATE FOR A NUMBER VcpCatalog DOESN'T LIST. A known number is trusted on sight; an unlisted
		// one only when the WHOLE table it arrived in is well-formed - in the ICD range, every cut present,
		// every angle a real elevation, every waveform a real code (1-5), and a base tilt low enough to be
		// one. That's what separates "KCRI is testing a new pattern" (show it: "VCP 301, unlisted", tilts
		// intact) from a misaligned read (still "VCP ?"). Before this, ANY unlisted number emptied the tilt
		// picker - the failure that shipped for TDWR 80 and again for 34.
		internal static bool IsPlausibleUnlisted(int vcp, (List<(double angle, int waveform)> cuts, bool complete)? table) =>
			vcp is > 0 and <= MaxVcpNumber
			&& !IsKnownVcp(vcp)
			&& table is { complete: true, cuts: { Count: > 0 } cuts }
			&& cuts.TrueForAll(c => c.angle is >= -1 and <= 45 && c.waveform is >= 1 and <= 5)
			&& cuts.Min(c => c.angle) < 1.6;

		// Number of DESIGNED 0.5 deg base scans (the SAILS count) from the VCP's elevation table
		// (TryReadElevationTable), which lists every planned cut up front - so it reports SAILSxN even
		// when polling a still-scanning volume whose re-scans haven't run yet (where counting completed
		// radial cuts reads x1). A split-cut precip VCP lists the 0.5 deg tilt as paired CS+CD cuts at the
		// same angle; counting the SURVEILLANCE (waveform 1) cuts at the lowest angle matches the
		// "surveillance sweeps" we render. Clear-air VCPs list one cut per elevation (no CS pairing), so
		// fall back to counting all lowest-angle cuts there. Returns 0 if not parseable, or if the
		// table's lowest angle doesn't match <paramref name="observedRefAngle"/> (the actual observed
		// 0.5 deg tilt) - that mismatch means the byte offsets didn't line up, so the caller keeps the
		// trustworthy observed count rather than a plausible-but-wrong override.
		internal static int ReadSailsSweepsFromMetadata(List<(byte[] block, int elev)> blocks, float observedRefAngle, int start = 0)
		{
			if (!TryReadElevationTable(blocks, out var angles, start))
			{
				return 0;
			}

			const double tol = SailsTiltTol; // the extractor's window (was 0.25 - counted KEVX's 0.44 deg tilt as a SAILS pass)
			var minAngle = angles.Min(a => a.angle);
			// Reality check: the designed lowest tilt must match the observed one, or the parse
			// is misaligned - bail so the caller keeps the observed count.
			if (!float.IsNaN(observedRefAngle) && Math.Abs(minAngle - observedRefAngle) > 0.3)
			{
				return 0;
			}
			var cs = angles.Count(a => Math.Abs(a.angle - minAngle) < tol && a.waveform == 1);
			return cs >= 1 ? cs : angles.Count(a => Math.Abs(a.angle - minAngle) < tol);
		}

		// The VCP's DESIGNED elevation table from Message 5 - every planned cut as (angledeg, waveform),
		// in table order. The shared parse behind ReadSailsSweepsFromMetadata (which counts the lowest
		// tilt's cuts) and ReadElevationAngles (which reduces it to the distinct tilt angles). Same
		// metadata walk as ReadVcpFromMetadata: 2432-byte strides, stopping at the first radial
		// (Message 31), since Message 5 always precedes the radial data.
		//
		// Message 5 body (after the 12-byte CTM + 16-byte message headers): pattern_number at +4,
		// num_elevations (int16) at +6, then a 22-byte VCP header; each elevation cut is a fixed 46-byte
		// block starting at +22, whose elevation_angle is the leading int16 (coded as value/8*0.043945 deg)
		// and whose waveform_type is the byte at cut+3 (1 = CS surveillance). Offsets/encoding verified
		// against the vendored nexrad-level-2-data Message 5 parser. False if nothing parseable is found.
		internal static bool TryReadElevationTable(List<(byte[] block, int elev)> blocks, out List<(double angle, int waveform)> cuts, int start = 0)
		{
			cuts = new List<(double angle, int waveform)>();
			foreach (var (block, _) in blocks)
			{
				for (var pos = start; pos + CtmHeaderSize + MessageHeaderSize + 8 <= block.Length; pos += RadarDataSize)
				{
					var msgType = block[pos + CtmHeaderSize + 3];
					if (msgType == 31)
					{
						return false; // reached the radial data; Message 5 is behind us
					}
					if (msgType is not (5 or 7))
					{
						continue;
					}

					var body = pos + CtmHeaderSize + MessageHeaderSize;
					var vcp = (block[body + 4] << 8) | block[body + 5];
					var table = ReadCuts(block, body);
					if (IsKnownVcp(vcp))
					{
						// Known pattern: unchanged behaviour - a bad count ends the search, a truncated table
						// keeps the cuts it has.
						if (table is not { } known)
						{
							return false;
						}
						cuts = known.cuts;
						return cuts.Count > 0;
					}
					if (IsPlausibleUnlisted(vcp, table))
					{
						cuts = table!.Value.cuts;
						return true;
					}
					// Unlisted AND malformed = a misread frame; keep walking, as before.
				}
			}
			return false;
		}

		// Two designed cuts are the same physical tilt when their angles agree this closely. A split-cut
		// VCP lists 0.5 deg twice (CS surveillance + CD Doppler) at the same angle; SAILS re-lists it again.
		// Must stay below the tightest real tilt SPACING (0.48 deg->0.88 deg = 0.40 deg in VCP 12/35) or two
		// genuinely different tilts would collapse into one entry.
		internal const double TiltAngleTol = 0.25;

		// How far a cut's OBSERVED angle may sit from the DESIGNED angle in Message 5 and still be that
		// tilt. These genuinely differ: the antenna reports slightly below its designed elevation, by up
		// to ~0.13 deg in measured volumes (KTLX VCP 212: designed 0.88 deg scans at 0.75 deg; designed 1.32 deg at
		// 1.19 deg), while other radars track their table almost exactly (KLOT VCP 35 scans 0.88 deg at 0.88 deg).
		// So this must exceed that drift yet stay under HALF the tightest tilt spacing (0.40 deg/2 = 0.20 deg),
		// or a request for 0.88 deg would also match the 0.48 deg cut. That upper bound is why the observed
		// drift being ~0.13 deg matters: the margin is real but thin, and tools/TiltCheck re-measures it.
		internal const double TiltMatchTol = 0.20;

		// The DISTINCT tilt angles a volume scans, ascending - i.e. the tilt list the UI offers. Derived
		// from the VCP's designed elevation table (Message 5), so it reports every planned tilt even
		// when read from a single-tilt extraction that physically contains only one of them. Split-cut
		// pairs (CS+CD at one angle) and SAILS re-scans collapse to a single entry, since they're all the
		// same physical tilt. Empty when Message 5 doesn't parse - the caller then offers no tilt choice
		// rather than a wrong one (matching how a bad VCP read shows "VCP ?").
		internal static IReadOnlyList<float> ReadElevationAngles(List<(byte[] block, int elev)> blocks, int start = 0)
		{
			if (!TryReadElevationTable(blocks, out var cuts, start))
			{
				return Array.Empty<float>();
			}

			var distinct = new List<float>();
			foreach (var angle in cuts.Select(c => c.angle).OrderBy(a => a))
			{
				// Plausibility gate: a WSR-88D scans ~0.2 deg-20 deg. Anything outside that is a misparse.
				if (angle is < -1 or > 45)
				{
					continue;
				}
				if (distinct.Count == 0 || angle - distinct[^1] > TiltAngleTol)
				{
					distinct.Add((float)Math.Round(angle, 2));
				}
			}
			return distinct;
		}

		// The distinct tilt angles, read from an ALREADY-EXTRACTED single-tilt buffer (a cached .V06:
		// 24-byte AR2V header + decompressed records). The extraction copies the volume's leading
		// metadata into every tilt file, so Message 5 - and thus the WHOLE VCP elevation table - is
		// present even in a file that physically holds one tilt. That's what lets the tilt list populate
		// from the frame already on screen, with no extra fetch. Empty for a raw/unparseable buffer.
		internal static IReadOnlyList<float> ReadElevationAnglesFromExtractedTilt(byte[] tilt)
		{
			const int headerSize = 24;
			if (tilt is null || tilt.Length <= headerSize)
			{
				return Array.Empty<float>();
			}
			return ReadElevationAngles(new List<(byte[] block, int elev)> { (tilt, 0) }, headerSize);
		}

		// VCP number from a Message 31 radial's Volume Data Constant Block (the "VOL" block),
		// reached via the block pointer at ICAO+32; VCP is a 2-byte int at VOL+40. Best-effort
		// fallback for the rare volume whose Message 5 doesn't parse (see ReadVcpFromMetadata).
		internal static int ReadVcp(byte[] block, byte[] icao)
		{
			var ic = IndexOf(block, icao);
			if (ic < 0 || ic + 36 > block.Length)
			{
				return 0;
			}
			var volPtr = (block[ic + 32] << 24) | (block[ic + 33] << 16) | (block[ic + 34] << 8) | block[ic + 35];
			var pos = ic + volPtr + 40;
			if (volPtr <= 0 || pos + 2 > block.Length)
			{
				return 0;
			}
			return (block[pos] << 8) | block[pos + 1];
		}

		// Radial collection time from a Message 31 header: ms-since-midnight (ICAO+4, 4 bytes) and
		// modified Julian date (ICAO+8, 2 bytes; day 1 = 1970-01-01).
		internal static DateTimeOffset? ReadCollectionTime(byte[] block, byte[] icao)
		{
			var ic = IndexOf(block, icao);
			if (ic < 0 || ic + 10 > block.Length)
			{
				return null;
			}
			long ms = ((long)block[ic + 4] << 24) | ((long)block[ic + 5] << 16) | ((long)block[ic + 6] << 8) | block[ic + 7];
			var julian = (block[ic + 8] << 8) | block[ic + 9];
			if (julian <= 0 || ms < 0 || ms > 86_400_000)
			{
				return null;
			}
			return new DateTimeOffset(1970, 1, 1, 0, 0, 0, TimeSpan.Zero).AddDays(julian - 1).AddMilliseconds(ms);
		}

		// In VcpCatalog. Add patterns THERE - an unlisted number only survives the parse via
		// IsPlausibleUnlisted (a whole well-formed table behind it).
		internal static bool IsKnownVcp(int vcp) => VcpCatalog.IsKnown(vcp);

		// A number the parse vouched for: known, or unlisted-but-plausible. 0 = the parse failed. Readers
		// only ever hand back validated numbers, so the range check is all that's left to do here.
		internal static bool IsUsableVcp(int vcp) => vcp is > 0 and <= MaxVcpNumber;

		// The regime word. Important: "unlisted" is also the Atlas tile's label and the glossary's cue - grep it.
		internal const string UnlistedLabel = "unlisted";
		private static string RegimeLabel(int vcp) => VcpCatalog.Find(vcp)?.RegimeLabel ?? UnlistedLabel;

		// Maps the VCP number to a human label. Clear-air VCPs scan ~every 10 min, precip VCPs
		// (12/212/215/...) ~4-6 min; either may add RESCANS (below - VCP 35 runs SAILS x1 too, seen at
		// KTLX/KDVN/KHGX); TDWR VCPs (80/90) are the terminal network's monitor/hazardous modes. A plausible
		// number the catalog doesn't list reads "VCP 301, unlisted"; 0 means the parse failed -> "VCP ?".
		//
		// Field ORDER matters: the readout splits this string at the "0.5 deg" sweep token, putting
		// everything BEFORE it on the Scan row (the volume's scan strategy) - so the rescan part comes
		// first, ahead of the sweep token. Rescans are a property of the volume and stay true whichever
		// tilt is being rendered; SAILS used to trail the sweep token and so landed on the Tilt row, where
		// it vanished the moment you selected 0.9 deg.
		//
		// THE RESCAN PART - the ROC's own names (VCP Info Sheet; ICD 2620002Y Table XI), SAILS and MRLE never both:
		//   "SAILS x1"             one extra sweep of the lowest tilt   (sweeps = 2)
		//   "MESO-SAILS x2" / "x3" two / three extra sweeps of it      (sweeps = 3 / 4)
		//   "MRLE x2" ... "x4"       the lowest N TILTS rescanned ONCE mid-volume (<paramref name="mrleTilts"/>, from
		//                          Message 5's supplemental word - an MRLE volume also repeats the lowest tilt, so
		//                          the sweep count alone would misread it as SAILS x1)
		// No rescans says WHY when it can (<paramref name="sailsExisted"/>, from SailsExisted): "pre-SAILS" = the
		// radar's software predates SAILS; "rescans off" = it had them and the office ran without. Null = unknown,
		// no part (the bar reads "none"). Important: RadarControls.ScanValue and RadarGlossary read these words.
		internal static string DescribeMode(int vcp, int sweeps, bool? sailsExisted = null, int mrleTilts = 0)
		{
			if (!IsUsableVcp(vcp))
			{
				return $"VCP ? · 0.5°×{sweeps}";
			}
			// SAILS/MRLE are WSR-88D-only; TDWR re-scans its low tilt differently, so no rescan part for TDWR
			// VCPs even when the metadata reports extra low-tilt sweeps.
			var rescans = VcpCatalog.Find(vcp)?.Network == VcpNetwork.Tdwr ? ""
				: mrleTilts > 0 ? $" · {MrleName} ×{mrleTilts}"
				: sweeps > 2 ? $" · {MesoSailsName} ×{sweeps - 1}"
				: sweeps == 2 ? $" · {SailsName} ×1"
				: sailsExisted switch { true => " · " + RescansOffLabel, false => " · " + PreSailsLabel, null => "" };
			return $"VCP {vcp} · {RegimeLabel(vcp)}{rescans} · 0.5°×{sweeps}";
		}

		internal const string SailsName = "SAILS";
		internal const string MesoSailsName = "MESO-SAILS";
		internal const string MrleName = "MRLE";
		internal const string RescansOffLabel = "rescans off";
		internal const string PreSailsLabel = "pre-SAILS";

		// MRLE's tilt count from Message 5's VCP SUPPLEMENTAL word (header halfword 10, ICD 2620002Y Table XI): bit 4
		// = MRLE VCP, bits 5-7 = its cut count (max 4), bit 0 = SAILS (never with MRLE). 0 = not MRLE, or a build
		// that leaves the word empty (16-17 do, even running SAILS; MRLE arrived in 18 so nothing is lost). Big-
		// endian in archive volumes despite the ICD's byte-swap note - checked against the repeated tilts of
		// ~5,000 volumes / 25 site-days (TiltCheck --supp, 2026-10-07). Same walk + VCP gate as ReadVcpFromMetadata.
		internal static int ReadMrleTiltsFromMetadata(List<(byte[] block, int elev)> blocks, int start = 0)
		{
			foreach (var (block, _) in blocks)
			{
				for (var pos = start; pos + CtmHeaderSize + MessageHeaderSize + 20 <= block.Length; pos += RadarDataSize)
				{
					var msgType = block[pos + CtmHeaderSize + 3];
					if (msgType == 31)
					{
						return 0;
					}
					if (msgType is not (5 or 7))
					{
						continue;
					}
					var body = pos + CtmHeaderSize + MessageHeaderSize;
					var vcp = (block[body + 4] << 8) | block[body + 5];
					if (!IsKnownVcp(vcp) && !IsPlausibleUnlisted(vcp, ReadCuts(block, body)))
					{
						continue;
					}
					var word = (block[body + 18] << 8) | block[body + 19];
					var tilts = (word >> 5) & 7;
					return (word & 0x10) != 0 && (word & 1) == 0 && tilts is >= 1 and <= 4 ? tilts : 0;
				}
			}
			return 0;
		}

		// ReadMrleTiltsFromMetadata over an already-extracted single tilt (see ReadModeFromExtractedTilt).
		internal static int ReadMrleTiltsFromExtractedTilt(byte[] tilt)
		{
			const int headerSize = 24;
			return tilt is null || tilt.Length <= headerSize
				? 0
				: ReadMrleTiltsFromMetadata(new List<(byte[] block, int elev)> { (tilt, 0) }, headerSize);
		}

		// SAILS shipped in RDA Build 14 (fielded site by site through 2014 - KTLX was still on 13.3 in March 2014,
		// on 14 by June; TiltCheck 2026-10-07). The volume's own build decides; with no readable build, only a
		// volume from before 2014 is certain (nothing had it yet), anything later is unknown (null).
		internal const double SailsFirstBuild = 14;
		private static readonly DateTimeOffset SailsFirstYear = new(2014, 1, 1, 0, 0, 0, TimeSpan.Zero);

		internal static bool? SailsExisted(double rdaBuild, DateTimeOffset volumeTime) =>
			rdaBuild > 0 ? rdaBuild >= SailsFirstBuild
			: volumeTime < SailsFirstYear ? false
			: null;

		// VCP + regime only (no sweep count) - the archive/replay mode line, where per-frame we read
		// the VCP from the cached tilt's metadata but not (yet) the sweep count. Empty when the VCP
		// didn't parse, so the caller shows "-" rather than a bogus "VCP ?".
		internal static string DescribeVcp(int vcp)
		{
			if (!IsUsableVcp(vcp))
			{
				return string.Empty;
			}
			return $"VCP {vcp} · {RegimeLabel(vcp)}";
		}

		// Reads the scan mode from an ALREADY-EXTRACTED single-tilt buffer (a cached .V06: 24-byte
		// AR2V header + decompressed records) - used for archive/replay frames, whose EnsureCachedAsync
		// path never runs the live SelectLatestSweep. Treats the whole buffer (minus the 24-byte header)
		// as one metadata "block": the leading metadata record's Message 5 sits at a 2432-byte stride
		// from that offset, and both readers stop at the first radial (Message 31), so the real Message 5
		// is found before any radial data. Returns (0,0) - rendered as "-" - for a raw/unparseable
		// fallback buffer. `sweeps` is parsed too (designed SAILS count from Message 5) for the mode's
		// second tier; refAngle is passed NaN here (no observed base angle handy on this path), which
		// skips ReadSailsSweepsFromMetadata's reality-check and trusts the table.
		internal static (int vcp, int sweeps) ReadModeFromExtractedTilt(byte[] tilt)
		{
			const int headerSize = 24;
			if (tilt is null || tilt.Length <= headerSize)
			{
				return (0, 0);
			}
			var one = new List<(byte[] block, int elev)> { (tilt, 0) };
			var vcp = ReadVcpFromMetadata(one, headerSize);
			var sweeps = ReadSailsSweepsFromMetadata(one, float.NaN, headerSize);
			return (vcp, sweeps);
		}

		// The RDA software BUILD the radar was running, from Message 2 (RDA status) in the leading metadata -
		// the 10th halfword of the body (rda_build_number, signed). Old builds encode it x10 (130 = 13.0), newer
		// ones x100 (1400 = 14.0); the vendored decoder's rule tells them apart (value/100 > 2 -> x100). 0 when
		// no Message 2 precedes the radials or the value isn't a plausible build. Same metadata walk as
		// ReadVcpFromMetadata. Tells "SAILS didn't exist yet" (< 14) from "the office didn't run it".
		internal static double ReadRdaBuildFromMetadata(List<(byte[] block, int elev)> blocks, int start = 0)
		{
			foreach (var (block, _) in blocks)
			{
				for (var pos = start; pos + CtmHeaderSize + MessageHeaderSize + 20 <= block.Length; pos += RadarDataSize)
				{
					var msgType = block[pos + CtmHeaderSize + 3];
					if (msgType == 31)
					{
						return 0;
					}
					if (msgType != 2)
					{
						continue;
					}
					var body = pos + CtmHeaderSize + MessageHeaderSize;
					var raw = (short)((block[body + 18] << 8) | block[body + 19]);
					var build = raw / 100.0 > 2 ? raw / 100.0 : raw / 10.0;
					if (build is >= 5 and <= 40)
					{
						return build;
					}
				}
			}
			return 0;
		}

		// ReadRdaBuildFromMetadata over an already-extracted single tilt (see ReadModeFromExtractedTilt).
		internal static double ReadRdaBuildFromExtractedTilt(byte[] tilt)
		{
			const int headerSize = 24;
			return tilt is null || tilt.Length <= headerSize
				? 0
				: ReadRdaBuildFromMetadata(new List<(byte[] block, int elev)> { (tilt, 0) }, headerSize);
		}

		// Builds a minimal uncompressed volume containing ONLY the lowest elevation's records.
		// See the design notes in the previous revision: 24-byte header + decompressed LDM
		// records up to the first elevation-2 record (records align to elevations, lowest
		// first). Returns null if nothing parses (caller caches the raw bytes).
		internal static byte[]? TryExtractLowestTilt(byte[] raw, string siteId) =>
			TryExtractLowestTilt(raw, siteId, out _);

		// As above, but also reports whether the lowest tilt is definitely COMPLETE - i.e. we
		// reached a radial of the next (higher-angle) tilt, proving tilt 1 was fully scanned.
		// The archive path always sees a full volume, so the flag is true there.
		internal static byte[]? TryExtractLowestTilt(byte[] raw, string siteId, out bool completedTilt)
		{
			completedTilt = false;
			const int headerSize = 24;
			if (raw.Length < headerSize + 4)
			{
				return null;
			}

			var icao = System.Text.Encoding.ASCII.GetBytes(siteId);
			var icaoResolved = false; // resolve the real data ICAO once, on the first radial block (see below)
			using var output = new MemoryStream(8 * 1024 * 1024);
			output.Write(raw, 0, headerSize);

			// Keep the whole lowest tilt by ANGLE, not by elevation NUMBER. A split-cut precip VCP
			// scans 0.5 deg as TWO cuts at the SAME angle - a surveillance cut (elevation number 1,
			// reflectivity) immediately followed by its Doppler companion (number 2, velocity).
			// Stopping at number >= 2 (as this used to) dropped the velocity cut, so every archive
			// loop frame was blank in Velocity mode. Instead we anchor the base angle on the first
			// real radial and keep every radial at that angle (both halves of the split cut), stopping
			// only at a radial that belongs to a genuinely higher tilt. Clear-air VCPs have one
			// combined 0.5 deg cut that itself carries velocity and a higher-angle next tilt, so the same
			// rule keeps exactly that one cut. The companion is written AFTER the surveillance, so its
			// higher elevation number leaves the JS `Math.min(elevations)` picking the surveillance for
			// reflectivity while the Doppler cut supplies velocity.
			const float tiltTol = 0.20f; // the Doppler companion shares the base angle within jitter
			var records = 0;
			var inTilt1 = false;       // have we reached the first real 0.5 deg radial yet?
			var baseAngle = float.NaN; // settled angle of the base tilt (the MAX over its radials)
			var baseTiltNum = 0;       // the base tilt's elevation NUMBER (its split-cut pair shares it)
			var baseElev = 0;          // the highest elevation NUMBER accepted as still the base tilt
			var keptDoppler = false;   // did we keep a higher-numbered same-angle (Doppler) cut?
			var keptSecondDoppler = false; // and a dual-PRF pass's second one (FindSecondDoppler)?
			var vcpRead = false;       // Message 5 sits in the leading metadata record, read once
			var tdwr = false;          // TDWR: skip the low-PRF surveillance cut, the base tilt is its Doppler cut (IsTdwrVcp)
			var skipElev = -1;         // the skipped low-PRF cut's elevation number
			// A malformed record ends the records: serve what we have rather than failing.
			foreach (var block in DecompressedRecords(raw, headerSize))
			{
				// On the first radial block, if the site id isn't present in it, the radar writes its
				// radials under a different internal callsign (e.g. the ROC test bed KCRI -> "NOK5") - detect
				// the real ICAO from the data and use it for the rest of the walk. Normal sites contain the
				// site id, so detection never runs (no cost / no behavior change).
				if (!icaoResolved && HasMoment(block, Dref))
				{
					if (IndexOf(block, icao) < 0 && TryDetectIcao(block, out var real))
					{
						RadarDiagnostics.Log("svc", "extract", ("site", siteId),
							("msg", $"data ICAO differs: using '{System.Text.Encoding.ASCII.GetString(real)}'"));
						icao = real;
					}
					icaoResolved = true;
				}

				var elev = ElevationOf(block, icao);
				var angle = ElevationAngleOf(block, icao);

				if (!vcpRead && ReadVcpFromMetadata(new List<(byte[] block, int elev)> { (block, 0) }) is var vcpHere and not 0)
				{
					tdwr = IsTdwrVcp(vcpHere);
					vcpRead = true;
				}

				if (!inTilt1)
				{
					// TDWR's low-PRF surveillance cut (reflectivity, no velocity) is not part of the frame: drop all of its
					// records, and the Doppler cut after it anchors the base tilt instead. Same frame ListBasePasses cuts.
					if (tdwr && elev >= 1 && (elev == skipElev
						|| (skipElev < 0 && !float.IsNaN(angle) && HasMoment(block, Dref) && !HasMoment(block, Dvel))))
					{
						skipElev = elev;
						continue;
					}

					// Leading metadata (Msg 5/13/15/...) the decoder needs, plus any settling radials,
					// up to the first real reflectivity radial. We anchor on a block that actually
					// carries a DREF moment (metadata never does), so a false ICAO match in metadata -
					// whose bytes can read as a plausible elevation/angle - can't anchor us early.
					if (!float.IsNaN(angle) && elev >= 1 && HasMoment(block, Dref))
					{
						inTilt1 = true;
						baseAngle = angle;
						baseTiltNum = elev;
						baseElev = elev;
					}
					output.Write(block, 0, block.Length);
					records++;
					continue;
				}

				// Track the base tilt's SETTLED angle as the max over its own radials. The first
				// radial of a cut is a settling radial that can read well below the true angle (a real
				// 0.5 deg base read as 0.27 deg); anchoring on it alone made the threshold too tight and
				// dropped the Doppler cut - the intermittent "vel none" archive frames in the log.
				if (elev == baseTiltNum && !float.IsNaN(angle) && angle > baseAngle)
				{
					baseAngle = angle;
				}

				// Only evaluate the tilt boundary at an elevation-NUMBER increase. A stray angle
				// misread on a block WITHIN the cut (a bad ICAO+24 float read) must not abort the
				// sweep - doing so truncated reflectivity to ~one block and dropped the Doppler cut,
				// the intermittent ~120-radial blank-frame bug. A genuinely higher tilt always carries
				// a higher elevation number, so gate on that first, then confirm by angle. Over-keeping
				// (a higher tilt slipping through) is harmless - the JS picks reflectivity from the min
				// elevation and velocity from the first velocity cut - but dropping the Doppler is not.
				if (elev > baseElev)
				{
					if (!float.IsNaN(angle) && angle > baseAngle + tiltTol)
					{
						completedTilt = true; // crossed into a higher tilt -> tilt 1 fully scanned
						break;
					}
					// A real split cut is only TWO cuts: the surveillance and its Doppler companion. Once we've
						// kept the companion, ANOTHER elevation-number increase we can't confirm as the same
						// angle (the angle byte at ICAO+24 reads NaN on some sites' blocks) is the next tilt -
						// stop rather than keep piling on. Without this bound, a bad angle read ran the "base
						// tilt" up to elev 4-5 and bloated the cache to 20-27 MB (slow to fetch + extract +
						// JS-decode, and too big for the range prefix, forcing a full re-download). The lowest
						// tilt is already complete here (both halves captured).
						// ONE exception, bounded: a dual-PRF pass's SECOND Doppler cut (FindSecondDoppler) - kept only when its
						// angle READS (never on NaN, the bloat case above) at the base angle and it carries velocity.
						if (keptDoppler)
						{
							if (!keptSecondDoppler && !float.IsNaN(angle) && angle <= baseAngle + tiltTol && HasMoment(block, Dvel))
							{
								baseElev = elev;
								keptSecondDoppler = true;
								output.Write(block, 0, block.Length);
								records++;
								continue;
							}
							completedTilt = true;
							break;
						}
						baseElev = elev; // first same-angle split-cut Doppler companion -> keep it, advance marker
					keptDoppler = true;
				}

				output.Write(block, 0, block.Length);
				records++;
			}

			RadarDiagnostics.Log("svc", "extract", ("site", siteId),
				("records", records), ("baseElev", baseElev),
				("keptDoppler", keptDoppler), ("keptSecondDoppler", keptSecondDoppler), ("completedTilt", completedTilt),
				("bytes", records > 0 ? output.Length : 0),
				("msg", $"baseAngle={(float.IsNaN(baseAngle) ? "?" : baseAngle.ToString("0.00"))}°"));

			return records > 0 ? output.ToArray() : null;
		}

		// Whether the 4 bytes at `at` read as a radar callsign (A-Z / 0-9). In an UNCOMPRESSED walk the
		// ICAO sits at a KNOWN offset (Message 31 body + 0) rather than being searched for, so this is not
		// identification - it is an ALIGNMENT CHECK. If the walk has desynced, the odds of landing on four
		// callsign-shaped bytes are small, so this is the cheap tripwire that turns a silent mis-parse into
		// a clean bail-out. (Digits are legal: the ROC test bed KCRI writes radials under "NOK5".)
		private static bool LooksLikeCallsign(byte[] raw, int at)
		{
			if (at + 4 > raw.Length)
			{
				return false;
			}
			for (var i = 0; i < 4; i++)
			{
				var c = raw[at + i];
				if (!((c >= (byte)'A' && c <= (byte)'Z') || (c >= (byte)'0' && c <= (byte)'9')))
				{
					return false;
				}
			}
			return true;
		}

		/// <summary>
		/// Extracts the lowest tilt from an <b>UNCOMPRESSED</b> AR2V volume - the legacy sibling of
		/// <see cref="TryExtractLowestTilt"/>, producing the same KIND of buffer (24-byte header + leading
		/// metadata + the base surveillance cut + its Doppler companion).
		/// </summary>
		/// <remarks>
		/// Important: <b>WHY THIS EXISTS.</b> Pre-2016 archive keys are <c>.gz</c>, and they gunzip to a fully
		/// uncompressed AR2V - no 4-byte control words, no bzip2 LDM blocks. <see cref="TryExtractLowestTilt"/>
		/// walks exactly that structure, so on a legacy volume it finds nothing, returns null, and the caller
		/// caches the WHOLE ~43 MB volume. The tilt was never unreachable; the walker was looking for a
		/// structure that is not there. Consequence, measured: PastCast shipped ~43 MB to the WebView to
		/// render one tilt (~7 MB for a live single-tilt frame), and decodeMs ran ~1900 ms against live's
		/// ~357 ms - on every frame of every replay.
		/// <para>Important: <b>THE DECISION LOGIC IS DELIBERATELY IDENTICAL to TryExtractLowestTilt</b> - anchor on
		/// the first real radial, track the cut's settled angle as the MAX over its own radials, close at an
		/// elevation-NUMBER increase confirmed by angle, and keep at most ONE same-angle Doppler companion (plus, bounded, a dual-PRF pass's second).
		/// Only the WALKER differs. Do not "improve" one path's rules without the other: the split-cut and
		/// settling-radial traps behind those rules cost real bugs (see the comments over there), and two
		/// extractors that disagree about what the base tilt is would be worse than one that is simply wrong.
		/// The ONE rule not mirrored here is TDWR's skipped low-PRF cut (<see cref="IsTdwrVcp"/>): TDWR archives are bzip2
		/// LDM (<c>_V08</c>) only, so no TDWR volume ever reaches this walker.</para>
		/// <para>Important: Record layout, validated by walking 105 cached legacy volumes to exactly 100% of their
		/// length (<c>tools/legacy_volume_scan.py</c>): 12-byte legacy CTM header, 16-byte message header,
		/// body. Size is a big-endian u16 at messageHeader+0 in HALFWORDS covering header+body; type is at
		/// messageHeader+3. Message 31 (digital radial) is VARIABLE length, so its record is
		/// <c>12 + size*2</c>; everything else sits in a fixed <see cref="RadarDataSize"/> frame.</para>
		/// <para>Important: Fields come from KNOWN offsets here (ICAO at body+0, elevation number at body+22, angle at
		/// body+24) rather than an <see cref="IndexOf"/> scan for the callsign, so this path inherits none of
		/// that scan's false-match risk and needs no <c>TryDetectIcao</c>. The +22/+24 offsets are the same
		/// ones <see cref="ElevationOf"/> / <see cref="ElevationAngleOf"/> use.</para>
		/// <para>Important: EVERY anomaly bails, because the caller's existing fallback - cache the whole volume - is
		/// always correct, just slow. A mis-parse that produced a plausible-looking buffer would be far worse
		/// than no extraction at all. That is also how pre-2008 Message-1 volumes degrade safely: they carry
		/// no type-31 records, so nothing is kept and the caller falls back.</para>
		/// </remarks>
		internal static byte[]? TryExtractLowestTiltUncompressed(byte[] raw, string siteId, out bool completedTilt)
		{
			completedTilt = false;
			const int headerSize = 24;
			if (raw.Length < headerSize + CtmHeaderSize + MessageHeaderSize)
			{
				return null;
			}

			// Confirm the container before trusting any offset inside it. The LDM path needs no such check
			// (a bzip2 block either inflates or it does not), but a fixed-offset walk has no self-check.
			if (raw[0] != (byte)'A' || raw[1] != (byte)'R' || raw[2] != (byte)'2' || raw[3] != (byte)'V')
			{
				return null;
			}

			using var output = new MemoryStream(8 * 1024 * 1024);
			output.Write(raw, 0, headerSize);

			const float tiltTol = 0.20f; // the Doppler companion shares the base angle within jitter
			var pos = headerSize;
			var records = 0;
			var radials = 0;
			var inTilt1 = false;       // have we reached the first real radial yet?
			var baseAngle = float.NaN; // settled angle of the base tilt (the MAX over its radials)
			var baseTiltNum = 0;       // the base tilt's elevation NUMBER
			var baseElev = 0;          // highest elevation NUMBER still accepted as the base tilt
			var keptDoppler = false;   // did we keep a higher-numbered same-angle (Doppler) cut?
			var keptSecondDoppler = false; // and a dual-PRF pass's second one?

			while (pos + CtmHeaderSize + MessageHeaderSize <= raw.Length)
			{
				var mh = pos + CtmHeaderSize;
				var sizeHalfwords = (raw[mh] << 8) | raw[mh + 1];
				var msgType = raw[mh + 3];
				// Message 31 is variable-length and declares its own size; every other type sits in a fixed
				// frame. Getting this wrong desyncs the walk, which the guards below then catch.
				var rec = msgType == 31 ? CtmHeaderSize + sizeHalfwords * 2 : RadarDataSize;
				if (rec <= CtmHeaderSize + MessageHeaderSize || pos + rec > raw.Length)
				{
					break; // truncated or desynced - serve what we have (the return re-checks it)
				}

				if (msgType != 31)
				{
					// Leading metadata (Msg 5/13/15/...) the decoder needs - Message 5 in particular carries the
					// VCP table that ReadElevationAngles later reads back out of the extracted tilt. Only what
					// precedes the first radial is kept; trailing end-of-volume messages are not needed.
					if (!inTilt1)
					{
						output.Write(raw, pos, rec);
						records++;
					}
					pos += rec;
					continue;
				}

				var body = mh + MessageHeaderSize;
				if (body + 28 > raw.Length || !LooksLikeCallsign(raw, body))
				{
					break; // the walk has drifted off a record boundary
				}

				var elev = raw[body + 22];
				if (elev is < 1 or > 32)
				{
					break; // an elevation number this far out means we are not where we think we are
				}
				var angle = System.Buffers.Binary.BinaryPrimitives.ReadSingleBigEndian(raw.AsSpan(body + 24, 4));
				radials++;

				if (!inTilt1)
				{
					inTilt1 = true;
					baseAngle = angle;
					baseTiltNum = elev;
					baseElev = elev;
					output.Write(raw, pos, rec);
					records++;
					pos += rec;
					continue;
				}

				// The cut's SETTLED angle is the max over its own radials: the first radial of a cut is a
				// settling radial that reads low (a real 0.5 deg base reads 0.26 deg). Anchoring on that alone puts
				// the 0.48 deg Doppler companion 0.22 deg away - outside tiltTol - so the companion is dropped and
				// the extract has NO VELOCITY AT ALL. Same trap as docs/radar-tilts.md; it produced a wrong
				// answer while this very function was being scoped.
				if (elev == baseTiltNum && !float.IsNaN(angle) && angle > baseAngle)
				{
					baseAngle = angle;
				}

				if (elev > baseElev)
				{
					if (!float.IsNaN(angle) && angle > baseAngle + tiltTol)
					{
						completedTilt = true; // crossed into a genuinely higher tilt
						break;
					}
					if (keptDoppler)
					{
						// Mirror of the LDM walker: a dual-PRF pass's second Doppler cut is the one bounded exception.
						if (!keptSecondDoppler && !float.IsNaN(angle) && angle <= baseAngle + tiltTol && HasMoment(raw[pos..(pos + rec)], Dvel))
						{
							baseElev = elev;
							keptSecondDoppler = true;
						}
						else
						{
							completedTilt = true; // otherwise a split cut is only TWO cuts; we already have both
							break;
						}
					}
					else
					{
						baseElev = elev;
						keptDoppler = true;
					}
				}

				output.Write(raw, pos, rec);
				records++;
				pos += rec;
			}

			RadarDiagnostics.Log("svc", "extract", ("site", siteId), ("path", "uncompressed"),
				("records", records), ("radials", radials), ("baseElev", baseElev),
				("keptDoppler", keptDoppler), ("keptSecondDoppler", keptSecondDoppler), ("completedTilt", completedTilt),
				("bytes", records > 0 ? output.Length : 0), ("srcBytes", raw.Length),
				("msg", $"baseAngle={(float.IsNaN(baseAngle) ? "?" : baseAngle.ToString("0.00"))}°"));

			// Important: No companion means the walk ran but the PAIRING failed, and a base cut without its Doppler
			// companion is a tilt with no velocity - worse than not extracting, because the caller would
			// cache it and every frame of the replay would silently lose Velocity/SRV. Fall back instead.
			return records > 0 && radials > 0 && keptDoppler ? output.ToArray() : null;
		}

		// THE QUICK CUT (2026-12-15, per-pane tilts): the same bytes as the walk below without unpacking the volume up to the
		// tilt. Unpacking is nearly all of a tilt switch: measured over 65 real volumes (699 cuts, every one byte-identical
		// to the walk's), the walk took a median 1016 ms and this 63 ms, for 8.7 records instead of up to 106.
		//
		// How: Message 5 lists the cuts in order, so the tilt's elevation NUMBER is known up front, and a volume's records
		// carry rising numbers. So it goes to where the tilt should start (6 records for a half-degree cut, 3 above that),
		// checks the number there, and searches by halves when the guess is off. The guess only saves time: the edges of the
		// cut are always proved by reading the records on both sides of it.
		//
		// Every doubt (no plan, a record that will not inflate, numbers that don't match the plan, an angle that drifted)
		// returns Unsure, and the walk decides as it always did. NotScanned = the numbers end below the tilt (AVSET).
		private enum QuickCut { Found, NotScanned, Unsure }

		private static QuickCut TryQuickTiltCut(byte[] raw, string siteId, float targetAngle, out byte[]? tilt, out bool completedTilt)
		{
			const int headerSize = 24;
			tilt = null;
			completedTilt = false;
			var wide = RadarCpuWork.Wide || RadarCpuWork.OnWideJob;
			var records = RecordSpans(raw, headerSize).Select(s => new RecordInflate(raw, s.Offset, s.Size) { Wide = wide }).ToArray();
			var queued = new bool[records.Length];

			// Starts these records on the shared helpers (RecordInflate's rule); whoever reads one first waits or inflates it.
			void Ahead(int from, int to)
			{
				for (var i = Math.Max(0, from); i < Math.Min(records.Length, to); i++)
				{
					if (queued[i]) continue;
					queued[i] = true;
					ThreadPool.QueueUserWorkItem(static r => r.RunAhead(), records[i], preferLocal: false);
				}
			}

			var icao = Encoding.ASCII.GetBytes(siteId);
			bool IsRadial(byte[] block) => HasMoment(block, Dref) || HasMoment(block, Dvel);
			int NumberAt(int i) => records[i].Take() is { } block ? ElevationOf(block, icao) : 0;

			// The leading metadata, then the plan it holds.
			var first = 0;
			for (; first < records.Length; first++)
			{
				if (records[first].Take() is not { } block) return QuickCut.Unsure;
				if (IsRadial(block)) break;
			}
			if (first == 0 || first == records.Length) return QuickCut.Unsure;
			if (IndexOf(records[first].Take()!, icao) < 0 && TryDetectIcao(records[first].Take()!, out var real)) icao = real;
			var metadata = Enumerable.Range(0, first).Select(i => (records[i].Take()!, 0)).ToList();
			if (!TryReadElevationTable(metadata, out var cuts)) return QuickCut.Unsure;
			var number = cuts.FindIndex(c => Math.Abs(c.angle - targetAngle) <= 0.03) + 1;
			if (number == 0) return QuickCut.Unsure;

			int Expected(int cut) => cut < 1 || cut > cuts.Count ? 0 : cuts[cut - 1].angle < 1.7 ? 6 : 3;

			// The first record whose number is at least `wanted` (records.Length = none), trying `near` first. -1 = a bad record.
			int StartOf(int wanted, int near)
			{
				int low = first, high = records.Length;
				near = Math.Clamp(near, first, records.Length - 1);
				while (low < high)
				{
					var at = near >= low && near < high ? near : (low + high) / 2;
					near = -1;
					var n = NumberAt(at);
					if (n == 0) return -1;
					if (n < wanted) { low = at + 1; continue; }
					high = at;
					if (at > low) near = at - 1; // prove the edge next
				}
				return low;
			}

			float MedianAngle(int from, int to)
			{
				var angles = Enumerable.Range(from, to - from).Select(i => ElevationAngleOf(records[i].Take()!, icao))
					.Where(a => !float.IsNaN(a)).Order().ToList();
				return angles.Count == 0 ? float.NaN : angles[angles.Count / 2];
			}

			// Every record of the run is a radial record of that cut.
			bool IsWhole(int from, int to, int cut)
			{
				for (var i = from; i < to; i++)
				{
					if (records[i].Take() is not { } block || ElevationOf(block, icao) != cut || !IsRadial(block)) return false;
				}
				return to > from;
			}

			var guess = first + Enumerable.Range(1, number - 1).Sum(Expected);
			Ahead(guess - 1, guess + Expected(number) + 1);
			var start = StartOf(number, guess);
			if (start < 0) return QuickCut.Unsure;
			if (start == records.Length) return QuickCut.NotScanned;
			var end = StartOf(number + 1, start + Expected(number));
			if (end < 0) return QuickCut.Unsure;
			Ahead(start, end);
			if (!IsWhole(start, end, number)) return QuickCut.Unsure;
			var angle = MedianAngle(start, end);
			if (!(Math.Abs(angle - targetAngle) <= TiltMatchTol)
				|| !Enumerable.Range(start, end - start).Any(i => HasMoment(records[i].Take()!, Dref)))
			{
				return QuickCut.Unsure;
			}

			// Its Doppler companion: the very next cut, when it is at the same angle and carries velocity (the walk's rule).
			if (end < records.Length)
			{
				var next = NumberAt(end);
				if (next == 0) return QuickCut.Unsure;
				if (Math.Abs(ElevationAngleOf(records[end].Take()!, icao) - angle) <= 2 * TiltAngleTol)
				{
					Ahead(end, end + Expected(next) + 1);
					var after = StartOf(next + 1, end + Expected(next));
					if (after < 0 || !IsWhole(end, after, next)) return QuickCut.Unsure;
					if (Math.Abs(MedianAngle(end, after) - angle) <= TiltAngleTol
						&& Enumerable.Range(end, after - end).Any(i => HasMoment(records[i].Take()!, Dvel)))
					{
						end = after;
					}
				}
			}

			// Not the walk's answer for a volume's last tilt (34 of 369 real cuts say true here); a whole-volume caller ignores it.
			completedTilt = end < records.Length;
			var parts = Enumerable.Range(0, first).Concat(Enumerable.Range(start, end - start)).Select(i => records[i].Take()!).ToList();
			tilt = new byte[headerSize + parts.Sum(p => p.Length)];
			Buffer.BlockCopy(raw, 0, tilt, 0, headerSize);
			var pos = headerSize;
			foreach (var part in parts)
			{
				Buffer.BlockCopy(part, 0, tilt, pos, part.Length);
				pos += part.Length;
			}
			RadarDiagnostics.Log("svc", "extract", ("site", siteId), ("records", parts.Count), ("completedTilt", completedTilt),
				("bytes", tilt.Length), ("msg", $"tilt {targetAngle:0.00}° -> {angle:0.00}° (quick, {end - start}blk)"));
			return QuickCut.Found;
		}

		/// <summary>One higher tilt's records cut from a whole volume: the quick cut, or the walk when that is unsure.</summary>
		internal static byte[]? TryExtractTiltByAngle(byte[] raw, string siteId, float targetAngle, out bool completedTilt)
		{
			completedTilt = false;
			if (raw.Length < 28 || float.IsNaN(targetAngle)) return null;
			switch (TryQuickTiltCut(raw, siteId, targetAngle, out var tilt, out completedTilt))
			{
				case QuickCut.Found:
					return tilt;
				case QuickCut.NotScanned:
					RadarDiagnostics.Log("svc", "extract", ("site", siteId), ("lvl", "warn"),
						("msg", $"no cut at {targetAngle:0.00}° (the scan ended below it)"));
					return null;
				default:
					return WalkForTiltByAngle(raw, siteId, targetAngle, out completedTilt);
			}
		}

		// Builds a minimal uncompressed volume containing only the tilt at <paramref name="targetAngle"/>
		// - the higher-tilt sibling of TryExtractLowestTilt, producing a byte-identical KIND of buffer
		// (24-byte header + leading metadata + one surveillance cut + its Doppler companion). Because the
		// result holds exactly ONE tilt, the JS decoder's `Math.min(listElevations())` picks that tilt's
		// surveillance for reflectivity and findVelocityElevation picks its companion for velocity - the
		// same as for the base tilt. So nothing downstream of this function knows tilts exist.
		//
		// This does NOT replace TryExtractLowestTilt, and the two aren't redundant: the base path anchors
		// on the FIRST radial (whatever its angle), so it works on a volume whose Message 5 won't parse,
		// or a legacy file with no elevation table at all. Targeting a specific tilt inherently requires
		// knowing the VCP's designed angles (ReadElevationAngles) up front, so this path is only reachable
		// once that table has been read - and it's only used for tilts above the base.
		//
		// Groups records by elevation NUMBER and decides per COMPLETED group, rather than per radial as
		// the base path does. That's deliberate: a cut's first radial is a settling radial that can read
		// well below the true angle (a real 0.5 deg reading 0.27 deg), and a stray ICAO+24 float misread mid-cut
		// reads NaN - both of which a per-radial angle test mishandles (they're the origin of the base
		// path's tiltTol / keptDoppler / max-over-radials heuristics).
		//
		// A group's angle is the MEDIAN of its radials - NOT the max, which is what SelectLatestSweep
		// settled on for the same reason. The max is pulled upward by jitter toward the NEXT tilt and
		// collides with it: measured on KTLX VCP 212, the 0.48 deg cut's radials run to 0.68 deg, so a max-based
		// angle matched a request for the 0.88 deg tilt and silently served the 0.5 deg sweep instead (caught by
		// tools/TiltCheck, which showed the 0.9 deg extraction returning byte-identical output to the base
		// tilt). The median ignores both the low settling radial and the high jitter tail.
		//
		// Stops as soon as the target tilt is complete, so a low target never decompresses the whole
		// volume, and memory stays bounded to ~2 cuts rather than the whole ~86 MB decompressed volume.
		// completedTilt reports that a LATER group was reached, proving the tilt was fully scanned - a
		// truncated (range-prefix) buffer ends mid-cut and reports false, so the caller re-fetches in full.
		// Returns null if the volume carries no cut at that angle.
		internal static byte[]? WalkForTiltByAngle(byte[] raw, string siteId, float targetAngle, out bool completedTilt)
		{
			completedTilt = false;
			const int headerSize = 24;
			if (raw.Length < headerSize + 4 || float.IsNaN(targetAngle))
			{
				return null;
			}

			var icao = System.Text.Encoding.ASCII.GetBytes(siteId);
			var icaoResolved = false;

			var metadata = new List<byte[]>();  // leading metadata (Msg 5/13/15/...) the decoder needs
			var seenRadial = false;

			// The elevation-NUMBER group currently being accumulated.
			var groupNum = 0;
			var groupBlocks = new List<byte[]>();
			var groupAngles = new List<float>();
			var groupHasRef = false;
			var groupHasVel = false;

			// The cut's settled angle: the median of its radials' reported angles (see the note above on
			// why not the max). NaN when no radial in the cut reported a usable angle.
			float GroupAngle()
			{
				if (groupAngles.Count == 0)
				{
					return float.NaN;
				}
				groupAngles.Sort();
				return groupAngles[groupAngles.Count / 2];
			}

			// The target tilt, once found: its surveillance cut, then its Doppler companion.
			var kept = new List<byte[]>();
			var keptAngle = float.NaN;
			var keptCompanion = false;
			var done = false;

			// Decides what to do with a finished group. Returns true when the target tilt is complete
			// (the caller then stops decompressing).
			bool FlushGroup()
			{
				if (groupBlocks.Count == 0)
				{
					return false;
				}

				var angle = GroupAngle();
				if (kept.Count == 0)
				{
					// Still hunting: keep this group only if it's the target tilt's surveillance cut.
					// TiltMatchTol (designed-vs-observed drift), not TiltAngleTol (same-tilt dedupe).
					if (groupHasRef && !float.IsNaN(angle) && Math.Abs(angle - targetAngle) <= TiltMatchTol)
					{
						kept.AddRange(groupBlocks);
						keptAngle = angle;
					}
					return false;
				}

				// We have the surveillance cut. The very next group is its Doppler companion when it
				// carries VELOCITY at the SAME angle (not reflectivity - a short-PRT Doppler's
				// range-folded reflectivity can fail HasMoment's gate-count check). Anything else is
				// the next tilt, which proves ours finished. A clear-air VCP's single combined cut
				// carries velocity itself, so it simply takes this exit with no companion. Compared
				// against the cut we KEPT (observed vs observed), so this is the same-tilt tolerance.
				if (!keptCompanion && groupHasVel && !float.IsNaN(angle)
					&& Math.Abs(angle - keptAngle) <= TiltAngleTol)
				{
					kept.AddRange(groupBlocks);
					keptCompanion = true;
					return false;
				}

				return true; // reached a later cut -> the target tilt is fully scanned
			}

			var pos = headerSize;
			while (pos + 4 <= raw.Length && !done)
			{
				var controlWord = (raw[pos] << 24) | (raw[pos + 1] << 16) | (raw[pos + 2] << 8) | raw[pos + 3];
				pos += 4;
				var size = Math.Abs(controlWord);
				if (size <= 0 || pos + size > raw.Length)
				{
					break;
				}

				byte[] block;
				try
				{
					block = Bzip2Records.Decompress(raw, pos, size); // reuses its tables: see Bzip2Records
				}
				catch
				{
					break; // malformed record (or a prefix cut mid-record): serve what we have
				}
				pos += size;

				var hasRef = HasMoment(block, Dref);

				// Resolve the real data ICAO once, on the first radial (see TryExtractLowestTilt): a few
				// radars write radials under a different callsign than their bucket key (KCRI -> "NOK5").
				if (!icaoResolved && hasRef)
				{
					if (IndexOf(block, icao) < 0 && TryDetectIcao(block, out var real))
					{
						icao = real;
					}
					icaoResolved = true;
				}

				var elev = ElevationOf(block, icao);
				var angle = ElevationAngleOf(block, icao);
				var isRadial = elev >= 1 && (hasRef || HasMoment(block, Dvel));

				if (!isRadial && !seenRadial)
				{
					metadata.Add(block); // leading metadata: copied into every tilt's buffer
					continue;
				}
				if (!isRadial)
				{
					continue; // trailing/interleaved non-radial record: not ours to carry
				}
				seenRadial = true;

				if (groupBlocks.Count > 0 && elev != groupNum)
				{
					done = FlushGroup();
					if (done)
					{
						completedTilt = true;
						break;
					}
					groupBlocks.Clear();
					groupAngles.Clear();
					groupHasRef = false;
					groupHasVel = false;
				}

				groupNum = elev;
				groupBlocks.Add(block);
				groupHasRef |= hasRef;
				groupHasVel |= HasMoment(block, Dvel);
				if (!float.IsNaN(angle))
				{
					groupAngles.Add(angle); // reduced to the cut's median in GroupAngle()
				}
			}

			// EOF while still inside a group: flush it, but don't claim the tilt is complete - we never
			// saw a following cut, so a truncated prefix is indistinguishable from a short volume.
			if (!done)
			{
				FlushGroup();
			}

			if (kept.Count == 0)
			{
				RadarDiagnostics.Log("svc", "extract", ("site", siteId), ("lvl", "warn"),
					("msg", $"no cut at {targetAngle:0.00}° (tilt not in volume)"));
				return null;
			}

			using var output = new MemoryStream(8 * 1024 * 1024);
			output.Write(raw, 0, headerSize);
			foreach (var m in metadata)
			{
				output.Write(m, 0, m.Length);
			}
			foreach (var k in kept)
			{
				output.Write(k, 0, k.Length);
			}

			RadarDiagnostics.Log("svc", "extract", ("site", siteId),
				("records", metadata.Count + kept.Count), ("completedTilt", completedTilt),
				("keptDoppler", keptCompanion), ("bytes", output.Length),
				("msg", $"tilt {targetAngle:0.00}° -> {keptAngle:0.00}° ({kept.Count}blk)"));

			return output.ToArray();
		}

		// Per-target hunt state for TryExtractTiltsByAngles: the requested angle (the result key), the cut's
		// kept blocks (surveillance, then optionally its Doppler companion), and the flags that drive the same
		// surveillance->companion->done sequence TryExtractTiltByAngle's FlushGroup walks - but for every target
		// at once. JustGotSurveillance = the surveillance cut was the IMMEDIATELY-previous group, so THIS
		// group is its companion candidate (the companion is always the very next group).
		private sealed class MultiTiltTarget
		{
			public float Angle;
			public readonly List<byte[]> Kept = new();
			public float KeptAngle = float.NaN;
			public bool GotSurveillance;
			public bool JustGotSurveillance;
			public bool CompanionResolved;
		}

		// Extracts SEVERAL tilts in ONE decompression pass over the raw volume - the storm-motion (VWP) path
		// needs the bottom ~8 velocity cuts, and pulling them one at a time (TryExtractTiltByAngle per angle)
		// re-read the ~86 MB raw and re-bzip2-decompressed the records from the file START for EACH cut: cut 1
		// decompressed N times, cut 2 N-1 times, ... - O(N^2) redundant decompression over the same bytes
		// (measured ~11 s for 8 tilts, SRV's long pole). This walks the volume ONCE, decompressing every record
		// a single time, groups by elevation NUMBER, and slices out every requested cut (+ its Doppler
		// companion) as it passes, stopping once it's above the highest requested angle. Returns a map from each
		// requested angle to its tilt buffer, BYTE-IDENTICAL in kind + content to what TryExtractTiltByAngle
		// produces for that angle (same header + metadata + kept-block layout), so the display tilt-switch path
		// happily reuses these cache files. A requested angle the volume doesn't carry is simply absent.
		//
		// Important: VWP-ONLY. The DISPLAY tilt-switch path stays on TryExtractTiltByAngle (battle-hardened +
		// TiltCheck-validated) - this shares its cut-selection rules verbatim (median angle, surveillance +
		// Doppler companion, TiltMatchTol vs TiltAngleTol) but is a separate method, so a defect here can only
		// affect the auto storm-motion, never the radar on screen.
		internal static Dictionary<float, byte[]> TryExtractTiltsByAngles(byte[] raw, string siteId, IReadOnlyList<float> targetAngles)
		{
			var result = new Dictionary<float, byte[]>();
			const int headerSize = 24;
			if (raw.Length < headerSize + 4 || targetAngles is null || targetAngles.Count == 0)
			{
				return result;
			}

			var targets = new List<MultiTiltTarget>(targetAngles.Count);
			var maxTarget = float.NegativeInfinity;
			foreach (var a in targetAngles)
			{
				if (float.IsNaN(a)) continue;
				targets.Add(new MultiTiltTarget { Angle = a });
				if (a > maxTarget) maxTarget = a;
			}
			if (targets.Count == 0)
			{
				return result;
			}

			var icao = System.Text.Encoding.ASCII.GetBytes(siteId);
			var icaoResolved = false;
			var metadata = new List<byte[]>();  // leading metadata (Msg 5/13/15/...), shared by every output buffer
			var seenRadial = false;

			var groupNum = 0;
			var groupBlocks = new List<byte[]>();
			var groupAngles = new List<float>();
			var groupHasRef = false;
			var groupHasVel = false;

			float GroupAngle()
			{
				if (groupAngles.Count == 0) return float.NaN;
				groupAngles.Sort();
				return groupAngles[groupAngles.Count / 2];
			}

			// Process one COMPLETED elevation group against every target: first resolve a pending Doppler
			// companion (a target whose surveillance was the immediately-previous group), then match this group
			// as a new surveillance cut for any target still hunting. Mirrors FlushGroup's two roles, for all
			// targets at once. Returns whether any target is still awaiting its companion (its surveillance was
			// THIS group) - so the caller keeps decompressing one more group before an early exit.
			bool ProcessGroup()
			{
				if (groupBlocks.Count == 0) return false;
				var gAngle = GroupAngle();
				// Companion phase.
				foreach (var t in targets)
				{
					if (t.GotSurveillance && !t.CompanionResolved && t.JustGotSurveillance)
					{
						if (groupHasVel && !float.IsNaN(gAngle) && Math.Abs(gAngle - t.KeptAngle) <= TiltAngleTol)
						{
							t.Kept.AddRange(groupBlocks); // Doppler companion at the same angle
						}
						t.CompanionResolved = true;       // resolved either way (companion kept, or none -> surveillance only)
						t.JustGotSurveillance = false;
					}
				}
				// Surveillance phase.
				var pending = false;
				foreach (var t in targets)
				{
					if (!t.GotSurveillance && groupHasRef && !float.IsNaN(gAngle)
						&& Math.Abs(gAngle - t.Angle) <= TiltMatchTol)
					{
						t.Kept.AddRange(groupBlocks);
						t.KeptAngle = gAngle;
						t.GotSurveillance = true;
						t.JustGotSurveillance = true;
					}
					if (t.JustGotSurveillance) pending = true;
				}
				return pending;
			}

			var pos = headerSize;
			while (pos + 4 <= raw.Length)
			{
				var controlWord = (raw[pos] << 24) | (raw[pos + 1] << 16) | (raw[pos + 2] << 8) | raw[pos + 3];
				pos += 4;
				var size = Math.Abs(controlWord);
				if (size <= 0 || pos + size > raw.Length)
				{
					break;
				}

				byte[] block;
				try
				{
					block = Bzip2Records.Decompress(raw, pos, size); // reuses its tables: see Bzip2Records
				}
				catch
				{
					break; // malformed / truncated record: serve what we have
				}
				pos += size;

				var hasRef = HasMoment(block, Dref);
				if (!icaoResolved && hasRef)
				{
					if (IndexOf(block, icao) < 0 && TryDetectIcao(block, out var real)) icao = real;
					icaoResolved = true;
				}

				var elev = ElevationOf(block, icao);
				var angle = ElevationAngleOf(block, icao);
				var isRadial = elev >= 1 && (hasRef || HasMoment(block, Dvel));

				if (!isRadial && !seenRadial) { metadata.Add(block); continue; }
				if (!isRadial) continue;
				seenRadial = true;

				if (groupBlocks.Count > 0 && elev != groupNum)
				{
					var pendingCompanion = ProcessGroup();
					var g = GroupAngle();
					groupBlocks.Clear(); groupAngles.Clear(); groupHasRef = false; groupHasVel = false;
					// Past the highest requested cut (with tolerance) and nothing awaiting a companion -> every
					// remaining cut is higher (bottom-up scan), so stop decompressing. Bounds the pass to ~the
					// top target's cut even when a requested tilt is absent (it'd never resolve otherwise).
					if (!float.IsNaN(g) && g > maxTarget + TiltMatchTol && !pendingCompanion)
					{
						groupBlocks.Clear();
						break;
					}
				}

				groupNum = elev;
				groupBlocks.Add(block);
				groupHasRef |= hasRef;
				groupHasVel |= HasMoment(block, Dvel);
				if (!float.IsNaN(angle)) groupAngles.Add(angle);
			}

			ProcessGroup(); // flush the final group (EOF), if the early exit didn't already clear it

			// One output buffer per target that found a cut: 24-byte header + shared metadata + its kept blocks
			// (byte-identical to TryExtractTiltByAngle's layout).
			foreach (var t in targets)
			{
				if (t.Kept.Count == 0) continue;
				using var output = new MemoryStream(8 * 1024 * 1024);
				output.Write(raw, 0, headerSize);
				foreach (var m in metadata) output.Write(m, 0, m.Length);
				foreach (var k in t.Kept) output.Write(k, 0, k.Length);
				result[t.Angle] = output.ToArray();
			}
			return result;
		}

		// Detects the ACTUAL internal ICAO from a Message-31 radial block. The AWS bucket key is the site
		// id (e.g. "KCRI"), but a few radars - notably the ROC test bed KCRI - write their radials under a
		// DIFFERENT callsign (KCRI's is "NOK5"). When the site id isn't present, ElevationOf/
		// ElevationAngleOf (which locate the radial header via IndexOf(icao)) return 0/NaN for every radial,
		// so the tilt walk never anchors and the whole ~54 MB volume gets cached (a blob the JS can't
		// render). We recover the real ICAO by the Message-31 header signature at each record start:
		// 4 alphanumeric ICAO bytes, then a valid ms-of-day (+4), azimuth float (+12, [0,360)), elevation
		// number (+22, 1..32) and elevation-angle float (+24, [-2,75]). The real ICAO repeats once per
		// radial, so we return the MOST FREQUENT match (coincidental hits in binary data are rare and few).
		internal static bool TryDetectIcao(byte[] block, out byte[] icao)
		{
			var counts = new Dictionary<string, int>();
			var span = block.AsSpan();
			for (var p = 0; p + 28 <= block.Length; p++)
			{
				var b0 = block[p];
				if (!((b0 >= 'A' && b0 <= 'Z') || (b0 >= '0' && b0 <= '9')))
				{
					continue; // cheap reject: an ICAO starts with an alphanumeric
				}
				var alnum = true;
				for (var k = 1; k < 4; k++)
				{
					var b = block[p + k];
					if (!((b >= 'A' && b <= 'Z') || (b >= '0' && b <= '9'))) { alnum = false; break; }
				}
				if (!alnum)
				{
					continue;
				}

				var ms = ((uint)block[p + 4] << 24) | ((uint)block[p + 5] << 16) | ((uint)block[p + 6] << 8) | block[p + 7];
				if (ms > 86_400_000)
				{
					continue;
				}
				var az = System.Buffers.Binary.BinaryPrimitives.ReadSingleBigEndian(span.Slice(p + 12, 4));
				var ang = System.Buffers.Binary.BinaryPrimitives.ReadSingleBigEndian(span.Slice(p + 24, 4));
				var elev = block[p + 22];
				// The range checks also reject NaN (all NaN comparisons are false).
				if (az >= 0f && az < 360f && ang >= -2f && ang <= 75f && elev >= 1 && elev <= 32)
				{
					var key = System.Text.Encoding.ASCII.GetString(block, p, 4);
					counts[key] = counts.TryGetValue(key, out var c) ? c + 1 : 1;
				}
			}

			if (counts.Count == 0)
			{
				icao = Array.Empty<byte>();
				return false;
			}
			var best = counts.Aggregate((a, b) => b.Value > a.Value ? b : a).Key;
			icao = System.Text.Encoding.ASCII.GetBytes(best);
			return true;
		}

		internal static int ElevationOf(byte[] block, byte[] icao)
		{
			var i = IndexOf(block, icao);
			if (i < 0 || i + 22 >= block.Length)
			{
				return 0;
			}

			// Elevation number is a 1-based index into the VCP's elevation list (1..~25). Anything
			// outside a plausible range is a false ICAO match inside non-radial (metadata) data, so
			// report 0 ("not a radial") rather than a bogus tilt boundary.
			var elev = block[i + 22];
			return elev is >= 1 and <= 32 ? elev : 0;
		}

		/// <summary>The first RADIAL record in a decompressed volume - a plausible elevation number AND a reflectivity or
		/// velocity moment, the prefix extractor's own test. Everything before it is the leading metadata the cut copies.</summary>
		/// <remarks>Important: NEVER <c>elev &gt;= 1</c> alone: the metadata record holds the ICAO where byte +22 can read as a
		/// plausible elevation (ReadVcpFromMetadata's NOTE), so the index collapsed to 0 and every whole-volume cut - every
		/// rescan frame, every pass 1 cut from a whole volume - shipped WITHOUT its metadata: no VCP / mode / rescans for the
		/// scan readout (bugs.md S25).</remarks>
		internal static int FirstRadialIndex(List<(byte[] block, int elev)> blocks) =>
			blocks.FindIndex(b => b.elev >= 1 && (HasMoment(b.block, Dref) || HasMoment(b.block, Dvel)));

		/// <summary>A cached single-tilt buffer cut WITHOUT its leading metadata (the pre-S25 whole-volume cut): its first
		/// record is already a Message 31 radial. False for a legacy (Message 1) or raw-fallback buffer.</summary>
		internal static bool LacksLeadingMetadata(byte[] tilt)
		{
			const int headerSize = 24;
			var type = headerSize + CtmHeaderSize + 3;
			return tilt.Length > type && tilt[type] == 31 && HasMoment(tilt, Dref);
		}

		// Moment-block markers: a Message 31 generic data-moment block starts with a 'D' type byte
		// + 3-char moment name. SAILS detection keys on reflectivity-vs-velocity presence.
		internal static readonly byte[] Dref = System.Text.Encoding.ASCII.GetBytes("DREF");
		internal static readonly byte[] Dvel = System.Text.Encoding.ASCII.GetBytes("DVEL");

		// Elevation ANGLE (degrees) from the first Message 31 radial header in a block: a 4-byte
		// big-endian float at ICAO+24. Unlike the elevation NUMBER, this is the same for the base
		// 0.5 deg cut and its SAILS re-scan, which is how we recognize the re-scan. NaN if not found.
		internal static float ElevationAngleOf(byte[] block, byte[] icao)
		{
			var i = IndexOf(block, icao);
			if (i < 0 || i + 28 > block.Length)
			{
				return float.NaN;
			}
			return System.Buffers.Binary.BinaryPrimitives.ReadSingleBigEndian(block.AsSpan(i + 24, 4));
		}

		// Whether a generic data-moment block (e.g. "DREF" reflectivity, "DVEL" velocity) is present
		// with a plausible gate count (1..2000) - the count is a u16 eight bytes after the name. The
		// gate-count check rejects coincidental ASCII matches in non-moment data.
		internal static bool HasMoment(byte[] block, byte[] name)
		{
			// Important: KEEPS SEARCHING PAST A FAILED GATE CHECK - it used to test only the FIRST match and give up,
			// which is a false NEGATIVE whenever a coincidental copy of the name sits before a real block.
			// Measured 2026-09-08 on KINX_20130531_234913: its extract holds 721 "DVEL" byte sequences - 720
			// real ones plus one landing inside elev 1's payload at offset 4.3 M with a nonsense gate count of
			// 17990. Reading only that one, this reported "no velocity" for a volume that plainly has it.
			// The gate-count test was always the thing that separates a real block from a coincidence; all
			// that was missing was continuing the scan when it fails. Rarely reachable on a single
			// decompressed LDM block (the original caller), near-certain on a whole multi-radial buffer.
			var from = 0;
			while (true)
			{
				var p = IndexOf(block, name, from);
				if (p < 0 || p + 10 > block.Length)
				{
					return false;
				}
				var gates = (block[p + 8] << 8) | block[p + 9];
				if (gates is >= 1 and <= 2000)
				{
					return true;
				}
				from = p + 1; // coincidental ASCII match - keep looking for a real one
			}
		}

		internal static int IndexOf(byte[] haystack, byte[] needle) => IndexOf(haystack, needle, 0);

		internal static int IndexOf(byte[] haystack, byte[] needle, int startAt)
		{
			var last = haystack.Length - needle.Length;
			for (var i = Math.Max(0, startAt); i <= last; i++)
			{
				var k = 0;
				while (k < needle.Length && haystack[i + k] == needle[k])
				{
					k++;
				}
				if (k == needle.Length)
				{
					return i;
				}
			}
			return -1;
		}
	}
}
