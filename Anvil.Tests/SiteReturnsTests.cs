using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Anvil.Models;
using Anvil.Services;
using Anvil.ViewModels;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>The marks that say what each radar site is seeing: the file reader, the rules, the fetch and the keys.</summary>
	public class SiteReturnsTests
	{
		private const string Seattle = "ATX_HHC_2026_12_17_20_55_36";
		private const string Charleston = "RLX_HHC_2026_12_17_21_04_46";
		private const string OklahomaCity = "TLX_HHC_2026_12_17_20_59_52";
		private const string Davenport = "DVN_HHC_2026_09_20_04_06_24";

		private static byte[] File_(string key) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", key + ".bin"));

		// Real files. The areas are those of an independent reader (a Python script), in square kilometres.
		[Theory]
		[InlineData(OklahomaCity, 614, 0)]
		[InlineData(Seattle, 5311, 46330)]
		[InlineData(Charleston, 574, 27689)]
		public void ARealFile_GivesTheAreaOfItsClasses(string key, double biological, double precipitation)
		{
			var areas = HydrometeorProductReader.Read(File_(key))!.Value;
			Assert.Equal(biological, areas.Biological, 2.0);
			Assert.Equal(precipitation, areas.Precipitation, 5.0);
		}

		// Seattle, 9 C: nine tenths "dry snow" by area, most of it high up, and rain at 21 stations.
		// Charleston, WV, 1 C: snow at 17 stations.
		[Theory]
		[InlineData(OklahomaCity, SiteReturnsKind.None, false)]
		[InlineData(Seattle, SiteReturnsKind.Rain, true)]
		[InlineData(Charleston, SiteReturnsKind.Snow, true)]
		[InlineData(Davenport, SiteReturnsKind.Hail, true)]
		public void ARealFile_GetsTheMarkTheGroundAgreesWith(string key, SiteReturnsKind kind, bool isALot) =>
			Assert.Equal(new SiteReturns(kind, isALot), SiteReturnsRules.Classify(HydrometeorProductReader.Read(File_(key))!.Value));

		[Fact]
		public void ADamagedFile_IsNoAnswerInsteadOfAnError()
		{
			var file = File_(Seattle);
			Assert.Null(HydrometeorProductReader.Read([]));
			Assert.Null(HydrometeorProductReader.Read(file[..100]));
			Assert.Null(HydrometeorProductReader.Read(file[..4000]));
			Assert.Null(HydrometeorProductReader.Read(File_("TLX_NVW_2020_03_31_00_02_54"))); // another product
			for (var i = 160; i < file.Length; i += 997)
			{
				var bad = (byte[])file.Clone();
				bad[i] ^= 0x55;
				Assert.Null(HydrometeorProductReader.Read(bad));
			}
		}

		[Fact]
		public void WeatherWinsOverBirds_AndAQuietDaysClutterIsNothing()
		{
			SiteReturns Of(double bio, double precip, double frozen = 0, double liquid = 0, double hail = 0) =>
				SiteReturnsRules.Classify(new HydrometeorAreas(bio, precip, frozen, liquid, hail));

			Assert.Equal(new SiteReturns(SiteReturnsKind.None), Of(4_000, 100));
			Assert.Equal(new SiteReturns(SiteReturnsKind.Biological), Of(15_000, 100));
			Assert.Equal(new SiteReturns(SiteReturnsKind.Biological, true), Of(60_000, 100));
			Assert.Equal(new SiteReturns(SiteReturnsKind.Rain), Of(60_000, 600, 0, 600));
			Assert.Equal(new SiteReturns(SiteReturnsKind.Snow), Of(0, 2_000, 930, 70));
			Assert.Equal(new SiteReturns(SiteReturnsKind.Rain), Of(0, 2_000, 880, 120));
			Assert.Equal(new SiteReturns(SiteReturnsKind.Rain), Of(0, 2_000));             // all of it high up
			Assert.Equal(new SiteReturns(SiteReturnsKind.Hail), Of(0, 2_000, 0, 2_000, 30));
		}

		// A bucket of these keys, answering the two questions the service asks.
		private sealed class Bucket(params string[] keys) : HttpMessageHandler
		{
			public List<string> Keys { get; } = [.. keys];
			public int Downloads;
			public bool IsDown;

			protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
			{
				if (IsDown) throw new HttpRequestException("down");
				var query = request.RequestUri!.Query;
				if (query.Length == 0)
				{
					Interlocked.Increment(ref Downloads);
					var key = request.RequestUri.AbsolutePath.Trim('/');
					// Later keys of the tests' own making hold Charleston's snow.
					var name = File.Exists(Path.Combine(AppContext.BaseDirectory, "Fixtures", key + ".bin")) ? key : Charleston;
					return Task.FromResult(new HttpResponseMessage { Content = new ByteArrayContent(File_(name)) });
				}
				var parts = query.TrimStart('?').Split('&').Select(p => p.Split('=')).ToDictionary(p => p[0], p => p[1]);
				var found = Keys.Where(k => k.StartsWith(parts["prefix"], StringComparison.Ordinal)
					&& string.CompareOrdinal(k, parts["start-after"]) > 0).Order(StringComparer.Ordinal);
				return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
				{
					Content = new StringContent("<ListBucketResult xmlns=\"http://s3.amazonaws.com/doc/2006-03-01/\">"
						+ string.Concat(found.Select(k => $"<Contents><Key>{k}</Key></Contents>")) + "</ListBucketResult>"),
				});
			}
		}

		[Fact]
		public async Task TheNewestFileIsReadOnce_AndGoesOutOfDate()
		{
			var bucket = new Bucket("ATX_HHC_2026_12_17_20_48_00", Seattle);
			var now = new DateTime(2026, 12, 17, 21, 8, 0, DateTimeKind.Utc);
			var service = new SiteReturnsService(bucket, () => now);
			string[] sites = ["KATX", "KLIX"];

			var first = await service.GetAsync(sites, default);
			Assert.Equal(new SiteReturns(SiteReturnsKind.Rain, true), first["KATX"]);
			Assert.Equal(SiteReturnsKind.NoData, first["KLIX"].Kind);
			Assert.Equal(1, bucket.Downloads);

			await service.GetAsync(sites, default);
			Assert.Equal(1, bucket.Downloads); // nothing new

			bucket.IsDown = true;
			now = now.AddMinutes(10);
			Assert.Equal(SiteReturnsKind.Rain, (await service.GetAsync(sites, default))["KATX"].Kind); // still recent enough
			now = now.AddMinutes(15);
			Assert.Equal(SiteReturnsKind.NoData, (await service.GetAsync(sites, default))["KATX"].Kind);

			bucket.IsDown = false;
			bucket.Keys.Add("ATX_HHC_2026_12_17_21_25_00");
			Assert.Equal(SiteReturnsKind.Snow, (await service.GetAsync(sites, default))["KATX"].Kind);
			Assert.Equal(2, bucket.Downloads);
		}

		private static T N<T>() where T : class => TemporalPanePersistenceTests.Null<T>.Create();

		[Fact]
		public async Task TheSwitchAndTheMode_DecideWhetherAnythingIsDownloaded()
		{
			var looks = 0;
			var pushed = new List<object?>();
			var service = TemporalPanePersistenceTests.Null<ISiteReturnsService>.Create(new()
			{
				["GetAsync"] = _ =>
				{
					looks++;
					return Task.FromResult<IReadOnlyDictionary<string, SiteReturns>>(new Dictionary<string, SiteReturns>());
				},
			});
			var map = TemporalPanePersistenceTests.Null<IMapService>.Create(new()
			{
				["SetRadarSiteReturnsAsync"] = a => { pushed.Add(a![0]); return Task.CompletedTask; },
			});
			var settings = new AppSettings { ShowSiteReturns = false };
			var dir = Path.Combine(Path.GetTempPath(), "AnvilReturnsTests", Guid.NewGuid().ToString("N"));
			var vm = new MapViewModel(map, N<IStyleProvider>(), N<IThemeService>(), N<IRegionProvider>(),
				N<ISpcOutlookService>(), N<ISpcWatchService>(), N<IWarningService>(), N<IStormReportService>(),
				N<IDamageSurveyService>(), N<IStormCellService>(), N<IPastAlertService>(), N<IMesoDiscussionService>(), N<ITropicalService>(),
				N<IRadarSiteProvider>(), N<ILevel2RadarService>(), N<ILocationService>(),
				N<IPlaceSearchService>(), N<ISavedEventLibrary>(), N<IDispatcher>(),
				TemporalPanePersistenceTests.Null<ISettingsService>.Create(new() { ["get_Settings"] = _ => settings }),
				NullLoggerFactory.Instance, new SiteUsageStore(NullLogger<SiteUsageStore>.Instance, dir),
				N<IRadarNwsStatusService>(), N<IRadarUptimeService>(), N<IRadarMessageHistoryService>(),
				N<IRadarScanPatternService>(), new NonStandardVcpLog(NullLogger<NonStandardVcpLog>.Instance, dir), null,
				siteReturnsService: service);
			var returns = vm.SiteReturns;
			try
			{
				returns.IsModeActive = true;
				returns.OnMapsReady();
				await Task.Delay(100);
				Assert.Equal(0, looks); // switched off
				Assert.DoesNotContain(returns.Status, vm.NowCastActivity.Feeds);

				returns.IsShown = true;
				await Until(() => pushed.Count == 1);
				Assert.Equal(1, looks);
				Assert.NotNull(pushed[0]);
				Assert.Contains(returns.Status, vm.NowCastActivity.Feeds);

				returns.IsModeActive = false; // out of NowCast: the marks come off
				Assert.Null(pushed[^1]);
				returns.IsModeActive = true;
				await Until(() => looks == 2);

				returns.IsShown = false;
				Assert.Null(pushed[^1]);
				Assert.False(settings.ShowSiteReturns);
				await Task.Delay(100);
				Assert.Equal(2, looks);
			}
			finally { vm.Shutdown(); }
		}

		private static async Task Until(Func<bool> isSo)
		{
			for (var i = 0; i < 100 && !isSo(); i++) await Task.Delay(20);
			Assert.True(isSo());
		}

		[Fact]
		public void OnlyNexradKeysAreMarked_AndNotWhileOffline()
		{
			var mirror = new MapMarkersMirror();
			mirror.ShowSites("""
				[{"id":"KTLX","name":"Oklahoma City","lng":-97.28,"lat":35.33,"research":false,"tdwr":false},
				 {"id":"KLIX","name":"New Orleans","lng":-89.83,"lat":30.34,"research":false,"tdwr":false},
				 {"id":"TOKC","name":"Oklahoma City TDWR","lng":-97.51,"lat":35.28,"research":false,"tdwr":true}]
				""");
			RadarSiteKey Key(string id) => mirror.Keys.Single(k => k.Id == id);
			Assert.Null(Key("KTLX").Mark);

			mirror.SetReturns(new Dictionary<string, SiteReturns> { ["KTLX"] = new(SiteReturnsKind.Rain, true) });
			Assert.Equal(new SiteReturns(SiteReturnsKind.Rain, true), Key("KTLX").Mark);
			Assert.True(Key("KTLX").IsRainMarked && Key("KTLX").HasBadge);
			Assert.Equal(SiteReturnsKind.NoData, Key("KLIX").Mark!.Value.Kind);
			Assert.False(Key("KLIX").HasBadge);
			Assert.Null(Key("TOKC").Mark);

			var raised = new List<string?>();
			Key("KTLX").PropertyChanged += (_, e) => raised.Add(e.PropertyName);
			mirror.SetOneStatus("KTLX", "offline");
			Assert.Null(Key("KTLX").Mark);
			Assert.Contains(nameof(RadarSiteKey.Mark), raised); // the map redraws on this
			mirror.SetOneStatus("KTLX", "online");
			Assert.True(Key("KTLX").IsRainMarked);

			mirror.SetReturns(null);
			Assert.All(mirror.Keys, k => Assert.Null(k.Mark));
		}
	}
}
