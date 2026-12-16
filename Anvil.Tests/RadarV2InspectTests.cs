using System;
using System.Linq;
using Anvil.Models;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>RADAR ENGINE V2, Inspect (cutover phase 4): the value under the pointer and the readout's text.</summary>
	public class RadarV2InspectTests
	{
		private const double Lat = 35.33, Lon = -97.28;

		// A one-degree sweep: 360 radials at 0.5, 1.5, ... (origin 0.5), 100 gates of 250 m from 2 km. Each gate's code is
		// made from its radial and gate so every cell reads differently; Scale 2, Offset 66 (reflectivity's).
		private static RadarSweep Sweep(Func<int, int, ushort> code, double nyquist = 26.0)
		{
			const int radials = 360, gates = 100;
			var codes = new ushort[radials * gates];
			for (var r = 0; r < radials; r++)
				for (var g = 0; g < gates; g++)
					codes[r * gates + g] = code(r, g);
			var azimuths = Enumerable.Range(0, radials).Select(r => r + 0.5f).ToArray();
			return new RadarSweep("REF", 1, gates, 2000, 250, 2, 66, azimuths, azimuths.Select(_ => 0.5f).ToArray(),
				azimuths.Select(_ => true).ToArray(), azimuths.Select(_ => nyquist).ToArray(),
				azimuths.Select(_ => 230.0).ToArray(), codes);
		}

		[Theory]
		[InlineData(0.6, 2100)]
		[InlineData(90.4, 12345)]
		[InlineData(181.0, 24990)]
		[InlineData(359.9, 7010)]
		public void CellAt_FindsTheCellPlaceAtPutAPlaceIn(double azimuth, double range)
		{
			var grid = new RadarPolarGrid(Lat, Lon, 0.5, 360, 0.5, 100, 2000, 250);
			var (lon, lat) = grid.PlaceAt(azimuth, range);
			var cell = grid.CellAt(lon, lat);
			Assert.NotNull(cell);
			Assert.Equal(RadarSweepImage.BinOf(azimuth, 0.5, 1, 360), cell!.Value.Row);
			Assert.Equal((int)Math.Floor((range - 2000) / 250), cell.Value.Gate);
		}

		[Fact]
		public void CellAt_IsNullInsideTheFirstGateAndPastTheLast()
		{
			var grid = new RadarPolarGrid(Lat, Lon, 0.5, 360, 0.5, 100, 2000, 250);
			var near = grid.PlaceAt(45, 1500);
			var far = grid.PlaceAt(45, 2000 + 100 * 250 + 10);
			Assert.Null(grid.CellAt(near.Longitude, near.Latitude));
			Assert.Null(grid.CellAt(far.Longitude, far.Latitude));
		}

		[Fact]
		public void Build_ReadsTheGatesValueAtAPlace()
		{
			// Code = 100 + gate on radial 40 (azimuth 40.5), 0 (below threshold) elsewhere.
			var sweep = Sweep((r, g) => (ushort)(r == 40 ? 100 + g : 0));
			var grid = RadarInspectGrid.Build(sweep, Lat, Lon, i => sweep.ValueOf(sweep.Codes[i]), 10);
			var (lon, lat) = grid.Grid.PlaceAt(40.5, 2000 + 37 * 250 + 100);
			Assert.Equal((100 + 37 - 66) / 2.0, grid.ValueAt(lon, lat)); // 35.5 dBZ
			var (lon2, lat2) = grid.Grid.PlaceAt(10.5, 2000 + 37 * 250 + 100);
			Assert.Null(grid.ValueAt(lon2, lat2)); // code 0: no value
		}

		[Fact]
		public void Build_KeepsValuesToItsScale()
		{
			var sweep = Sweep((_, _) => 2);
			var grid = RadarInspectGrid.Build(sweep, Lat, Lon, _ => 0.97349, 1000);
			var (lon, lat) = grid.Grid.PlaceAt(200.5, 9000);
			Assert.Equal(0.973, grid.ValueAt(lon, lat)!.Value, 6);
		}

		[Fact]
		public void MedianNyquist_IsTheMiddleRadialsToATenth()
		{
			Assert.Equal(26.1, RadarInspectGrid.MedianNyquist(Sweep((_, _) => 0, 26.07)));
			Assert.Null(RadarInspectGrid.MedianNyquist(Sweep((_, _) => 0, double.NaN)));
		}

		[Theory]
		[InlineData(-28.6, 26.0, "raw 23 · Nyq 26 · -1 fold")]
		[InlineData(5.4, 26.0, "raw 5 · Nyq 26 · no fold")]
		[InlineData(110.0, 26.0, "raw 6 · Nyq 26 · +2 folds")]
		public void Fold_SaysWhatTheRadarMeasured(double dealiased, double nyquist, string expected)
		{
			Assert.Equal(expected, RadarInspect.Fold(dealiased, nyquist));
		}

		[Fact]
		public void Fold_IsNullWithoutANyquist()
		{
			Assert.Null(RadarInspect.Fold(12, null));
		}

		[Fact]
		public void Main_WritesSpeedsInTheChosenUnitWithMetresPerSecond()
		{
			var mph = UnitSet.Default with { Speed = "mph" };
			var ms = UnitSet.Default with { Speed = "ms" };
			Assert.Equal("-64 mph (-28.6 m/s)", RadarInspect.Main("velocity", -28.6, "m/s", mph));
			Assert.Equal("5.4 m/s", RadarInspect.Main("velocity", 5.4, "m/s", ms));
		}

		[Fact]
		public void Main_WritesOtherProductsToTheirDigits()
		{
			Assert.Equal("47.5 dBZ", RadarInspect.Main("reflectivity", 47.5, "dBZ", UnitSet.Default));
			Assert.Equal("0.97", RadarInspect.Main("cc", 0.973, "ρHV", UnitSet.Default));
			Assert.Equal("1.25 dB", RadarInspect.Main("zdr", 1.25, "dB", UnitSet.Default));
		}
	}
}
