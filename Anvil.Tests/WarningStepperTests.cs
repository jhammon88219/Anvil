using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Anvil.Models;
using Anvil.Services;
using Anvil.ViewModels;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>
	/// The NowCast tiles' < > arrows (<see cref="WarningStepper"/>) - worst-first order, > wraps, < is a BACK
	/// STACK that starts off, an expired current warning hands > its slot - and the fly-to targets
	/// <see cref="WarningService.TargetsOf"/> builds from the merged warning set.
	/// </summary>
	public class WarningStepperTests
	{
		private static readonly DateTimeOffset T0 = new(2026, 9, 30, 20, 0, 0, TimeSpan.Zero);

		private static WarningTarget W(string id, int tier, int minutesAgo, string phenom = "TO", string place = "") =>
			new(id, phenom, tier, T0.AddMinutes(-minutesAgo), place, "{}", -98, 35, -97, 36);

		private static (WarningStepper Stepper, List<string> Flown) Make(params WarningTarget[] targets)
		{
			var flown = new List<string>();
			var s = new WarningStepper("TO", ts => { flown.Add(string.Join("+", ts.Select(t => t.Id))); return Task.CompletedTask; });
			s.Update(targets);
			return (s, flown);
		}

		[Fact]
		public void Order_IsWorstFirst_ThenNewestFirst()
		{
			var ordered = WarningStepper.Order(new[] { W("a", 0, 1), W("b", 1, 30), W("c", 1, 5), W("d", 2, 60) });
			Assert.Equal(new[] { "d", "c", "b", "a" }, ordered.Select(t => t.Id));
		}

		[Fact]
		public void Forward_Wraps_AndBackIsOffUntilForwardIsUsed()
		{
			var (s, flown) = Make(W("a", 0, 1), W("b", 0, 2), W("sv", 2, 0, phenom: "SV"));
			Assert.True(s.CanForward);
			Assert.False(s.CanBack);
			Assert.False(s.IsActive);

			s.Forward(); s.Forward(); s.Forward();         // a, b, then WRAP to a (the SV one is another tile's)
			Assert.Equal(new[] { "a", "b", "a" }, flown);
			Assert.True(s.CanBack);
			Assert.Equal("1/2", s.PagerText);
		}

		[Fact]
		public void Back_RetracesVisited_NotThePreviousInTheList()
		{
			var (s, flown) = Make(W("a", 0, 1), W("b", 0, 2), W("c", 0, 3));
			s.Forward(); s.Forward(); s.Forward();          // a, b, c
			s.Back();                                       // -> b (visited before c)
			s.Back();                                       // -> a
			Assert.Equal(new[] { "a", "b", "c", "b", "a" }, flown);
			Assert.False(s.CanBack);
		}

		[Fact]
		public void CurrentExpires_ForwardTakesItsSlot_AndBackSkipsTheGone()
		{
			var (s, flown) = Make(W("a", 0, 1), W("b", 0, 2), W("c", 0, 3));
			s.Forward(); s.Forward();                       // a, b (on b; a is on the back stack)
			s.Update(new[] { W("b", 0, 2), W("c", 0, 3) }); // a expires
			s.Update(new[] { W("c", 0, 3) });               // ...and b, the one we're on
			Assert.False(s.IsActive);
			Assert.Equal("0/1", s.PagerText);
			Assert.False(s.CanBack);                        // everything visited is gone

			s.Forward();                                    // b's slot (1) wraps onto the one left: c
			Assert.Equal("c", flown[^1]);
		}

		[Fact]
		public void Reset_ForgetsPlaceAndHistory_NoWarnings_NothingLive()
		{
			var (s, flown) = Make(W("a", 2, 1, place: "Cleveland, OK"));
			s.Forward();
			Assert.Equal("1/1", s.PagerText);
			s.Reset();
			Assert.False(s.IsActive);
			Assert.Equal("0/1", s.PagerText);              // back to 0 of the total
			Assert.False(s.CanBack);

			var (empty, _) = Make();
			Assert.False(empty.CanForward);
			Assert.Equal("0/0", empty.PagerText);           // none in effect still reads 0/0
			empty.Forward();                                // a no-op, never a throw
		}

		[Fact]
		public void StateLines_CountEachWarningOnceInItsFirstCountysState_MostFirst()
		{
			var targets = new[]
			{
				W("a", 0, 1, place: "Cleveland, OK"), W("b", 0, 1, place: "Tulsa, OK"), W("c", 0, 1, place: "Kay, OK"),
				W("d", 0, 1, place: "Sumner, KS"), W("e", 0, 1, place: "Pawnee, KS"),
				W("f", 0, 1, place: ""),                                // CAP named no county -> still counted
				W("sv", 0, 1, phenom: "SV", place: "Dallas, TX"),       // another tile's
			};
			var (s, _) = Make(targets);
			Assert.Equal(new[] { ("Oklahoma", 3), ("Kansas", 2), ("Unknown", 1) }, s.States.Select(l => (l.Name, l.Count)));
			Assert.Equal(6, s.States.Sum(l => l.Count));               // the lines add up to the tile's count
			Assert.DoesNotContain(s.States, l => l.IsLit);             // nothing lit until you go somewhere
		}

		[Fact]
		public void StateLine_FliesToAllOfThatState_LightsIt_AndLeavesTheArrowsAlone()
		{
			var (s, flown) = Make(W("a", 2, 1, place: "Kay, OK"), W("b", 0, 1, place: "Sumner, KS"), W("c", 0, 2, place: "Tulsa, OK"));
			s.Forward();                                                // a (Oklahoma)
			Assert.Equal("Oklahoma", s.States.Single(l => l.IsLit).Name);

			s.States.Single(l => l.Name == "Kansas").Fly();
			Assert.Equal("b", flown[^1]);
			Assert.Equal("1/3", s.PagerText);                  // a state click leaves the pager on a
			Assert.Equal("Kansas", s.States.Single(l => l.IsLit).Name);

			s.States.Single(l => l.Name == "Oklahoma").Fly();
			Assert.Equal("a+c", flown[^1]);                             // every Oklahoma one, at once
			Assert.Equal("1/3", s.PagerText);

			s.Forward();                                                // carries on from a, not narrowed to OK
			Assert.Equal("b", flown[^1]);
			Assert.Equal("Kansas", s.States.Single(l => l.IsLit).Name);
			s.Back();                                                   // the clicks never went on the < stack
			Assert.Equal("a", flown[^1]);
			Assert.False(s.CanBack);

			s.Reset();
			Assert.DoesNotContain(s.States, l => l.IsLit);
		}

		[Fact]
		public void ClickedState_ThatExpires_UnlightsAndClears()
		{
			var (s, _) = Make(W("a", 0, 1, place: "Kay, OK"), W("b", 0, 1, place: "Sumner, KS"));
			s.States.Single(l => l.Name == "Kansas").Fly();
			s.Update(new[] { W("a", 0, 1, place: "Kay, OK") });
			Assert.False(s.IsActive);
			Assert.DoesNotContain(s.States, l => l.IsLit);
		}

		[Fact]
		public void FlashGeometry_IsThePolygon_OrACollectionOfThem()
		{
			var one = new WarningTarget("a", "TO", 0, T0, "", "{\"type\":\"Polygon\"}", 0, 0, 1, 1);
			var two = one with { Id = "b", GeometryJson = "{\"type\":\"MultiPolygon\"}" };
			Assert.Equal("{\"type\":\"Polygon\"}", WarningsViewModel.GeometryOf(new[] { one }));
			var both = JsonNode.Parse(WarningsViewModel.GeometryOf(new[] { one, two }))!;
			Assert.Equal("GeometryCollection", (string?)both["type"]);
			Assert.Equal(2, both["geometries"]!.AsArray().Count);
		}

		[Fact]
		public void TargetsOf_ReadsBboxPlaceAndSent_SkipsAFeatureWithNoCoordinates()
		{
			var feature = JsonNode.Parse("""
				{ "type": "Feature",
				  "geometry": { "type": "Polygon", "coordinates": [[[-97.6,35.2],[-97.2,35.2],[-97.4,35.6],[-97.6,35.2]]] },
				  "properties": { "phenom": "TO", "cap_id": "urn:1", "threat_tier": 1,
				                  "sent": "2026-09-30T15:02:00-05:00", "area": "Cleveland, OK; McClain, OK" } }
				""")!;
			var bare = JsonNode.Parse("""{ "type": "Feature", "geometry": null, "properties": { "cap_id": "urn:2" } }""")!;

			var t = Assert.Single(WarningService.TargetsOf(new[] { feature, bare }));
			Assert.Equal(("urn:1", "TO", 1, "Cleveland, OK"), (t.Id, t.Phenom, t.Tier, t.Place));
			Assert.Equal(new DateTimeOffset(2026, 9, 30, 20, 2, 0, TimeSpan.Zero), t.Sent);
			Assert.Equal((-97.6, 35.2, -97.2, 35.6), (t.West, t.South, t.East, t.North));
			Assert.Contains("Polygon", t.GeometryJson);
		}

		[Fact]
		public void MarineWarning_IsNamedByItsWater_NotUnknown()
		{
			// CAP: the zone code says the water; the place (a zone, not a county) has no state.
			var cap = W("m", 0, 1, "MA", "Coastal waters from Altamaha Sound to Fernandina Beach FL out 20 NM") with { Zone = "AMZ450" };
			Assert.Equal("Atlantic", cap.StateName);
			Assert.Equal("Lake Michigan", (cap with { Zone = "LMZ643" }).StateName);
			Assert.Equal("Gulf of America", (cap with { Zone = "GMZ850" }).StateName);
			// IEM's day list: "Coastal waters ... [AM]" -> "..., AM".
			Assert.Equal("Atlantic", W("i", 0, 1, "MA", "Coastal waters, AM").StateName);
			// Land warnings are untouched: a county zone code, or a forecast zone in a state, still reads the state.
			Assert.Equal("Oklahoma", (W("l", 0, 1, place: "Cleveland, OK") with { Zone = "OKC027" }).StateName);
			Assert.Equal("Oklahoma", (W("z", 0, 1, place: "Cleveland, OK") with { Zone = "OKZ027" }).StateName);
			Assert.Equal("Unknown", W("u", 0, 1, "MA", "Somewhere").StateName); // no zone, no state: still says so
		}

		[Fact]
		public void States_HaveAShortForm_AndAWaterKeepsItsName()
		{
			var (s, _) = Make(W("a", 0, 1, place: "Cleveland, OK"), W("b", 0, 2, place: "Tulsa, OK"), W("c", 0, 3, place: "Reno, KS"), W("d", 0, 4));
			Assert.Equal(new[] { "OK,", "KS,", "Unknown" }, s.States.Select(l => l.ShortName + l.Comma));
			Assert.Equal("Oklahoma 2, Kansas 1, Unknown 1", s.StatesText);
			Assert.Equal("Atlantic", (W("m", 0, 1, "MA", "Coastal waters FL") with { Zone = "AMZ450" }).StateShortName);
			Assert.Equal("Atlantic", W("i", 0, 1, "MA", "Coastal waters, AM").StateShortName);
		}

		[Fact]
		public void IsHere_NeedsAPlace_AndToBeTheLatest()
		{
			var (s, _) = Make(W("a", 0, 1, place: "Cleveland, OK"));
			var went = 0;
			var raised = 0;
			s.Went += (_, _) => { went++; s.IsLatest = true; };
			s.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(s.IsHere)) { raised++; } };
			Assert.False(s.IsHere);
			s.Forward();
			Assert.True(s.IsHere && went == 1 && raised > 0);
			s.IsLatest = false;             // another type was used
			Assert.True(!s.IsHere && s.IsActive);
			s.States[0].Fly();
			Assert.True(s.IsHere && went == 2);
			s.Reset();
			Assert.False(s.IsHere);
		}

		[Fact]
		public void FirstZone_ReadsCapsUgcList()
		{
			Assert.Equal("AMZ450", WarningService.FirstZone(JsonNode.Parse("""{ "UGC": ["AMZ450", "AMZ452"] }""")));
			Assert.Equal(string.Empty, WarningService.FirstZone(JsonNode.Parse("""{ "SAME": ["012031"] }""")));
			Assert.Equal(string.Empty, WarningService.FirstZone(null));
		}
	}
}
