using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Anvil.Services;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>
	/// The warning-set robustness core (<see cref="WarningService.ApplyFetch"/>): the NWS list now and then comes back empty,
	/// partial or outdated, so a warning it leaves out stays until its end time or its cancellation. These are the rules for
	/// warnings with no VTEC key, matched by message id; <see cref="WarningFeedGapTests"/> replays whole refreshes with real
	/// event keys. HTTP-free, deterministic.
	/// </summary>
	public class WarningMergeTests
	{
		private static readonly DateTimeOffset T0 = new(2026, 7, 21, 20, 0, 0, TimeSpan.Zero);

		// A warning feature keyed by cap_id, expiring at the given instant.
		private static JsonNode Warning(string id, DateTimeOffset expires, string phenom = "TO")
		{
			return new JsonObject
			{
				["type"] = "Feature",
				["properties"] = new JsonObject
				{
					["cap_id"] = id,
					["phenom"] = phenom,
					["expiration"] = expires.ToString("o"),
				},
				["geometry"] = new JsonObject { ["type"] = "Polygon", ["coordinates"] = new JsonArray() },
			};
		}

		private static List<JsonNode> Set(params JsonNode[] features) => features.ToList();
		private static readonly List<JsonNode> Empty = new();

		// Four active warnings, all expiring well beyond the test window.
		private static List<JsonNode> FourWarnings() => Set(
			Warning("A", T0.AddMinutes(30)), Warning("B", T0.AddMinutes(30)),
			Warning("C", T0.AddMinutes(30)), Warning("D", T0.AddMinutes(30)));

		[Fact]
		public void PartialFetch_DoesNotDropTheOmittedWarnings() // the "showed 1 of 4" bug
		{
			var svc = new WarningService();
			svc.ApplyFetch(FourWarnings(), T0);

			var outcome = svc.ApplyFetch(Set(Warning("A", T0.AddMinutes(30))), T0.AddSeconds(15));

			Assert.Equal(new[] { "A", "B", "C", "D" }, svc.ActiveIds.OrderBy(x => x));
			Assert.Equal(new[] { "B", "C", "D" }, outcome.Held.OrderBy(x => x));
		}

		[Fact]
		public void EmptyFetches_NeverClearWhatIsInEffect() // the "disappeared" bug; two in a row used to clear the set
		{
			var svc = new WarningService();
			svc.ApplyFetch(FourWarnings(), T0);

			for (var i = 1; i <= 5; i++) { svc.ApplyFetch(Empty, T0.AddSeconds(15 * i)); }

			Assert.Equal(4, svc.ActiveIds.Count);
		}

		[Fact]
		public void AFullFetch_LeavesNothingToLookUp()
		{
			var svc = new WarningService();
			svc.ApplyFetch(FourWarnings(), T0);
			Assert.Empty(svc.ApplyFetch(FourWarnings(), T0.AddSeconds(15)).Held);
		}

		[Fact]
		public void ExpiredWarning_IsPrunedEvenIfTheServerKeepsMissingIt()
		{
			var svc = new WarningService();
			svc.ApplyFetch(Set(Warning("A", T0.AddMinutes(10))), T0);

			// 13 min later: past expiration (+2 min grace) -> pruned.
			svc.ApplyFetch(Empty, T0.AddMinutes(13));

			Assert.Empty(svc.ActiveIds);
		}

		[Fact]
		public void ExpirationGrace_KeepsAWarningJustPastItsStatedExpiration()
		{
			var svc = new WarningService();
			svc.ApplyFetch(Set(Warning("A", T0.AddMinutes(10))), T0);

			// 11 min later: past expiration but within the 2-min skew grace -> still shown.
			svc.ApplyFetch(Empty, T0.AddMinutes(11));

			Assert.Single(svc.ActiveIds);
		}
	}
}
