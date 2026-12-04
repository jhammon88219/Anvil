using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Anvil.Models;
using Xunit;
using Xunit.Abstractions;

namespace Anvil.Tests
{
	/// <summary>
	/// Radar cutover phase 1: the storm motion must be V1's (radar-decode.js decodeVwp and its helpers, run under Node.js by
	/// Archive/RadarEngineV1/tools/radar-v2-key/vwp.mjs and bunkers.mjs). The expected numbers below are V1's own output. Every real volume at
	/// hand is too shallow for a motion, so the Bunkers and mean-wind tiers are checked on hand-built profiles (bunkers.mjs)
	/// and the real files check each cut's rings and the diagnostics text. With ANVIL_V1_VELOCITY_KEYS pointing at the
	/// harness's output folder, every *.vwp.json there is compared ring by ring as well (including whole volumes copied to
	/// the harness's vwp folder).
	/// </summary>
	public class RadarV2StormMotionTests(ITestOutputHelper output)
	{
		private static string CorpusDir() => Path.Combine(RepoRoot(), "Anvil.App", "Assets", "RadarCorpus");

		private static string RepoRoot()
		{
			for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
			{
				if (File.Exists(Path.Combine(dir.FullName, "Anvil.slnx"))) { return dir.FullName; }
			}
			throw new InvalidOperationException("Anvil.slnx not found above the test output folder");
		}

		// bunkers.mjs's profile(): a level every `step` m, the wind turning and strengthening with height, one point per angle.
		private static List<RadarVwpPoint> Profile(int from, int to, int step, double turnDeg, double baseSpeed, double shearPerKm, params double[] phis)
		{
			var pts = new List<RadarVwpPoint>();
			for (var h = from; h <= to; h += step)
			{
				var sp = baseSpeed + shearPerKm * h / 1000;
				var dir = (200 + turnDeg * h / 6000) * Math.PI / 180;
				foreach (var phi in phis)
					pts.Add(new RadarVwpPoint(h + (phi - phis[0]) * 3, sp * Math.Sin(dir), sp * Math.Cos(dir), phi, 0));
			}
			return pts;
		}

		private static RadarStormMotionResult Bunkers(List<RadarVwpPoint> points) =>
			RadarStormMotion.BunkersFromProfile(RadarStormMotion.SelectTargetHeights(points.OrderBy(p => p.Height).ToList()));

		public static TheoryData<string, List<RadarVwpPoint>, double, double, string, int, int, bool, string?> Tiers => new()
		{
			{ "bunkers", Profile(100, 6200, 90, 70, 5, 4, 0.5, 1.3), 13.393296472741028, 270.5844344082365, "Bunkers R", 25, 6040, true, null },
			{ "meanNoHead", Profile(100, 4200, 120, 40, 6, 3, 0.9), 12.312429459596544, 216.52461624016775, "Mean wind", 18, 4180, false, "noHead" },
			{ "gap", Profile(100, 1500, 100, 30, 6, 3, 0.5).Concat(Profile(3500, 6100, 100, 30, 6, 3, 6.4)).ToList(),
				14.99614291721251, 218.36893316098525, "Mean wind", 18, 6000, false, "gapTooLarge" },
			{ "weakShear", Profile(100, 6200, 100, 0, 12, 0, 1.8), 12, 199.99999999999997, "Mean wind", 25, 6000, true, "weakShear" },
		};

		[Theory]
		[MemberData(nameof(Tiers))]
		public void Bunkers_GivesV1sMotion(string name, List<RadarVwpPoint> points, double speed, double dir, string source,
			int layers, int topM, bool deep, string? why)
		{
			var r = Bunkers(points);
			output.WriteLine($"{name}: {r}");
			Assert.False(r.Insufficient);
			Assert.Equal(speed, r.SpeedMs, 1e-9);
			Assert.Equal(dir, r.DirectionDeg, 1e-9);
			Assert.Equal(source, r.Source);
			Assert.Equal(layers, r.Layers);
			Assert.Equal(topM, r.TopM);
			Assert.Equal(deep, r.Deep);
			Assert.Equal(why, r.Why);
		}

		[Fact]
		public void Bunkers_ShallowOrSparseProfilesAreInsufficient()
		{
			var shallow = Bunkers(Profile(100, 1800, 100, 30, 6, 3, 0.5));
			Assert.True(shallow.Insufficient);
			Assert.Equal(1700, shallow.TopM);
			Assert.Equal("shallow", shallow.Why);
			var few = Bunkers(Profile(2600, 3000, 200, 30, 6, 3, 0.5));
			Assert.True(few.Insufficient);
			Assert.Equal(3000, few.TopM);
			Assert.Equal("shallow", few.Why);
		}

		[Theory]
		[InlineData("KBUF_20260720_134625", 505, 50, "0.4d:50p/68-569m/50r<60@59km:-")]
		[InlineData("KCBX_20260720_145302", 705, 49, "0.5d:49p/91-705m/50r<60@59km:sym1")]
		[InlineData("KCYS_20261010_212604", 381, 21, "0.6d:21p/107-381m/50r<60@32km:cov24,pts4,sym1")]
		[InlineData("KCYS_20261010_213103_p2_213328", 249, 19, "0.6d:19p/107-340m/50r<60@29km:cov22,pts8,sym1")]
		[InlineData("KGRB_20260720_153535", 249, 25, "0.5d:25p/91-356m/50r<60@34km:pts16,cov9")]
		[InlineData("KILX_20260812_010848", 705, 50, "0.5d:50p/91-705m/50r<60@59km:-")]
		[InlineData("KIWA_20260720_145829", 750, 50, "0.5d:50p/99-750m/50r<60@59km:-")]
		[InlineData("KMLB_20260905_200222", 705, 42, "0.5d:42p/91-705m/50r<60@59km:sym8")]
		public void OneTilt_IsTooShallow_AsV1Says(string file, int topM, int rings, string detail)
		{
			var r = RadarStormMotion.Compute([File.ReadAllBytes(Path.Combine(CorpusDir(), file + ".V06"))]);
			Assert.True(r.Insufficient);
			Assert.Equal("shallow", r.Why);
			Assert.Equal(topM, r.TopM);
			Assert.Equal(1, r.Cuts);
			Assert.Equal(rings, r.Rings);
			Assert.Equal(new[] { detail }, r.Detail);
		}

		[Fact]
		public void TwoFiles_MergeTheirCuts_AndAnUnreadableFileIsSkipped()
		{
			var a = File.ReadAllBytes(Path.Combine(CorpusDir(), "KBUF_20260720_134625.V06"));
			var b = File.ReadAllBytes(Path.Combine(CorpusDir(), "KBUF_20260720_140342.V06"));
			var r = RadarStormMotion.Compute([a, new byte[] { 1, 2, 3 }, b]);
			Assert.Equal(2, r.Cuts);
			Assert.Equal(100, r.Rings);
			Assert.Equal(505, r.TopM);
			Assert.Equal(new[] { "0.4d:50p/68-569m/50r<60@59km:-", "0.4d:50p/68-569m/50r<60@59km:-" }, r.Detail);
		}

		// Ring by ring against every key the harness wrote (corpus files, the KBUF pair, whole volumes in <work>\vwp).
		[Fact]
		public void EveryKey_MatchesV1RingByRing()
		{
			if (Environment.GetEnvironmentVariable("ANVIL_V1_VELOCITY_KEYS") is not { } keyDir || !Directory.Exists(keyDir))
			{
				output.WriteLine("ANVIL_V1_VELOCITY_KEYS not set: skipped");
				return;
			}
			var vwpDir = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(keyDir).TrimEnd(Path.DirectorySeparatorChar))!, "vwp");
			var keys = Directory.GetFiles(keyDir, "*.vwp.json");
			Assert.NotEmpty(keys);
			foreach (var keyFile in keys)
			{
				var label = Path.GetFileName(keyFile)[..^".vwp.json".Length];
				using var doc = JsonDocument.Parse(File.ReadAllText(keyFile));
				var files = doc.RootElement.GetProperty("files").EnumerateArray().ToList();
				var paths = files.Select(f => f.GetProperty("name").GetString()!)
					.Select(name => File.Exists(Path.Combine(CorpusDir(), name)) ? Path.Combine(CorpusDir(), name) : Path.Combine(vwpDir, label, name))
					.ToList();
				var differences = 0;
				for (var i = 0; i < files.Count; i++)
				{
					var tilt = RadarTilt.Parse(File.ReadAllBytes(paths[i]));
					var cuts = files[i].GetProperty("cuts").EnumerateArray().ToList();
					var mine = tilt.ElevationNumbers
						.Select(e => tilt.Sweep(e, "VEL"))
						.Where(s => s is not null && !(double.IsFinite(RadarVelocity.MedianElevation(s)) && RadarVelocity.MedianElevation(s) > 7.0))
						.ToList();
					Assert.Equal(cuts.Count, mine.Count);
					for (var c = 0; c < cuts.Count; c++)
					{
						var sweep = mine[c]!;
						Assert.Equal(cuts[c].GetProperty("elev").GetInt32(), sweep.ElevationNumber);
						var (pts, _) = RadarVelocity.VadRings(sweep, RadarVelocity.DealiasUnseeded(sweep));
						var v1 = cuts[c].GetProperty("pts").EnumerateArray().ToList();
						Assert.Equal(v1.Count, pts.Count);
						for (var p = 0; p < pts.Count; p++)
						{
							var k = v1[p].EnumerateArray().Select(x => x.GetDouble()).ToArray();
							double[] m = [pts[p].Height, pts[p].U, pts[p].V, pts[p].Phi, pts[p].Range];
							for (var q = 0; q < 5; q++)
							{
								if (Math.Abs(k[q] - m[q]) <= 1e-9 * Math.Max(1, Math.Abs(k[q]))) continue;
								if (differences++ < 10) output.WriteLine($"{label} file {i} cut {c} ring {p} field {q}: V1 {k[q]} V2 {m[q]}");
							}
						}
					}
				}
				var result = RadarStormMotion.Compute(paths.Select(File.ReadAllBytes));
				var key = doc.RootElement.GetProperty("result");
				output.WriteLine($"{label}: {result.Insufficient} {result.SpeedMs:F3} m/s {result.DirectionDeg:F1} deg {result.Source} top {result.TopM} cuts {result.Cuts}");
				Assert.Equal(key.TryGetProperty("insufficient", out var ins) && ins.GetBoolean(), result.Insufficient);
				Assert.Equal(key.GetProperty("topM").GetInt32(), result.TopM);
				Assert.Equal(key.GetProperty("cuts").GetInt32(), result.Cuts);
				Assert.Equal(key.GetProperty("rings").GetInt32(), result.Rings);
				Assert.Equal(key.GetProperty("detail").EnumerateArray().Select(d => d.GetString()!), result.Detail);
				if (!result.Insufficient)
				{
					Assert.Equal(key.GetProperty("speedMs").GetDouble(), result.SpeedMs, 1e-9);
					Assert.Equal(key.GetProperty("dirDeg").GetDouble(), result.DirectionDeg, 1e-9);
					Assert.Equal(key.GetProperty("source").GetString(), result.Source);
					Assert.Equal(key.GetProperty("layers").GetInt32(), result.Layers);
				}
				Assert.Equal(0, differences);
			}
		}
	}
}
