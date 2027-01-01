using System;
using System.Linq;
using System.Text.Json;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Application.Tests;

public sealed partial class ExpeditionSpellTests
{
    private static TownState Pray(int level, ulong seed, DungeonStage stage)
    {
        var town = TownState.New(seed);
        var priest = TownFixtures.Applicants.Single(p => p.Class == "Cleric") with { Id = "scholar", Level = level };
        return Advance(town with
        {
            Tick = 4, GeneratedRecruitmentEnabled = true, FirstPlayable = true,
            ApplicantProfiles = town.ApplicantProfiles.Add(priest.Id, priest),
            Negotiations = town.Negotiations.Add(priest.Id, new(12, 10, OfferTerms.Improved) { OfferTick = 0 }),
            Dungeon = Scene(stage)
        });
    }

    private static TownState Prayer(string spell, DungeonStage stage) =>
        Enumerable.Range(1, 200).Select(i => Pray(2, (ulong)i, stage)).First(t =>
            t.PreparedSpells["scholar"] == spell && Devotion.Blessing(t, "scholar") == "Protection");

    private static DungeonStage Wound => new("cut", [new("touch", 1, 0,
        new([new("damage", "edge", "A cut.", new(1, 1, true))]))]);

    [Fact]
    public void PrayerNeedsASymbolAndCureOnlyRestoresWounds()
    {
        var town = Prayer("Cure Light Wounds", Wound);
        Assert.True(SpellPreparation.ValidLoadouts(town));
        var absent = Delve(town, Quarry.Id, 1, "lantern", "lamp-oil");
        Assert.Equal("Cure Light Wounds", absent.PreparedSpells["scholar"]);
        Assert.Equal(23, absent.Expeditions.Single().Main!.Members.Single().Health.Wounds);
        var run = Enumerable.Range(1, 20).Select(n => Delve(town, Quarry.Id, (ulong)n, "lantern", "lamp-oil", "holy-symbol-wood"))
            .First(r => r.PreparedSpells.IsEmpty);
        Assert.Equal(24, run.Expeditions.Single().Main!.Members.Single().Health.Wounds);
        Assert.Single(run.Expeditions.Single().Decisions, d => d.Selection.Action == "Cure Light Wounds");
        Assert.Empty(run.Expeditions.Single().Prayers);
    }

    [Fact]
    public void HealingHasNoMiracleSlotAndAFailedInvocationLocksTheDay()
    {
        var town = Enumerable.Range(1, 20).Select(n => Pray(1, (ulong)n, Wound))
            .First(t => Devotion.Blessing(t, "scholar") == "Healing");
        Assert.Empty(town.PreparedSpells);
        var runs = Enumerable.Range(1, 100).Select(n => Delve(town, Quarry.Id, (ulong)n, "lantern", "lamp-oil").Expeditions.Single());
        var failed = runs.First(t => t.Prayers.Any(p => p.Locked));
        Assert.Equal(23, failed.Main!.Members.Single().Health.Wounds);
        Assert.Contains(runs, t => t.Main!.Members.Single().Health.Wounds == 24);
        Assert.Equal(6, Assert.Single(failed.Prayers).Tick);
        var returned = town with { Tick = 7, Expeditions = [failed] };
        Assert.True(Devotion.AtBoundary(returned, "scholar").Locked);
        Assert.False(Devotion.AtBoundary(returned with { Tick = 8 }, "scholar").Locked);
    }

    [Fact]
    public void DetectEvilTestsChaosIndependentlyOfMagic()
    {
        var scene = new DungeonStage("table", [new("leave", 1, 0, new([]))])
            { Inspections = [new("cup", "the cup", true), new("door", "the door", false, true)] };
        var town = Prayer("Detect Evil", scene);
        var run = Enumerable.Range(1, 30).Select(n => Delve(town, Quarry.Id, (ulong)n, "lantern", "lamp-oil", "holy-symbol-steel"))
            .First(t => t.Expeditions.Single().Main!.Log.Count(o => o.Subject?.StartsWith("chaos-") == true) == 2);
        Assert.Empty(run.PreparedSpells);
        Assert.Contains(run.Expeditions.Single().Main!.Log, o => o.Subject == "chaos-cup" && o.DungeonText!.Contains("no Chaos"));
        Assert.Contains(run.Expeditions.Single().Main!.Log, o => o.Subject == "chaos-door" && o.DungeonText!.Contains("detected Chaos"));
    }

    [Fact]
    public void BlessBindsTheActualRollerAndSpendsSeparately()
    {
        var scene = new DungeonStage("cliff", [new("scale", 1, 0, new([]), new("climb", Modifier: 4), new([]))]);
        var town = Prayer("Bless", scene);
        var trips = Enumerable.Range(1, 100).Select(n =>
            Delve(town, Quarry.Id, (ulong)n, "lantern", "lamp-oil", "holy-symbol-silver").Expeditions.Single());
        var trip = trips.First(t => t.Prayers.Any(p => p.Points == 4) && t.Decisions.Any(d => d.Selection.Action == "Spend"));
        var spend = Assert.Single(trip.Decisions, d => d.Context == "DungeonBlessSpend");
        Assert.Equal("scholar", spend.Actor);
        Assert.Equal("Bless", trip.Decisions[trip.Decisions.IndexOf(spend) - 1].Selection.Action);
        Assert.Equal("scholar", Assert.Single(trip.Prayers).Person);
        Assert.True(spend.Selection.IsValidReplay());
        var saved = JsonSerializer.Serialize(town with { Tick = 6, Expeditions = [trip] }, Json);
        var copy = JsonSerializer.Deserialize<TownState>(saved, Json)!;
        Assert.Equal(4, Devotion.AtBoundary(copy, "scholar").Points);
        Assert.Equal(0, Devotion.AtBoundary(copy with { Tick = 8 }, "scholar").Points);
    }

    [Fact]
    public void IdentifyReservesTheReturnedSwordAndChargesOnceBeforeFourWatches()
    {
        var town = Study(1, "Identify") with { Tick = 4, ResearchConditions = new(1000) };
        var sword = new RecoveredLoot("blade", LootKind.MagicSword, 100);
        var report = new ReturnReport(2, false, [], [], []) { Settlement = Settlement.Empty with { CommonProperty = [sword] } };
        town = town with { Expeditions = [new(new(1, Quarry.Id, ExpeditionOrder.Explore, [], [report], []), null, null, 2, [])] };
        TownState Fund(int silver) => Advance(town with { WagesPaid = town.WagesPaid.Add("scholar", silver) });
        Assert.Empty(Fund(99).Identifications);
        var started = Fund(100);
        Assert.Empty(started.PreparedSpells);
        Assert.DoesNotContain(started.TownStock(), i => i.Id == sword.Id);
        Assert.Equal(0, started.PersonalSilver(started.Progress("scholar").Person));
        var halfway = Advance(Advance(started));
        Assert.Null(Assert.Single(halfway.Identifications).Result);
        Assert.Equal(100, Assert.Single(PartyPreparation.Interruptions(halfway, new(["scholar"], []))).SilverAlreadySpent);
        var interrupted = Delve(halfway, Quarry.Id, 1, "lantern", "lamp-oil");
        Assert.Equal(8, Assert.Single(interrupted.Identifications).End);
        Assert.Null(interrupted.Identifications.Single().Result);
        Assert.Equal(0, interrupted.PersonalSilver(interrupted.Progress("scholar").Person));
        var copy = JsonSerializer.Deserialize<TownState>(JsonSerializer.Serialize(halfway, Json), Json)!;
        var done = Advance(Advance(copy));
        Assert.Equal(9, Assert.Single(done.Identifications).End);
        Assert.Contains("magic", done.Identifications.Single().Result);
        Assert.Contains(done.TownStock(), i => i.Id == sword.Id);
        Assert.Equal(0, done.PersonalSilver(done.Progress("scholar").Person));
        Assert.True(Identification.Valid(done));
    }
}
