using System;
using System.Linq;
using System.Text.Json;
using Anvil.Models;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>
	/// What the native map draws for a storm-cell scan (a port of storm-cells.js scanGeojson) and the cell's card.
	/// </summary>
	public class StormCellMapTests
	{
		private static readonly DateTimeOffset T0 = new(2024, 5, 6, 22, 0, 0, TimeSpan.Zero);

		private static StormCell Cell(string id, double lat, double lon, string tvs = "", int meso = 0, int posh = 0, int poh = 0,
			double size = 0, int dir = 0, int kt = 0) =>
			new(id, lat, lon, tvs, meso, posh, poh, size, 30, 63, 22.4, 45, dir, kt);

		[Fact]
		public void AMovingCellGetsItsPastTrackForecastTicksArrowheadAndItself()
		{
			var scans = new[]
			{
				new StormCellScan(T0, [Cell("H1", 35.00, -97.60)]),
				new StormCellScan(T0.AddMinutes(5), [Cell("H1", 35.02, -97.55, tvs: "TVS", meso: 7, posh: 70, poh: 80, size: 1.5, dir: 240, kt: 30)]),
			};

			using var json = JsonDocument.Parse(StormCellMap.ScanGeoJson(scans, 1));
			var kinds = json.RootElement.GetProperty("features").EnumerateArray()
				.Select(f => f.GetProperty("properties").GetProperty("k").GetString()).ToList();

			Assert.Equal(1, kinds.Count(k => k == "past"));
			Assert.Equal(1, kinds.Count(k => k == "fcst"));
			Assert.Equal(3, kinds.Count(k => k == "fcsttick"));   // +15, +30, +45
			Assert.Equal(1, kinds.Count(k => k == "fcsthead"));   // +60
			var cell = json.RootElement.GetProperty("features").EnumerateArray().Single(f => f.GetProperty("properties").GetProperty("k").GetString() == "cell");
			Assert.Equal("H1", cell.GetProperty("properties").GetProperty("id").GetString());
			Assert.Equal("TVS", cell.GetProperty("properties").GetProperty("tvs").GetString());
			Assert.Equal(70, cell.GetProperty("properties").GetProperty("posh").GetInt32());
		}

		[Fact]
		public void ANewCellHasNoTrack_AndNoScanIsAnEmptyCollection()
		{
			var scans = new[] { new StormCellScan(T0, [Cell("A1", 35, -97)]) };

			using var json = JsonDocument.Parse(StormCellMap.ScanGeoJson(scans, 0));
			Assert.Equal(new[] { "cell" }, json.RootElement.GetProperty("features").EnumerateArray()
				.Select(f => f.GetProperty("properties").GetProperty("k").GetString()));
			using var none = JsonDocument.Parse(StormCellMap.ScanGeoJson(scans, -1));
			Assert.Equal(0, none.RootElement.GetProperty("features").GetArrayLength());
		}

		[Fact]
		public void BearingsAreClockwiseFromNorth()
		{
			Assert.Equal(0, StormCellMap.MercatorBearing((35, -97), (36, -97)), 6);
			Assert.Equal(90, StormCellMap.MercatorBearing((35, -97), (35, -96)), 6);
			Assert.Equal(-90, StormCellMap.MercatorBearing((35, -97), (35, -98)), 6);
		}

		[Fact]
		public void TheCardNamesTheCellsWorstSignal_WithLabelledRows()
		{
			var cell = Cell("H1", 35, -97, tvs: "ETVS", meso: 7, posh: 70, poh: 80, size: 1.5, dir: 240, kt: 30);

			var popup = StormCellMap.Popup(cell, T0, "KTLX");

			Assert.Equal("Cell H1 · Elevated TVS", popup.Title);
			Assert.Equal(StormCellMap.TvsRed, popup.ChipColor);
			Assert.True(popup.ChipIsRound);
			Assert.Equal(new[] { "Rotation", "Hail", "Core", "Motion" }, popup.Facts.Select(f => f.Label));
			Assert.Equal("Mesocyclone · rank 7", popup.Facts[0].Text);
			Assert.StartsWith("70% severe · 80% any · ", popup.Facts[1].Text);
			Assert.Contains("from 240°", popup.Facts[3].Text);
			Assert.EndsWith("KTLX · NWS storm algorithms via IEM", popup.Source);
		}

		[Fact]
		public void AQuietNewCellSaysItHasNoMotionYet_AndIsWhite()
		{
			var popup = StormCellMap.Popup(Cell("B2", 35, -97), T0, "KTLX");

			Assert.Equal(StormCellMap.TrackWhite, popup.ChipColor);
			Assert.EndsWith("new cell, no motion yet", Assert.Single(popup.Facts, f => f.Label == "Motion").Text);
		}
	}
}
