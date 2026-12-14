using System;
using Anvil.Models;
using Anvil.Services;
using Anvil.ViewModels;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>
	/// The one site-freshness rule (<see cref="RadarSiteStatus"/>) and the row's two labels. The labels are the
	/// regression: the NETWORK used to read "Operational" beside an Offline dot, a site read "Online" before
	/// anything had checked it, and PastCast's replay-day availability borrowed the live words.
	/// </summary>
	public class RadarSiteStatusTests
	{
		private static readonly DateTimeOffset Now = new(2026, 9, 15, 18, 44, 0, TimeSpan.Zero);

		[Fact]
		public void Fresh_AtTheThreshold() =>
			Assert.True(RadarSiteStatus.IsFresh(Now - RadarSiteStatus.Staleness, Now));

		[Fact]
		public void Stale_JustPastTheThreshold() =>
			Assert.False(RadarSiteStatus.IsFresh(Now - RadarSiteStatus.Staleness - TimeSpan.FromSeconds(1), Now));

		// The real case that raised this: KDFX's newest archive volume was 07:37Z at 18:44Z.
		[Fact]
		public void Kdfx_ElevenHoursStale_IsNotFresh() =>
			Assert.False(RadarSiteStatus.IsFresh(new DateTimeOffset(2026, 9, 15, 7, 37, 28, TimeSpan.Zero), Now));

		[Fact]
		public void Row_StartsUnknown_NotOnline_NotOffline()
		{
			var row = new RadarSiteRow(new RadarSite("KBUF", "Buffalo", 42.95, -78.74));
			Assert.Equal(SiteAvailability.Unknown, row.Availability);
			Assert.False(row.IsOffline);
			Assert.Equal("Checking…", row.StatusLabel);
		}

		[Theory]
		[InlineData(SiteAvailability.Online, false, "Online")]
		[InlineData(SiteAvailability.Delayed, false, "Delayed")]
		[InlineData(SiteAvailability.Offline, false, "Offline")]
		[InlineData(SiteAvailability.Online, true, "Data for this timeframe")]
		[InlineData(SiteAvailability.Offline, true, "No data for this timeframe")]
		[InlineData(SiteAvailability.Unknown, true, "Not checked")]
		public void Row_StatusLabel_NamesItsScope(SiteAvailability availability, bool replayDay, string expected)
		{
			var row = new RadarSiteRow(new RadarSite("KDFX", "Laughlin AFB", 29.273, -100.28));
			row.SetAvailability(availability, replayDay);
			Assert.Equal(expected, row.StatusLabel);
			Assert.Equal(availability == SiteAvailability.Offline, row.IsOffline);
		}

		// -- The LIVE rule and the combination (bugs.md U16) ----------------------------------------

		[Theory]
		[InlineData(0.3, 1, SiteAvailability.Online)]
		[InlineData(3.9, 0, SiteAvailability.Online)]
		[InlineData(4.0, 0, SiteAvailability.Delayed)]
		[InlineData(7.9, 0, SiteAvailability.Delayed)]
		[InlineData(8.0, 1, SiteAvailability.Delayed)]  // one stale poll alone stays Delayed
		[InlineData(34, 1, SiteAvailability.Delayed)]
		[InlineData(8.0, 2, SiteAvailability.Offline)]  // the second in a row is Offline
		[InlineData(34, 2, SiteAvailability.Offline)]
		public void GradeLive_Limits(double minutes, int staleStreak, SiteAvailability expected) =>
			Assert.Equal(expected, RadarSiteStatus.GradeLive(TimeSpan.FromMinutes(minutes), staleStreak));

		[Theory]
		[InlineData(null, null, SiteAvailability.Unknown)]
		[InlineData(SiteAvailability.Online, null, SiteAvailability.Online)]   // live alone (no archive pass yet)
		[InlineData(null, true, SiteAvailability.Online)]                      // archive alone (live not trusted)
		[InlineData(null, false, SiteAvailability.Offline)]
		[InlineData(SiteAvailability.Online, false, SiteAvailability.Offline)] // data not reaching our bucket
		[InlineData(SiteAvailability.Offline, true, SiteAvailability.Offline)] // KTBW: archive 29 min "fresh", live 34 min
		[InlineData(SiteAvailability.Delayed, true, SiteAvailability.Delayed)]
		public void Combine_OfflineIfEitherSaysSo(SiteAvailability? live, bool? archiveFresh, SiteAvailability expected) =>
			Assert.Equal(expected, RadarSiteStatus.Combine(live, archiveFresh));

		// -- The grader: evidence kept, the stall guard ---------------------------------------------

		private static readonly DateTimeOffset Server = new(2026, 12, 14, 14, 22, 0, TimeSpan.Zero);

		// Twenty healthy sites (20 s old) plus any extra ids at the given ages in minutes.
		private static RadarNwsLatency Poll(DateTimeOffset server, params (string Id, double Minutes)[] extra)
		{
			var times = new System.Collections.Generic.Dictionary<string, DateTimeOffset?>(StringComparer.OrdinalIgnoreCase);
			for (var i = 0; i < 20; i++) times[$"K{i:000}"] = server.AddSeconds(-20);
			foreach (var (id, minutes) in extra) times[id] = server.AddMinutes(-minutes);
			return new RadarNwsLatency(times, server);
		}

		[Fact]
		public void Grader_Ktbw_GoesDelayedThenOffline()
		{
			var g = new RadarSiteStatusGrader();
			Assert.True(g.NoteLive(Poll(Server, ("KTBW", 1))));
			Assert.Equal(SiteAvailability.Online, g.Grade("KTBW"));

			Assert.True(g.NoteLive(Poll(Server.AddMinutes(4), ("KTBW", 5))));
			Assert.Equal(SiteAvailability.Delayed, g.Grade("KTBW"));

			Assert.True(g.NoteLive(Poll(Server.AddMinutes(6), ("KTBW", 9))));
			Assert.Equal(SiteAvailability.Delayed, g.Grade("KTBW")); // first stale poll

			Assert.True(g.NoteLive(Poll(Server.AddMinutes(8), ("KTBW", 11))));
			Assert.Equal(SiteAvailability.Offline, g.Grade("KTBW"));
			Assert.Equal(SiteAvailability.Online, g.Grade("K000"));
		}

		[Fact]
		public void Grader_ArchiveStaysAsTheSecondCheck()
		{
			var g = new RadarSiteStatusGrader();
			g.NoteLive(Poll(Server, ("KOHX", 0.5)));
			g.BeginArchivePass();
			g.NoteArchiveProbe(new SiteCheckResult("KOHX", IsLive: false, Server.AddHours(-45)));
			g.EndArchivePass(new[] { "KOHX", "KNEW" }, Array.Empty<string>());
			Assert.Equal(SiteAvailability.Offline, g.Grade("KOHX")); // live fine, archive 45 h old
			Assert.Equal(SiteAvailability.Offline, g.Grade("KNEW")); // no archive folder at all
		}

		[Fact]
		public void Grader_AFailedProbeErrsTowardAvailable()
		{
			var g = new RadarSiteStatusGrader();
			g.BeginArchivePass();
			g.NoteArchiveProbe(new SiteCheckResult("KBUF", IsLive: true, NewestUtc: null));
			g.EndArchivePass(new[] { "KBUF" }, new[] { "KBUF" });
			Assert.Equal(SiteAvailability.Online, g.Grade("KBUF"));
		}

		[Fact]
		public void Grader_StalledFeed_IsIgnored_AndTheArchiveDecides()
		{
			var g = new RadarSiteStatusGrader();
			g.BeginArchivePass();
			g.NoteArchiveProbe(new SiteCheckResult("K000", IsLive: true, Server.AddMinutes(-20)));
			g.EndArchivePass(new[] { "K000" }, new[] { "K000" });

			// Every time 9 minutes old: the NWS feed itself stopped, not every radar at once.
			var stalled = new RadarNwsLatency(new System.Collections.Generic.Dictionary<string, DateTimeOffset?>
				{ ["K000"] = Server.AddMinutes(-9), ["K001"] = Server.AddMinutes(-9) }, Server);
			Assert.False(g.NoteLive(stalled));
			Assert.False(g.IsLiveTrusted);
			Assert.Equal(SiteAvailability.Online, g.Grade("K000"));
		}

		[Fact]
		public void Grader_AQuarterGoingStaleAtOnce_IsIgnored_UntilTheyRecover()
		{
			var g = new RadarSiteStatusGrader();
			Assert.True(g.NoteLive(Poll(Server)));

			// 6 of the 20 live sites stale in one poll (a partial stall), the rest fresh.
			var partial = Poll(Server.AddMinutes(2), ("K000", 9), ("K001", 9), ("K002", 9), ("K003", 9), ("K004", 9), ("K005", 9));
			Assert.False(g.NoteLive(partial));
			Assert.Equal(SiteAvailability.Unknown, g.Grade("K000")); // no archive evidence, live ignored

			// Still stale next poll: compared with the last TRUSTED poll, so still ignored.
			Assert.False(g.NoteLive(Poll(Server.AddMinutes(4), ("K000", 11), ("K001", 11), ("K002", 11), ("K003", 11), ("K004", 11), ("K005", 11))));

			Assert.True(g.NoteLive(Poll(Server.AddMinutes(6))));
			Assert.Equal(SiteAvailability.Online, g.Grade("K000"));
		}

		[Fact]
		public void Grader_AFailedRequest_DropsLiveEvidence()
		{
			var g = new RadarSiteStatusGrader();
			g.NoteLive(Poll(Server, ("KTBW", 30)));
			g.NoteLiveFailed("HttpRequestException");
			Assert.False(g.IsLiveTrusted);
			Assert.Equal(SiteAvailability.Unknown, g.Grade("KTBW"));
		}

		[Fact]
		public void Grader_AgesUseTheServerClock()
		{
			var g = new RadarSiteStatusGrader();
			g.NoteLive(Poll(Server, ("KTBW", 1)));
			Assert.Equal(TimeSpan.FromMinutes(1), g.LiveAge("KTBW"));
		}

		[Fact]
		public void ClassLabel_IsTheNetwork_NotAStatus()
		{
			Assert.Equal("NEXRAD", new RadarSiteRow(new RadarSite("KDFX", "Laughlin AFB", 29.273, -100.28)).ClassLabel);
			Assert.Equal("TDWR", new RadarSiteRow(new RadarSite("TMCI", "Kansas City", 39.5, -94.74, RadarSiteClass.Tdwr)).ClassLabel);
		}
	}
}
