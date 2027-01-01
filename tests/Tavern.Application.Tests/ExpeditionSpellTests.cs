using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Application.Tests;

public sealed partial class ExpeditionSpellTests
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
    private static readonly DungeonSite Quarry = JsonSerializer.Deserialize<DungeonSite>(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "content/dungeons/keep-them-at-table.json")), Json)!;
    private static readonly AuthoredQuarry Thuins = JsonSerializer.Deserialize<AuthoredQuarry>(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "thuins-old-quarry.json")), Json)!;

    private static TownState Advance(TownState town) => new CompletedWatch(town).CloseAfterPlayerAction(town);

    private static TownState Study(int level, params string[] book)
    {
        var wizard = TownFixtures.Applicants.Single(p => p.Class == "Magic-User") with
            { Level = level, Spellbook = [.. book] };
        var town = TownState.New(37);
        return Advance(town with
        {
            Tick = 4, GeneratedRecruitmentEnabled = true, FirstPlayable = true,
            ApplicantProfiles = town.ApplicantProfiles.Add(wizard.Id, wizard),
            Negotiations = town.Negotiations.Add(wizard.Id, new(12, 10, OfferTerms.Improved) { OfferTick = 0 }),
            Dungeon = Quarry, AuthoredQuarry = Thuins
        });
    }

    private static TownState Delve(TownState town, string site, ulong seed, params string[] supplies)
    {
        var group = new TravelGroup(Activity.Delve, 1, [new("scholar", new(24, 24, 24, 24, true), [.. supplies])], []);
        var trip = new Expedition(new(3, site, ExpeditionOrder.Explore, ["scholar"], [], []), group, null, seed, []);
        return Advance(town with { Expeditions = [trip] });
    }

    [Theory]
    [InlineData(1, 1, 0)]
    [InlineData(2, 2, 0)]
    [InlineData(3, 2, 1)]
    [InlineData(4, 2, 2)]
    [InlineData(6, 2, 2)]
    public void StudyFillsOnlySupportedTiersFromTheBook(int level, int lights, int knocks)
    {
        var town = Study(level, "Light", "Knock", "Identify", "Fly");
        var prepared = town.PreparedSpells.Values.Concat(town.AdditionalPreparedSpells.Values.SelectMany(v => v));
        Assert.Equal(Enumerable.Repeat("Light", lights).Concat(Enumerable.Repeat("Knock", knocks))
            .Concat(Enumerable.Repeat("Fly", Math.Max(level - 4, 0))), prepared);
        Assert.True(SpellPreparation.ValidLoadouts(town));
        Assert.False(SpellPreparation.ValidLoadouts(town with
        {
            AdditionalPreparedSpells = town.AdditionalPreparedSpells.SetItem("scholar", ["Light", "Light"])
        }));
    }

    [Fact]
    public void LightSuppliesBothSitesAndDefersTorchConsumption()
    {
        var study = Study(2, "Light");
        var small = Delve(study, Thuins.Id, 45, "torch").Expeditions.Single();
        Assert.Equal(6, small.Main!.Log.First(o => o.Action == "CastLight").Value);
        Assert.Contains(small.Main.Log, o => o.Action == "ReadSplitBlockMarker");
        Assert.Equal(new[] { "CastLight", "CastLight", "LitTorch" },
            small.Main.Log.Where(o => o.Action is "CastLight" or "LitTorch").Select(o => o.Action));

        // One turn to the first fork, then a long second passage. The first
        // forecast includes both the spare cast and the unlit torch.
        var first = Quarry.Edges.Single(e => e.Id == "ktt-e01");
        var second = Quarry.Edges.Single(e => e.Id == "ktt-e02");
        var site = Quarry with { Edges = [first, second with { Feet = 840 }], Triggers = [], Pickups = [], FurnishingSlots = [],
            Rooms = [.. Quarry.Rooms.Select(r => r with { Wandering = null })] };
        var result = Enumerable.Range(1, 32).Select(seed => Delve(study with { Dungeon = site }, site.Id, (ulong)seed, "torch"))
            .First(run => run.Expeditions.Single().DungeonDelve!.Turns.Length >= 12);
        var trip = result.Expeditions.Single();
        Assert.Contains(trip.Decisions, d => d.DungeonLight is { Available: 17 });
        Assert.Equal(2, trip.Decisions.Count(d => d.Selection.Action == "Light"));
        Assert.Equal(Enumerable.Range(0, 12).Select(i => 5 - i % 6),
            trip.DungeonDelve!.Turns.Take(12).Where(t => t.LightSource == "Light").Select(t => t.LightRemaining));
        Assert.Empty(result.PreparedSpells);
        Assert.Empty(result.AdditionalPreparedSpells);
    }

    private static DungeonSite AtEntrance(string stage)
    {
        var entry = new DungeonTrigger("test", Quarry.Approach.To, "entry", new("fixture", "A test."), stage);
        return Quarry with { Edges = [], Triggers = [entry], FurnishingSlots = [],
            Rooms = [.. Quarry.Rooms.Select(r => r with { Wandering = null })] };
    }

    [Theory]
    [InlineData("strongbox", "ktt-counting-rings")]
    [InlineData("crystal-cabinet", "ktt-hall-crystal")]
    [InlineData("numbered-cupboard", "ktt-ivory-combs")]
    [InlineData("dry-niche", "ktt-chest-money")]
    [InlineData("ledger-drawer", "ktt-cutters-pay")]
    public void KnockOpensTheFasteningWithoutTakingOrConsumingTools(string target, string exposed)
    {
        var town = Study(3, "Knock") with { Dungeon = AtEntrance($"ktt-{target}-stage") };
        var result = Delve(town, Quarry.Id, 2, "lantern", "lamp-oil");
        var trip = result.Expeditions.Single();
        Assert.Empty(result.PreparedSpells);
        Assert.Equal("lamp-oil", Assert.Single(trip.UsedSupplies));
        Assert.Contains(trip.Main!.Log, o => o.Actor == "scholar" && o.DungeonText?.Contains("cast Knock") == true);
        Assert.Contains("ktt-" + target + "-opened", trip.DungeonDelve!.World.Flags);
        Assert.Contains(trip.DungeonDelve.World.Objects, o => o.Id == exposed && o.Exposed && o.Claim == null);
        Assert.Empty(trip.DungeonDelve.Turns);
        Assert.Equal(0, trip.DungeonDelve.NoiseChecks);
    }

    [Theory]
    [InlineData("force-catch", SpecialistSkill.Doors, 4)]
    [InlineData("fit-blank-from-hook", SpecialistSkill.Tinkering, 3)]
    [InlineData("fit-carried-blank", SpecialistSkill.Tinkering, 3)]
    [InlineData("clear-gifts", SpecialistSkill.SleightOfHand, 3)]
    public void TrainingImprovesTheSameAttemptWithoutASecondAction(string action, SpecialistSkill skill, int seed)
    {
        var option = Quarry.Stages.SelectMany(s => s.Options).Single(o => o.Id == action);
        var stage = new DungeonStage("test-stage", [option with
        {
            Requires = null, Result = new([new("report", "passed", "It worked.")]),
            Failure = new([new("report", "failed", "It failed.")])
        }]);
        var study = Study(1) with { Dungeon = AtEntrance(stage.Id) with { Stages = [stage] } };
        foreach (int ranks in new[] { 0, 1 })
        {
            var actor = study.ApplicantProfiles["scholar"];
            var trained = actor with { SkillIncreases = actor.SkillIncreases.SetItem(skill, ranks) };
            var town = study with { ApplicantProfiles = study.ApplicantProfiles.SetItem(actor.Id, trained) };
            var trip = Delve(town, Quarry.Id, (ulong)seed, "lantern", "lamp-oil").Expeditions.Single();
            var decision = Assert.Single(trip.Decisions, d => d.Context == "DungeonStage:test-stage");
            Assert.Single(decision.Selection.EligibleActions);
            Assert.Single(trip.DungeonDelve!.Turns, t => t.Action == action);
            Assert.Contains(trip.Main!.Log, o => o.Subject == (ranks == 0 ? "failed" : "passed"));
        }
    }

    [Fact]
    public void AStuckDoorOpensWithoutANoiseRoll()
    {
        var town = Delve(Study(3, "Knock"), SmallSite.Id, 1, "lantern", "lamp-oil");
        var trip = town.Expeditions.Single();
        Assert.Contains(trip.Main!.Log, o => o.Action == "CastKnock");
        Assert.Contains(trip.Main.Log, o => o.Action == "DiscoveredChamber");
        Assert.DoesNotContain(trip.Decisions, d => d.Door != null);
        Assert.Empty(town.PreparedSpells);
    }

    [Theory]
    [InlineData(1, "AvoidInjury", 2)]
    [InlineData(4, "RiskOfIncapacitation", 8)]
    public void FallRiskAndCasterQuirksEachContributeOnce(int dice, string reason, int weight)
    {
        var fall = new DungeonEffect("damage", "ktt-laundry-fall-impact", "The ledge gave way.", new(dice, 6, true));
        var stage = new DungeonStage("test-fall", [new("slip", 1, 0, new([fall]))]);
        var study = Study(1, "Feather Fall");
        var town = study with
        {
            Dungeon = AtEntrance(stage.Id) with { Stages = [stage] },
            Personalities = study.Personalities.SetItem("scholar", Personality.Hasty | Personality.Thrifty)
        };
        var trip = Delve(town, Quarry.Id, 1, "lantern", "lamp-oil").Expeditions.Single();
        var choice = Assert.Single(trip.Decisions, d => d.Context == "ExpeditionSpell");
        Assert.Equal("scholar", choice.Actor);
        Assert.True(choice.Selection.IsValidReplay());
        var cast = Assert.Single(choice.Selection.EligibleActions, a => a.Id == "Feather Fall");
        Assert.Equal(new[] { new ActionContribution(reason, weight), new("Trait:scholar:Hasty", 1) },
            cast.Contributions);
        var save = Assert.Single(choice.Selection.EligibleActions, a => a.Id == "Save");
        Assert.Equal(new ActionContribution("Trait:scholar:Thrifty", 1), Assert.Single(save.Contributions));
    }

    [Theory]
    [InlineData("ktt-skeleton")]
    [InlineData("ktt-diners")]
    [InlineData("ktt-bale-carrier")]
    [InlineData("ktt-bearers")]
    [InlineData("ktt-thirsty")]
    [InlineData("giant")]
    [InlineData("living")]
    public void SleepChecksTheTargetInTheCommonCombatPhase(string id)
    {
        var site = AtEntrance("ktt-fox-fight-stage");
        var foe = site.Opponents.FirstOrDefault(o => o.Id == id) ??
            new DungeonOpponent(id, "a guard", id == "giant" ? 5 : 1, 0, 12, 30, 0, 4, 12);
        // Keep the stage's identity and use the opponent's actual immunity.
        foe = foe with { Id = "ktt-fox", Defence = 30, DamageDie = 1, Persistent = true };
        site = site with { Opponents = [foe] };
        var town = Study(1, "Sleep") with { Dungeon = site };
        var results = Enumerable.Range(1, 20).Select(seed => Delve(town, site.Id, (ulong)seed, "lantern", "lamp-oil"));
        if (id != "living")
        {
            foreach (var run in results)
            {
                Assert.Equal("Sleep", run.PreparedSpells["scholar"]);
                Assert.DoesNotContain(run.Expeditions.Single().Decisions, d => d.Context == "ExpeditionSpell");
            }
            return;
        }
        var slept = results.First(r => r.PreparedSpells.IsEmpty).Expeditions.Single();
        var report = Assert.Single(slept.Main!.Log, o => o.DungeonText?.Contains("cast Sleep") == true);
        Assert.InRange(report.Value!.Value, 1, 4);
        Assert.Empty(slept.Main.Victories);
        Assert.DoesNotContain("ktt-den-cleared", slept.DungeonDelve!.World.Flags);
        var survivor = Assert.Single(slept.DungeonDelve.World.Opponents);
        Assert.Equal(foe.Total, survivor.Remaining);
        Assert.False(survivor.Displaced);
    }

    [Fact]
    public void OneCombatChoiceSpendsOnlyTheSelectedCopy()
    {
        var study = Study(2, "Sleep", "Magic Missile");
        var site = AtEntrance("ktt-fox-fight-stage") with
        {
            Opponents = [new("ktt-fox", "a guard", 1, 0, 12, 30, 0, 1, 12)]
        };
        var town = study with
        {
            Dungeon = site, PreparedSpells = study.PreparedSpells.SetItem("scholar", "Sleep"),
            AdditionalPreparedSpells = study.AdditionalPreparedSpells.SetItem("scholar", ["Magic Missile"])
        };
        var result = Enumerable.Range(1, 100).Select(seed => Delve(town, site.Id, (ulong)seed, "lantern", "lamp-oil"))
            .First(r => r.Expeditions.Single().Decisions.FirstOrDefault(d => d.Context == "ExpeditionSpell")
                ?.Selection.Action == "Sleep");
        var decision = Assert.Single(result.Expeditions.Single().Decisions, d => d.Context == "ExpeditionSpell");
        Assert.True(decision.Selection.IsValidReplay());
        var actions = decision.Selection.EligibleActions;
        Assert.Equal(new[] { "Magic Missile", "Sleep", "Save" }, actions.Select(a => a.Id));
        Assert.Equal(actions[0].AdjustedWeight, actions[1].AdjustedWeight);
        Assert.Equal("Magic Missile", result.PreparedSpells["scholar"]);
        Assert.Empty(result.AdditionalPreparedSpells);

        // Even the lowest shared attack roll hits the unarmoured wizard every round.
        var mob = site.Opponents[0] with { Count = 3, HitDice = 4 };
        var interrupted = Delve(town with { Dungeon = site with { Opponents = [mob] } }, site.Id, 1, "lantern", "lamp-oil");
        var trip = interrupted.Expeditions.Single();
        Assert.Contains(trip.Main!.Log, o => o.DungeonText?.Contains("was struck") == true);
        Assert.DoesNotContain(trip.Decisions, d => d.Context == "ExpeditionSpell");
        Assert.Equal("Sleep", interrupted.PreparedSpells["scholar"]);
        Assert.Equal("Magic Missile", Assert.Single(interrupted.AdditionalPreparedSpells["scholar"]));
    }

    [Fact]
    public void SleepInTheBayCanSecureThePayWithoutKillingTheDog()
    {
        var study = Study(1, "Sleep");
        var result = Enumerable.Range(1, 200).Select(seed => Delve(study, Thuins.Id, (ulong)seed, "lantern", "lamp-oil"))
            .First(r => r.PreparedSpells.IsEmpty && r.Expeditions.Single().AuthoredDelve!.World.ClaimedPickups.Contains(Thuins.Pay.Id));
        var trip = result.Expeditions.Single();
        Assert.Contains(trip.Main!.Log, o => o.Action == "BayDogAsleep");
        Assert.False(trip.AuthoredDelve!.World.BayCleared);
        Assert.Empty(trip.Main.Victories);
    }
}
