using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using Anvil.Models;
using Anvil.Services;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>
	/// Radar engine V2 phase 1 (docs/radar-engine-v2-plan.md): the C# sweep reader on the radar corpus, the polar grid,
	/// the colour tables read from V1's generated file, and the mirror of V1's loop commands. The corpus numbers are an
	/// answer key from a separate Python walk of the same files (lowest cut's REF: radials, gates, gates at or over
	/// 10 dBZ, the sum of every code).
	/// </summary>
	public class RadarV2Tests
	{
		private static string Corpus(string file) => Path.Combine(RepoRoot(), "Anvil.App", "Assets", "RadarCorpus", file);

		private static string RepoRoot()
		{
			for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
			{
				if (File.Exists(Path.Combine(dir.FullName, "Anvil.slnx"))) { return dir.FullName; }
			}
			throw new InvalidOperationException("Anvil.slnx not found above the test output folder");
		}

		[Theory]
		[InlineData("KMLB_20260905_200222.V06", 1, 177101, 30661499L, 29.237)]
		[InlineData("KGRB_20260720_153535.V06", 1, 145551, 21781174L, 170.2)]
		[InlineData("KCYS_20261010_213103_p2_213328.V06", 10, 49707, 10266709L, 38.208)]
		public void ReadsTheLowestCutsReflectivity_AsTheAnswerKeyHasIt(string file, int elevation, int drawn, long sum, double firstAzimuth)
		{
			var sweep = RadarSweepReader.ReadLowestCut(File.ReadAllBytes(Corpus(file)), "REF");

			Assert.NotNull(sweep);
			Assert.Equal(elevation, sweep!.ElevationNumber);
			Assert.Equal(720, sweep.Radials);
			Assert.Equal(1832, sweep.Gates);
			Assert.Equal((2125.0, 250.0, 2.0, 66.0), (sweep.FirstGateMeters, sweep.GateSpacingMeters, sweep.Scale, sweep.Offset));
			Assert.Equal(drawn, sweep.Codes.Count(c => c >= 86));   // 86 = 10 dBZ, the lowest V1 draws
			Assert.Equal(sum, sweep.Codes.Sum(c => (long)c));
			Assert.Equal(firstAzimuth, sweep.Azimuths[0], 3);
			Assert.Equal(50.0, sweep.ValueOf(166));
			Assert.True(double.IsNaN(sweep.ValueOf(1)));
		}

		[Fact]
		public void BinningASuperResSweep_GivesEveryRadialItsOwnBin()
		{
			var sweep = RadarSweepReader.ReadLowestCut(File.ReadAllBytes(Corpus("KMLB_20260905_200222.V06")), "REF")!;

			var (grid, codes) = RadarSweepImage.Bin(sweep, 28.1, -80.65, code => (byte)code);

			Assert.Equal(720, grid.Rows);
			Assert.Equal(0.5, grid.AzimuthStep);
			Assert.Equal(0.25, grid.AzimuthOrigin, 6);
			Assert.Equal(720 * 1832, codes.Length);
			Assert.Equal(30661499L, codes.Sum(c => (long)c));   // nothing lost to two radials sharing a bin
		}

		[Fact]
		public void TheAzimuthGrid_FollowsTheRadialsSpacingAndPlace()
		{
			var superRes = Enumerable.Range(0, 720).Select(i => (float)(0.25 + i * 0.5 + (i % 3 - 1) * 0.01)).ToList();
			Assert.Equal(0.5, RadarSweepImage.AzimuthStep(superRes));
			Assert.Equal(0.25, RadarSweepImage.AzimuthOrigin(superRes, 0.5), 6);

			var legacy = Enumerable.Range(0, 360).Select(i => (float)(0.5 + i)).ToList();
			Assert.Equal(1, RadarSweepImage.AzimuthStep(legacy));
			Assert.Equal(0.5, RadarSweepImage.AzimuthOrigin(legacy, 1), 6);

			// Radials just either side of a bin's centre wrap to the same bin.
			Assert.Equal(0, RadarSweepImage.BinOf(359.9, 0, 0.5, 720));
			Assert.Equal(0, RadarSweepImage.BinOf(0.1, 0, 0.5, 720));
		}

		[Fact]
		public void TheMesh_SitsOnTheBinEdgesAndEveryEighthGate()
		{
			var grid = new RadarPolarGrid(35, -97, 720, 0.25, 1832, 2125, 250);

			var (points, image, indices) = grid.Mesh(8);

			Assert.Equal(721 * 230, points.Count);              // gates 0, 8, ... 1824, and the last edge 1832
			Assert.Equal(720 * 229 * 6, indices.Length);
			Assert.Equal((0f, 0f), image[0]);
			Assert.Equal((1f, 1f), image[^1]);
			var north = grid.PlaceAt(0, 111320);
			Assert.Equal(36, north.Latitude, 9);
			Assert.Equal(-97, north.Longitude, 9);
			var east = grid.PlaceAt(90, 111320 * Math.Cos(35 * Math.PI / 180));
			Assert.Equal(-96, east.Longitude, 9);
		}

		[Fact]
		public void ColourTables_AreReadFromV1sGeneratedFile()
		{
			var text = File.ReadAllText(Path.Combine(RepoRoot(), "Anvil.App", "Assets", "Map", "js", "radar-ramp-tables.js"));

			var (ramps, folded) = RadarRamps.Read(text);

			Assert.Equal(RadarRamps.Styles.Keys.Append("sw").OrderBy(k => k), ramps.Keys.OrderBy(k => k));
			Assert.Equal(RadarColor.FromHex("#7F00CF"), folded);
			var reflectivity = ramps["reflectivity"];
			Assert.Equal(RadarColor.FromHex("#019FF4"), RadarRamps.ColorAt(reflectivity, 10));
			Assert.Equal(RadarColor.FromHex("#FD0000"), RadarRamps.ColorAt(reflectivity, 54.9));
			Assert.Equal(RadarColor.FromHex("#04E9E7"), RadarRamps.ColorAt(reflectivity, -20));   // clamps at the bottom
			// The 254-level tables find a band by arithmetic; a band's own value lands in it (radar-ramps.js LEVEL_EPS).
			var cc = ramps["cc"];
			foreach (var band in cc.Stops)
				Assert.Equal(band.Color, RadarRamps.ColorAt(cc, band.Value));

			var palette = RadarRamps.Palette(reflectivity, 2, 66, RadarRamps.MinReflectivity);
			Assert.Equal(0, palette[0].A);
			Assert.Equal(0, palette[1].A);
			Assert.Equal(0, palette[85].A);                     // 9.5 dBZ: under the lowest drawn
			Assert.Equal(((byte)0x01, (byte)0x9F, (byte)0xF4, (byte)255), palette[86]);
		}

		[Theory]
		[InlineData("KMLB_20260905_200222.V06", "cc", 1, 305529, 62188082L, 0)]
		[InlineData("KMLB_20260905_200222.V06", "zdr", 1, 305529, 142997787L, 0)]
		[InlineData("KMLB_20260905_200222.V06", "sw", 2, 230067, 31125259L, 29766)]
		[InlineData("KCYS_20261010_213103_p2_213328.V06", "cc", 10, 135228, 27234232L, 0)]
		[InlineData("KCYS_20261010_213103_p2_213328.V06", "zdr", 10, 135228, 57373993L, 0)]
		[InlineData("KCYS_20261010_213103_p2_213328.V06", "sw", 11, 79318, 10769584L, 11349)]
		public void DualPolAndWidth_ComeFromTheirCut_AsTheAnswerKeyHasIt(string file, string id, int elevation, int reported, long sum, int folded)
		{
			var sweep = RadarProducts.Find(id)!.Read(File.ReadAllBytes(Corpus(file)));

			Assert.NotNull(sweep);
			Assert.Equal(elevation, sweep!.ElevationNumber);              // CC / ZDR: the surveillance cut; width: the Doppler cut
			Assert.Equal((720, 1192), (sweep.Radials, sweep.Gates));
			Assert.Equal(reported, sweep.Codes.Count(c => c >= 2));
			Assert.Equal(sum, sweep.Codes.Sum(c => (long)c));
			Assert.Equal(folded, sweep.Codes.Count(c => c == 1));
		}

		[Fact]
		public void EveryRawCode_GetsExactlyTheColourV1sRampGivesItsValue()
		{
			var (ramps, folded) = RadarRamps.Read(File.ReadAllText(Path.Combine(RepoRoot(), "Anvil.App", "Assets", "Map", "js", "radar-ramp-tables.js")));
			// Each product with the scale and offset its moment carries in the corpus (ZDR is 16-bit).
			var cases = new (RadarProduct Product, double Scale, double Offset, int MaxRaw)[]
			{
				(RadarProducts.Reflectivity, 2, 66, 255),
				(RadarProducts.Correlation, 300, -60.5, 255),
				(RadarProducts.DifferentialReflectivity, 32, 418, 1023),
				(RadarProducts.SpectrumWidth, 2, 129, 255),
			};
			foreach (var (product, scale, offset, maxRaw) in cases)
			{
				var ramp = ramps[product.Id];
				var table = RadarCodeTable.For(product, ramp, scale, offset, folded);
				for (var raw = 2; raw <= maxRaw; raw++)
				{
					var value = (raw - offset) / scale;
					var drawn = table.Palette[table.Encode((ushort)raw)];
					if (value < product.MinValue)
					{
						Assert.Equal(0, drawn.A);
						continue;
					}
					var c = RadarRamps.ColorAt(ramp, value);
					Assert.Equal((c.R, c.G, c.B, (byte)255), drawn);
				}
				Assert.Equal(0, table.Palette[table.Encode(0)].A);
				var foldedColour = table.Palette[table.Encode(1)];
				Assert.Equal(product.DrawsRangeFolded ? (folded.R, folded.G, folded.B, (byte)255) : default, foldedColour);
			}
		}

		[Theory]
		[InlineData("velocity", -120, 120, 0.37)]
		[InlineData("srv", -120, 120, 0.37)]
		[InlineData("kdp", -20, 20, 0.013)]
		public void DerivedValues_GetExactlyTheColourV1sRampGivesThem(string id, double from, double to, double step)
		{
			var (ramps, folded) = RadarRamps.Read(File.ReadAllText(Path.Combine(RepoRoot(), "Anvil.App", "Assets", "Map", "js", "radar-ramp-tables.js")));
			var product = RadarProducts.Find(id)!;
			var ramp = ramps[id];
			var table = RadarCodeTable.For(product, ramp, 2, 129, folded);

			// Past the raw codes' reach on both sides (a derived value can be), in odd steps so band edges are crossed.
			for (var v = from; v <= to; v += step)
			{
				var c = RadarRamps.ColorAt(ramp, v);
				Assert.Equal((c.R, c.G, c.B, (byte)255), table.Palette[table.EncodeValue(v, false)]);
			}
			var foldedColour = product.DrawsRangeFolded ? (folded.R, folded.G, folded.B, (byte)255) : default;
			Assert.Equal(foldedColour, table.Palette[table.EncodeValue(double.NaN, true)]);
			Assert.Equal(0, table.Palette[table.EncodeValue(double.NaN, false)].A);
		}

		[Fact]
		public void SpectrumWidth_IsSmooth_AndTruncatesLikeV1()
		{
			// Halfway between the 0 and 2 m/s stops: (0x20 + (0x00 - 0x20) * 0.5) | 0 and so on.
			Assert.Equal(new RadarColor(16, 56, 112), RadarRamps.ColorAt(RadarRamps.SpectrumWidth, 1));
			Assert.Equal(new RadarColor(0xff, 0x40, 0xff), RadarRamps.ColorAt(RadarRamps.SpectrumWidth, 30));
		}

		[Fact]
		public void LegacyMessage1Radials_AreRead()
		{
			// One Message 1 segment: 24-byte file header, 12-byte CTM, 16-byte message header (type 1), the data header.
			var file = new byte[24 + 2432];
			var m = 24 + 12;
			file[m + 3] = 1;
			var d = m + 16;
			BinaryPrimitives.WriteUInt16BigEndian(file.AsSpan(d + 8), (ushort)(45.0 * 32768 / 180));   // azimuth 45 deg
			BinaryPrimitives.WriteUInt16BigEndian(file.AsSpan(d + 16), 1);                              // elevation number
			BinaryPrimitives.WriteInt16BigEndian(file.AsSpan(d + 18), 0);                               // first gate, m
			BinaryPrimitives.WriteInt16BigEndian(file.AsSpan(d + 22), 1000);                            // gate spacing, m
			BinaryPrimitives.WriteUInt16BigEndian(file.AsSpan(d + 26), 3);                              // three gates
			BinaryPrimitives.WriteUInt16BigEndian(file.AsSpan(d + 36), 100);                            // reflectivity at +100
			file[d + 100] = 0;
			file[d + 101] = 86;
			file[d + 102] = 166;

			var sweep = RadarSweepReader.ReadLowestCut(file, "REF");

			Assert.NotNull(sweep);
			Assert.Equal(45, sweep!.Azimuths[0], 3);
			Assert.Equal((3, 1000.0), (sweep.Gates, sweep.GateSpacingMeters));
			Assert.Equal(new ushort[] { 0, 86, 166 }, sweep.Codes);
			Assert.Equal(50, sweep.ValueOf(166));
		}

		[Theory]
		[InlineData(2, 99, -15.0)]   // 0.5 m/s resolution: code / 2 - 64.5
		[InlineData(4, 99, -30.0)]   // 1 m/s resolution: code - 129
		public void LegacyVelocity_UsesTheOrpgOffset129_NotV1s127(ushort resolution, byte code, double metresPerSecond)
		{
			var file = new byte[24 + 2432];
			var m = 24 + 12;
			file[m + 3] = 1;
			var d = m + 16;
			BinaryPrimitives.WriteUInt16BigEndian(file.AsSpan(d + 16), 1);              // elevation number
			BinaryPrimitives.WriteInt16BigEndian(file.AsSpan(d + 24), 250);             // Doppler gate spacing, m
			BinaryPrimitives.WriteUInt16BigEndian(file.AsSpan(d + 28), 1);              // one Doppler gate
			BinaryPrimitives.WriteUInt16BigEndian(file.AsSpan(d + 38), 100);            // velocity at +100
			BinaryPrimitives.WriteUInt16BigEndian(file.AsSpan(d + 42), resolution);
			file[d + 100] = code;

			var sweep = RadarSweepReader.ReadLowestCut(file, "VEL");

			Assert.Equal(metresPerSecond, sweep!.ValueOf(sweep.Codes[0]));
		}

		[Fact]
		public void TheMirror_FollowsV1sLoopCommands()
		{
			var radar = new MapRadarMirror();

			radar.BeginLoop(35, -97);
			radar.AddFrame("https://radarlevel2/a.V06", 0);
			radar.AddFrame("https://radarlevel2/c.V06", 2);
			radar.ShowFrame(2);
			Assert.Equal(new string?[] { "https://radarlevel2/a.V06", null, "https://radarlevel2/c.V06" }, radar.Frames);
			Assert.Equal("https://radarlevel2/c.V06", radar.ShownUrl);

			// A reload slides the loop one on: c moves to 1 (and stays shown), a held frame at 0 is renamed.
			radar.Remap(3, """[[2,1],[0,0,"https://radarlevel2/a2.V06"]]""");
			Assert.Equal(new string?[] { "https://radarlevel2/a2.V06", "https://radarlevel2/c.V06", null }, radar.Frames);
			Assert.Equal(1, radar.ShownIndex);

			radar.SetProduct(1, "velocity");
			Assert.Equal("velocity", radar.PaneProducts[1]);

			// The storm motion: known once reported, none when insufficient, forgotten by a new loop.
			Assert.Null(radar.StormMotion);
			radar.SetStormMotion(12, 240, insufficient: false);
			Assert.Equal((12.0, 240.0), radar.StormMotion);
			radar.SetStormMotion(0, 0, insufficient: true);
			Assert.Null(radar.StormMotion);
			radar.SetStormMotion(12, 240, insufficient: false);
			radar.BeginLoop(35, -97);
			Assert.Null(radar.StormMotion);

			// The tilts V1 asks the local storm motion from: kept until a new loop.
			Assert.Empty(radar.StormMotionTilts);
			radar.ComputeStormMotion(["https://radarlevel2/a.V06", "https://radarlevel2/a_e018.V06"]);
			Assert.Equal(2, radar.StormMotionTilts.Count);
			radar.BeginLoop(35, -97);
			Assert.Empty(radar.StormMotionTilts);

			var loop = radar.Loop;
			radar.Clear();
			Assert.Empty(radar.Frames);
			Assert.Null(radar.ShownUrl);
			Assert.Equal(loop + 1, radar.Loop);
		}
	}
}
