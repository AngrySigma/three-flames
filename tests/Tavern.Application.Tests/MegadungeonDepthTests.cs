using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Json;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class MegadungeonDepthTests
{
    private static readonly DungeonSite Site = JsonSerializer.Deserialize<DungeonSite>(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "content/dungeons/beneath-sterzing.json")),
        new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower })!;

    // Hold the room, party and light fixed. No opponents or incidental damage.
    // The waste lock must be capable of killing even a fully rested traveller.
    private static Expedition Search(ulong seed, ImmutableArray<string> kit, bool translated = false,
        ImmutableArray<Observation> earlier = default, bool delivered = false, int exposure = 0, bool cautious = false,
        ImmutableArray<string> lensFlags = default)
    {
        var site = Site with
        {
            Opponents = [],
            Triggers = lensFlags.IsDefault ? [] : [Site.Triggers.Single(t => t.Id == "blue-eye")],
            Wandering = [new("engine-cradle-watch", [new("hush", 1, new("hush-cue", "Quiet.", "Quiet."))])]
        };
        var wizard = TownFixtures.Applicants.Single(p => p.Id == "scholar") with
            { Level = 3, Spellbook = ["Comprehend Languages"] };
        var town = TownState.New(37);
        var group = new TravelGroup(Activity.Delve, 1, [new(wizard.Id, new(24, 24, 24, 24, true), kit)], []);
        var trip = new Expedition(new(3, "trestle-adit", ExpeditionOrder.Explore, [wizard.Id], [], [])
            { Briefing = cautious ? new(ExpeditionGoal.Explore, Caution: ExpeditionCaution.Cautious) : null },
            group, null, seed, []) { Beneath = new("engine-cradle") { Exposure = exposure, Flags = lensFlags.IsDefault ? [] : lensFlags } };
        var previous = new Expedition(new(1, "trestle-adit", ExpeditionOrder.Explore, [wizard.Id],
            delivered ? [new(2, false, [], [], earlier)] : [], []), null, null, 1, []) { Beneath = new("engine-cradle") };
        town = town with
        {
            Tick = 5, GeneratedRecruitmentEnabled = true, FirstPlayable = true, Beneath = site,
            ApplicantProfiles = town.ApplicantProfiles.Add(wizard.Id, wizard),
            Negotiations = town.Negotiations.Add(wizard.Id, new(12, 10, OfferTerms.Improved) { OfferTick = 0 }),
            PreparedSpells = translated ? town.PreparedSpells.Add(wizard.Id, "Comprehend Languages") : town.PreparedSpells,
            Expeditions = earlier.IsDefault ? [trip] : [previous, trip]
        };
        return new CompletedWatch(town).CloseAfterPlayerAction(town).Expeditions.Last();
    }

    [Fact]
    public void WasteLockCanKillThroughFullStaminaButATestOrWarningSavesTheNextScout()
    {
        var samples = Enumerable.Range(1, 64).Select(i => ((ulong)i, Search((ulong)i, ["lantern", "lamp-oil"]))).ToList();
        Assert.Contains(samples, s => s.Item2.Main!.Log.Any(o => o.Subject == "device-saved"));
        var lethal = samples.First(s => s.Item2.Main!.Log.Any(o => o.Subject == "vaporised"));
        Assert.Empty(lethal.Item2.Main!.Members);
        Assert.Contains(lethal.Item2.Main.Log, o => o.Action == "Died");
        Assert.Empty(lethal.Item2.Beneath!.Claimed);
        var probe = Search(lethal.Item1, ["lantern", "lamp-oil", "pole"]);
        Assert.Contains("pole", probe.UsedSupplies);
        Assert.Contains(probe.Main!.Log, o => o.Subject == "field-waste");
        var read = Search(lethal.Item1, ["lantern", "lamp-oil"], translated: true);
        Assert.Contains(read.Decisions, d => d.Context == "ExpeditionSpell" && d.Selection.Action == "Comprehend Languages");
        Assert.Contains(read.Main!.Log, o => o.Subject == "field-waste");
        var informed = Search(lethal.Item1, ["lantern", "lamp-oil"], earlier: probe.Main.Log, delivered: true);
        Assert.Contains(informed.Main!.Log, o => o.Subject == "device-bypass");
        var uninformed = Search(lethal.Item1, ["lantern", "lamp-oil"], earlier: probe.Main.Log);
        Assert.Contains(uninformed.Main!.Log, o => o.Subject == "vaporised");
    }

    [Fact]
    public void TheCutterStillKillsBeyondTheBypassAndACautiousCrewCanRetreat()
    {
        ImmutableArray<Observation> notes = [new(2, "DungeonReport", "engine-cradle", Subject: "field-waste")
            { DungeonText = "Use the side hatch." }];
        Expedition Visit(ulong seed, bool cautious) =>
            Search(seed, ["lantern", "lamp-oil"], earlier: notes, delivered: true, cautious: cautious);
        var seed = Enumerable.Range(1, 128).Select(i => (ulong)i)
            .First(i => Visit(i, false).Main!.Log.Any(o => o.Subject == "cutter"));
        var dead = Visit(seed, false);
        Assert.Empty(dead.Main!.Members);
        Assert.Contains(dead.Main.Log, o => o.Subject == "device-bypass");
        var safe = Visit(seed, true);
        Assert.Contains(safe.Main!.Log, o => o.Subject == "cycle-retreat");
        Assert.True(safe.Beneath!.Returning);
        Assert.Empty(safe.Main.Members.Single().Loot);
    }

    [Fact]
    public void LensRequiresBothDiscoveriesAndCannotBeTakenTwice()
    {
        static Expedition Visit(ulong seed, params string[] facts) =>
            Search(seed, ["lantern", "lamp-oil", "pole", "hourglass"], lensFlags: [.. facts]);
        var receipt = Enumerable.Range(1, 200).Select(i => ((ulong)i, Visit((ulong)i, "ring-timed", "course-seen")))
            .First(pair => pair.Item2.Beneath!.Claimed.Contains("star-lens"));
        var lens = Assert.Single(receipt.Item2.Main!.Members.Single().Loot, l => l.Id == "star-lens");
        Assert.Equal(50000, lens.SilverValue);
        Assert.Contains("lens-prised", receipt.Item2.Beneath!.Flags);
        foreach (var other in new[] { Visit(receipt.Item1, "ring-timed"), Visit(receipt.Item1, "course-seen"),
            Visit(receipt.Item1, "ring-timed", "course-seen", "lens-prised") })
            Assert.DoesNotContain(other.Main!.Log, o => o.Subject == "blue-eye-cue");
    }

    [Fact]
    public void OneInterruptedCampDoesNotChargeExposureOnEveryStepHome()
    {
        var trip = Search(8, ["lantern", "lamp-oil"], exposure: 5);
        Assert.True(trip.Beneath!.Returning);
        Assert.Equal(1, trip.Beneath.Exposure);
        Assert.Single(trip.Main!.Log, o => o.Subject == "exposure");
    }

    [Fact]
    public void WeeklyBuyerNeedsThreeReportsAndDoesNotPayTwiceInTheSameWeek()
    {
        var log = ImmutableArray.CreateBuilder<Observation>();
        void Report(string key) => log.Add(new(2, "DungeonReport", "engine-cradle", Subject: key) { DungeonText = key });
        Report("field-waste");
        for (int i = 0; i < 3; i++)
        {
            var next = Enumerable.Range(1, 20).Select(seed => Search((ulong)seed, ["lantern", "lamp-oil"], earlier: log.ToImmutable(), delivered: true))
                .First(e => e.Main!.Members.Length == 1);
            Assert.Contains(next.Main!.Log, o => o.Subject == $"section-engine-cradle-{i}");
            Report($"opened-engine-cradle-{i}");
        }
        var paid = Enumerable.Range(1, 20).Select(i => Search((ulong)i, ["lantern", "lamp-oil"], earlier: log.ToImmutable(), delivered: true))
            .First(e => e.Main!.Log.Any(o => o.Subject == "commission-engine-cradle-0"));
        Assert.Equal(4, paid.Main!.Members.Single().Loot.Length);
        Report("commission-engine-cradle-0");
        var empty = Search(1, ["lantern", "lamp-oil"], earlier: log.ToImmutable(), delivered: true);
        Assert.DoesNotContain(empty.Main!.Log, o => o.Subject == "commission-engine-cradle-0");
    }
}
