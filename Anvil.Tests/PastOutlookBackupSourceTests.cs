using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Anvil.Models;
using Anvil.Services;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>
	/// An earlier outlook issuance when IEM's archive is down: it comes from SPC's own archive (docs/bugs.md S49).
	/// No network: <see cref="SpcOutlookService.ArchiveFetch"/> is replaced. The valid days are ones no real outlook
	/// has, so the cache files written (and removed again) are never the app's.
	/// </summary>
	public sealed class PastOutlookBackupSourceTests : IDisposable
	{
		private const string Iem = "https://mesonet.agron.iastate.edu/";
		private static readonly DateOnly Valid = new(1901, 12, 22);

		private readonly SpcOutlookService _service = new() { IemPatience = TimeSpan.FromMilliseconds(50) };
		private readonly List<string> _asked = new();

		public void Dispose()
		{
			foreach (var file in Directory.EnumerateFiles(_service.CacheDirectory, $"past-{Valid:yyyyMMdd}-*")) { File.Delete(file); }
		}

		private static string SpcFile(int dn, string label) =>
			"{\"type\":\"FeatureCollection\",\"features\":[{\"type\":\"Feature\",\"geometry\":{\"type\":\"GeometryCollection\",\"geometries\":[]}," +
			$"\"properties\":{{\"DN\":{dn},\"LABEL\":\"{label}\",\"ISSUE_ISO\":\"1901-12-21T06:32:00+00:00\"," +
			"\"VALID_ISO\":\"1901-12-22T12:00:00+00:00\",\"EXPIRE_ISO\":\"1901-12-23T12:00:00+00:00\",\"fill\":\"#66A366\",\"stroke\":\"#005500\"}}]}";

		private const string IemFile =
			"{\"type\":\"FeatureCollection\",\"features\":[{\"type\":\"Feature\",\"geometry\":{\"type\":\"Polygon\",\"coordinates\":[]}," +
			"\"properties\":{\"category\":\"CATEGORICAL\",\"threshold\":\"MRGL\"}}]}";

		// SPC's archive as it was on 2026-12-21: the morning Day 2 stamped 0700 (the 0600 name is a 404), quiet for tornadoes.
		private static string? SpcArchive(string url) =>
			!url.Contains("day2otlk_19011221_0700_") ? null
			: url.EndsWith("_cat.lyr.geojson") ? SpcFile(3, "MRGL")
			: url.EndsWith("_torn.lyr.geojson") ? SpcFile(0, "Less Than 2% All Areas")
			: SpcFile(5, "0.05");

		private void Answer(Func<CancellationToken, Task<string?>> iem, Func<string, string?> spc) =>
			_service.ArchiveFetch = (url, ct) =>
			{
				lock (_asked) { _asked.Add(url); }
				return url.StartsWith(Iem) ? iem(ct) : Task.FromResult(spc(url));
			};

		private static async Task<string?> Never(CancellationToken ct) { await Task.Delay(Timeout.Infinite, ct); return null; }

		private void AssertCameFromSpc(PastOutlookResult result)
		{
			Assert.Null(result.Error);
			Assert.Equal(new[] { SpcOutlookType.Categorical, SpcOutlookType.Wind, SpcOutlookType.Hail }, result.AvailableTypes);
			Assert.Equal(new DateTimeOffset(1901, 12, 21, 6, 32, 0, TimeSpan.Zero), result.Times!.Issued);
			var file = Path.Combine(_service.CacheDirectory, SpcOutlookService.PastCacheName(Valid, 2, 7, SpcOutlookType.Categorical));
			Assert.Equal(SpcFile(3, "MRGL"), File.ReadAllText(file));
		}

		[Fact]
		public async Task IemNotAnswering_ComesFromSpc()
		{
			Answer(Never, SpcArchive);
			AssertCameFromSpc(await _service.EnsurePastOutlookAsync(Valid, 2, 7));
		}

		// Today's 07Z stepped back to in the afternoon, against an old PastCast event.
		[Fact]
		public void RecentIssuance_AsksSpcAtOnce_AnOldOneGivesIemTime()
		{
			var now = new DateTimeOffset(2026, 12, 21, 21, 40, 0, TimeSpan.Zero);
			Assert.True(SpcOutlookService.AsksSpcAtOnce(new DateOnly(2026, 12, 22), 2, 7, now));
			Assert.False(SpcOutlookService.AsksSpcAtOnce(new DateOnly(2024, 5, 6), 1, 20, now));
		}

		[Fact]
		public async Task IemFailing_ComesFromSpc()
		{
			Answer(_ => Task.FromException<string?>(new HttpRequestException("503")), SpcArchive);
			AssertCameFromSpc(await _service.EnsurePastOutlookAsync(Valid, 2, 7));
		}

		[Fact]
		public async Task IemAnswering_SpcIsNotAsked()
		{
			_service.IemPatience = TimeSpan.FromSeconds(30);
			Answer(_ => Task.FromResult<string?>(IemFile), SpcArchive);
			var result = await _service.EnsurePastOutlookAsync(Valid, 2, 7);
			Assert.True(result.Found);
			Assert.All(_asked, url => Assert.StartsWith(Iem, url));
		}

		// An old event: SPC has no GeoJSON for it, so a slow IEM is still waited for.
		[Fact]
		public async Task IemSlow_AndSpcHasNone_IemIsStillUsed()
		{
			Answer(async ct => { await Task.Delay(300, ct); return IemFile; }, _ => null);
			var result = await _service.EnsurePastOutlookAsync(Valid, 2, 7);
			Assert.True(result.Found);
			Assert.Contains(SpcOutlookType.Categorical, result.AvailableTypes);
		}

		[Fact]
		public async Task BothDown_IsAnError_NotAnException()
		{
			Answer(_ => Task.FromException<string?>(new TaskCanceledException("HttpClient.Timeout")), _ => null);
			var result = await _service.EnsurePastOutlookAsync(Valid, 2, 7);
			Assert.False(result.Found);
			Assert.Equal("IEM's archive isn't answering.", result.Error);
		}

		[Fact]
		public async Task FirePick_NeverAsksSpc()
		{
			Answer(_ => Task.FromException<string?>(new HttpRequestException("down")), SpcArchive);
			var result = await _service.EnsurePastOutlookAsync(Valid, 2, 7, fireWanted: true);
			Assert.NotNull(result.Error);
			Assert.All(_asked, url => Assert.StartsWith(Iem, url));
		}

		[Fact]
		public async Task CallerCancelling_StillThrows()
		{
			Answer(Never, SpcArchive);
			using var cts = new CancellationTokenSource();
			_service.IemPatience = TimeSpan.FromSeconds(30);
			var pending = _service.EnsurePastOutlookAsync(Valid, 2, 7, cancellationToken: cts.Token);
			cts.Cancel();
			await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
		}
	}
}
