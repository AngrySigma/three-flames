using System.Linq;
using Tavern.Application;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class JournalProseTests
{
    [Fact]
    public void SurveyKeepsItsOutcomeAndDistinctIdenticalCuesRemainVisible()
    {
        const string text = "A shelf along the wall.";
        var report = new ReturnReport(6, false, [], [],
        [
            new(5, "DungeonCue", "room", Subject: "edge-cue") { DungeonText = text },
            new(5, "DungeonPassageMapped", "room", Subject: "edge") { DungeonText = text },
            new(5, "DungeonCue", "room", Subject: "cup-a") { DungeonText = text },
            new(5, "DungeonCue", "room", Subject: "cup-b") { DungeonText = text },
            new(5, "DungeonPassageMapped", "room", Subject: "another") { DungeonText = text }
        ]);
        var view = GameSession.New().GetView() with
        {
            Library = [new(3, Expedition.Quarry, ExpeditionOrder.Explore, [], [report], [])]
        };
        var watch = JournalProse.Render(view, new(3, 0))!.Days.Single().Watches.Single();
        Assert.Equal(new[] { text, "We marked the passage on our map.", text, text, text }, watch.Lines.ToArray());
        Assert.Equal(text, report.Log[1].DungeonText);
    }

    [Fact]
    public void TreasureLoadsKeepTheirIndividualValuesAndIgnoreUsableGoods()
    {
        var carrier = new Traveller("porter", new(4, 4, 0, 0, true), [])
        {
            Loot = [new("pool", LootKind.Valuable, 70), new("team", LootKind.Jewels, 202),
                new("stairs", LootKind.Coins, 216), new("grimoire", LootKind.Book, 50),
                new("tray", LootKind.Equipment, 0), new("sword", LootKind.MagicSword, 240),
                new("journal", LootKind.Journal, 0)]
        };
        var town = TownState.New(1);
        Assert.Equal("treasure", TreasureLoad.ArtKey);
        Assert.Equal(LoadKind.Ordinary, TownFixtures.Treasure.Load);
        Assert.All(carrier.Loot.Take(3), item => Assert.Same(TownFixtures.Treasure, item.CarriedItem(town)));
        Assert.All(carrier.Loot.Skip(3), item => Assert.Equal(item.Id, item.CarriedItem(town).Id));
        var loads = TreasureLoad.From(new(6, false, [carrier], [], [])).ToArray();
        Assert.Equal(new[] { "pool", "team", "stairs" }, loads.Select(x => x.Id));
        Assert.Equal(new[] { 70, 202, 216 }, loads.Select(x => x.Sechser));
        Assert.Equal("Treasure · 21 Gulden 6 Sechser", loads.Last().Label);
    }

    [Theory]
    [InlineData("lantern@2", "We angled the lantern’s light across the scrape beneath the shelf.")]
    [InlineData("torch@2", "We angled the torchlight across the scrape beneath the shelf.")]
    [InlineData(null, "We angled our light across the scrape beneath the shelf.")]
    [InlineData("unknown", "We angled our light across the scrape beneath the shelf.")]
    public void TallyScrapeUsesTheWitnessedLightSource(string? source, string expected)
    {
        var report = new ReturnReport(6, false, [], [],
            [new(5, "RakedTallyScrape", "thuins-tally-recess", Subject: source)]);
        var view = GameSession.New().GetView() with
        {
            Library = [new(3, Expedition.Quarry, ExpeditionOrder.Explore, [], [report], [])]
        };

        var watch = Assert.Single(Assert.Single(JournalProse.Render(view, new(3, 0))!.Days).Watches);
        Assert.Equal(expected, Assert.Single(watch.Lines));
    }

    [Fact]
    public void OptionalDetailsAndUnknownEventsRemainInTheirWitnessOrder()
    {
        var view = GameSession.New().GetView();
        const string bay = "thuins-loading-bay";
        var report = new ReturnReport(6, false, [], [],
        [
            new(5, "MetBayDog", bay),
            new(5, "DogSurprisedParty", bay),
            new(5, "DogSurprisedParty", bay, Value: 1),
            new(5, "WolfBite", "quarry-fork", "missing-name", Value: -3),
            new(5, "FutureAction", bay, "missing-name", Subject: "internal-id", Value: 99),
            new(5, "LitTorch", bay),
            new(5, "PackedCoins", bay, Subject: "unknown-coins", Value: 12),
            new(5, "DispatchedToSearch", "town", Value: 1),
            new(5, "SurrenderTerms", "quarry-holding-room", Subject: "Lay down arms!"),
            new(5, "Captured", "quarry-holding-room", Actor: "missing-name", Subject: "quarry-cultists"),
            new(5, "LitLantern", bay),
            new(5, "ReachedRoom", bay),
            new(5, "MappedPassage", bay),
            new(5, "ExposedStash", bay),
            new(5, "PackedCoins", bay, Subject: "thuins-haulers-pay"),
            .. Enumerable.Repeat(new Observation(5, "ReachedBlindEnd", bay), 12)
        ]);
        view = view with
        {
            Library = [new(1, Expedition.Quarry, ExpeditionOrder.Explore, [], [], []),
                new(2, Expedition.Quarry, ExpeditionOrder.Explore, [], [report], [])]
        };
        var watch = Assert.Single(Assert.Single(JournalProse.Render(view, new(2, 0))!.Days).Watches);
        Assert.Equal(5, watch.Time.Tick);
        Assert.Equal(report.Log.Length, watch.Lines.Length);
        Assert.Contains("dog", watch.Lines[0]);
        Assert.DoesNotContain("feet", watch.Lines[0]);
        Assert.Contains("surprise", watch.Lines[1]);
        Assert.DoesNotContain("feet", watch.Lines[1]);
        Assert.Contains("1 foot.", watch.Lines[2]);
        Assert.Contains("wolf", watch.Lines[3]);
        Assert.DoesNotMatch("[0-9]", watch.Lines[3]);
        Assert.Equal("An entry for this watch is unavailable.", watch.Lines[4]);
        Assert.Contains("torch", watch.Lines[5]);
        Assert.Equal("We packed 1 Gulden 2 Sechser in coins.", watch.Lines[6]);
        Assert.Contains("Day 1, Afternoon", watch.Lines[7]);
        Assert.Equal("They called out their terms. “Lay down arms!”", watch.Lines[8]);
        Assert.Contains("captive", watch.Lines[9]);
        Assert.Equal("We lit the lantern.", watch.Lines[10]);
        Assert.Equal("We reached the next part of the quarry.", watch.Lines[11]);
        Assert.Equal("The passage went on our map.", watch.Lines[12]);
        Assert.Equal("We uncovered the tally stash.", watch.Lines[13]);
        Assert.Equal("We packed the pay pouch.", watch.Lines[14]);
        Assert.Equal(2, watch.Lines.Skip(15).Distinct().Count());
        Assert.Equal(watch.Lines.AsEnumerable(),
            Assert.Single(Assert.Single(JournalProse.Render(view, new(2, 0))!.Days).Watches).Lines.AsEnumerable());
    }
}
