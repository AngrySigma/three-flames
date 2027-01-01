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
    [Fact]
    public void EveryStartingPairHasAnEligibleMorningWithoutAJob()
    {
        var pairs = Enumerable.Range(1, 1500)
            .Select(seed => TownFixtures.ForSearch(1, (ulong)seed).Single(a => a.Id == "scholar").Spellbook)
            .DistinctBy(b => string.Join("/", b.Order())).ToArray();
        Assert.Equal(78, pairs.Length);
        foreach (var book in pairs)
        {
            var town = Study(1, book.ToArray());
            Assert.Equal<string>(book, town.Progress("scholar").Person.Spellbook);
            string prepared = Assert.Single(SpellPreparation.Prepared(town, "scholar"));
            Assert.Contains(prepared, book);
            Assert.NotEqual("Identify", prepared);
        }
        Assert.Empty(Study(6, "Dispel Magic", "Water Breathing").PreparedSpells);
    }

    private static DungeonSite Scene(params DungeonStage[] stages) =>
        AtEntrance(stages[0].Id) with { Stages = [.. stages], Pickups = [] };

    [Fact]
    public void ChecksDoNotRefreshOrChooseFromHiddenProperties()
    {
        DungeonSite Site(bool magic) => Scene(
            new DungeonStage("first", [new("touch", 1, 0, new([], "second"))])
                { Inspections = [new("cup", "the cup", magic), new("door", "the door")] },
            new DungeonStage("second", [new("leave", 1, 0, new([]))])
                { Inspections = [new("door", "the door"), new("board", "the board", true), new("bell", "the bell")] });
        var town = Study(1, "Detect Magic") with { Dungeon = Site(true) };
        var result = Enumerable.Range(1, 40).Select(n => (Seed: (ulong)n, Run: Delve(town, Quarry.Id, (ulong)n, "lantern", "lamp-oil")))
            .First(x => x.Run.Expeditions.Single().Main!.Log.Count(o => o.Subject?.StartsWith("magic-") == true) == 3 &&
                !x.Run.Expeditions.Single().Main!.Log.Any(o => o.Subject == "magic-bell"));
        var trip = result.Run.Expeditions.Single();
        Assert.Empty(result.Run.PreparedSpells);
        Assert.Single(trip.Decisions, d => d.Selection.Action == "Detect Magic");
        Assert.Single(trip.Main!.Log, o => o.Subject == "magic-door");
        var other = Delve(town with { Dungeon = Site(false) }, Quarry.Id, result.Seed, "lantern", "lamp-oil").Expeditions.Single();
        Assert.Equal(JsonSerializer.Serialize(trip.Decisions), JsonSerializer.Serialize(other.Decisions));
        Assert.Contains(other.Main!.Log, o => o.Subject == "magic-cup" && o.DungeonText!.Contains("no magic"));
        Assert.Contains(trip.Main.Log, o => o.Subject == "magic-cup" && o.DungeonText!.Contains("detected magic"));
        Assert.DoesNotContain(trip.Main.Log, o => o.Subject == "magic-bell");
        Assert.Equal("Detect Magic", Delve(town, Quarry.Id, 1).PreparedSpells["scholar"]);
    }

    [Fact]
    public void BoardNeedsAWholeTargetAndTheFinalLitTurnCounts()
    {
        var site = JsonSerializer.Deserialize<DungeonSite>(File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "content/dungeons/wiesen.json")), Json)!;
        Assert.True(site.IsValid());
        var stage = site.Stages.Single(s => s.Id == "wiesen-beam-stage");
        var grow = stage.Options.Single(o => o.Spell == "Enlarge");
        var bad = stage with { Options = stage.Options.Replace(grow, grow with { WholeTarget = "hinge" }) };
        Assert.False((site with { Stages = site.Stages.Replace(stage, bad) }).IsValid());
        var delay = new DungeonStage("delay", [new("wait", 1, 5, new([], stage.Id))]);
        var encounter = Scene(delay, stage with { Options = [grow with { Emergency = true }] }) with { Flags = site.Flags, Cues = site.Cues };
        var town = Study(1, "Enlarge") with { Dungeon = encounter };
        var run = Delve(town, Quarry.Id, 1, "torch");
        Assert.Contains("wiesen-beam-safe", run.Expeditions.Single().DungeonDelve!.World.Flags);
        Assert.Empty(run.PreparedSpells);
        var noStudy = Delve(town with { PreparedSpells = town.PreparedSpells.Clear() }, Quarry.Id, 1, "torch");
        Assert.DoesNotContain("wiesen-beam-safe", noStudy.Expeditions.Single().DungeonDelve!.World.Flags);
    }

    [Theory]
    [InlineData("Spider Climb", 1)]
    [InlineData("Comprehend Languages", 1)]
    [InlineData("Web", 3)]
    [InlineData("Invisibility", 3)]
    [InlineData("Fly", 5)]
    public void AuthoredOptionBindsAndPaysOnce(string spell, int level)
    {
        var action = Quarry.Stages.SelectMany(s => s.Options).Single(o => o.Spell == spell);
        var open = new DungeonStage("contact", [new("open", 1, 0,
            new([new("set-flag", "ktt-frame-dropped")], "choose"))]);
        var town = Study(level, spell) with { Dungeon = Scene(open, new("choose", [action])) with { Pickups = Quarry.Pickups } };
        var run = Delve(town, Quarry.Id, 2, "lantern", "lamp-oil");
        Assert.Single(run.Expeditions.Single().Decisions, d => d.Selection.Action == spell);
        Assert.Equal(level == 1 ? 0 : Math.Max(0, SpellPreparation.Slots(town.Progress("scholar").Person,
            WizardResearch.SpellLevel(spell)) - 1), SpellPreparation.Prepared(run, "scholar").Length);
    }

    [Fact]
    public void DiscLandsAfterSixTurnsWithOneCopyOfTheCargo()
    {
        var scene = Scene(new("heavy", [new("lift", 1, 0, new([new("take", "parcel")], "delay"))]),
            new("delay", [new("hold", 1, 6, new([]))])) with
        { Pickups = [new("parcel", "the parcel", Quarry.Approach.To, 60)] };
        var town = Study(1, "Floating Disc") with { Dungeon = scene };
        var run = Delve(town, Quarry.Id, 3, "lantern", "lamp-oil", "pole", "torch", "torch@2");
        var trip = run.Expeditions.Single();
        Assert.Empty(run.PreparedSpells);
        Assert.Equal(6, Assert.Single(trip.Decisions, d => d.Context == "DungeonDisc:parcel").ExplorationTurn);
        var parcel = Assert.Single(trip.DungeonDelve!.World.Objects);
        Assert.Equal(parcel.Room == null ? 1 : 0, trip.Main!.Members.Single().Loot.Length);
    }

    [Fact]
    public void ObserverTakesTheRemainingInspectionsAndTheMainGroupCannotBorrowThem()
    {
        var scene = Scene(
            new DungeonStage("before", [new("split", 1, 0,
                new([new("leave-observer", Quarry.Approach.To)], "after"))])
                { Inspections = [new("hinge", "the hinge")] },
            new DungeonStage("after", [new("move", 1, 0, new([]))])
                { Inspections = [new("gem", "the gem", true)] });
        var town = Study(1, "Detect Magic") with { Dungeon = scene };
        var fighter = TownFixtures.Applicants.Single(p => p.Id == "fighter");
        town = town with
        {
            ApplicantProfiles = town.ApplicantProfiles.Add("fighter", fighter),
            Negotiations = town.Negotiations.Add("fighter", new(12, 10, OfferTerms.Improved))
        };
        var group = new TravelGroup(Activity.Delve, 1, [
            new("fighter", new(4, 4, 4, 4, true), ["lantern", "lamp-oil"]),
            new("scholar", new(4, 4, 4, 4, true), [])], []);
        var trip = new Expedition(new(3, Quarry.Id, ExpeditionOrder.Explore, ["fighter", "scholar"], [], []),
            group, null, 1, []);
        var result = Enumerable.Range(1, 20).Select(n => Advance(town with
            { Expeditions = [trip with { RandomState = (ulong)n }] })).First(r => r.PreparedSpells.IsEmpty);
        var split = result.Expeditions.Single();
        Assert.Equal("scholar", split.Fugitive!.Members.Single().Id);
        Assert.Contains(split.Fugitive.Log, o => o.Subject == "magic-hinge");
        Assert.Contains(split.Main!.Log, o => o.Subject == "magic-hinge");
        Assert.DoesNotContain(split.Main.Log, o => o.Subject == "magic-gem");
        Assert.DoesNotContain(split.Fugitive.Log, o => o.Subject == "magic-gem");
    }

    [Fact]
    public void ThePickerCanResistCharmAndBothOutcomesPayTheSlot()
    {
        var table = JsonSerializer.Deserialize<QuarryWanderingTable>(File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "thuins-old-quarry-wandering.json")), Json)!;
        var picker = table.Results.Single(r => r.Outcome == "picker");
        var town = Study(1, "Charm Person") with { AuthoredQuarry = Thuins with
            { WanderingTable = table with { Gate = new(1, 1), Results = [picker] } } };
        var cast = Enumerable.Range(1, 80).Select(n => Delve(town, Thuins.Id, (ulong)n, "lantern", "lamp-oil"))
            .Where(t => t.PreparedSpells.IsEmpty).Select(t => t.Expeditions.Single()).ToArray();
        Assert.Contains(cast, t => t.Main!.Log.Any(o => o.DungeonText?.Contains("resisted") == true));
        Assert.Contains(cast, t => t.Decisions.Any(d => d.Context == picker.Id &&
            d.Selection.EligibleActions.Any(a => a.Id == "ExchangeWords" && a.Contributions.Any(c => c.Weight == 8))));
    }

    [Fact]
    public void FaerieFireSuppliesOnlyOneExplorationTurn()
    {
        var town = Study(1, "Faerie Fire") with
            { Dungeon = Scene(new DungeonStage("wait", [new("linger", 1, 2, new([]))])) };
        var result = Delve(town, Quarry.Id, 1);
        var turns = result.Expeditions.Single().DungeonDelve!.Turns;
        Assert.Equal("Faerie Fire", turns[0].LightSource);
        Assert.Equal(0, turns[0].LightRemaining);
        Assert.Null(turns[1].LightSource);
        Assert.Empty(result.PreparedSpells);
    }

    [Theory]
    [InlineData("Shield")]
    [InlineData("Faerie Fire")]
    [InlineData("Enlarge")]
    public void CombatSupportSpendsOneCopyOnAnUninterruptedRound(string spell)
    {
        var foe = new DungeonOpponent("ktt-fox", "a guard", 1, 0, 12, 30, 0, 1, 12);
        var town = Study(1, spell) with { Dungeon = AtEntrance("ktt-fox-fight-stage") with { Opponents = [foe] } };
        var run = Enumerable.Range(1, 50).Select(n => Delve(town, Quarry.Id, (ulong)n, "lantern", "lamp-oil"))
            .First(r => r.PreparedSpells.IsEmpty);
        Assert.Single(run.Expeditions.Single().Main!.Log, o => o.DungeonText?.Contains("cast " + spell) == true);
    }
}
