using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Tavern.Application;
using Tavern.Core.Expeditions;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class AuthoredQuarryTests : IDisposable
{
    private const string Destination = "thuins-old-quarry";
    private static readonly PartyDraft Draft = new(["fighter", "cleric", "archer", "specialist"], ["lantern"]) { SupplyQuantities = [new("lamp-oil", 1)] };
    private static readonly string SitePack = Path.Combine(AppContext.BaseDirectory, "thuins-old-quarry.json");
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("authored-quarry-");
    private string Save => Path.Combine(directory.FullName, "town.json");
    private string Copy => Path.Combine(directory.FullName, "copy.json");

    [Fact]
    public async Task GatherThenReturnPayAndStashAcrossIndependentSaveBoundaries()
    {
        string pack = Path.Combine(directory.FullName, "content.json");
        File.Copy(SitePack, pack);
        var game = GameSession.NewWithContent(pack, Save, seed: 4);
        Assert.Equal(new[] { "small-site", "old-quarry" }, game.GetView().Destinations.Select(d => d.Id));
        Assert.False((await game.CommitAsync(new Dispatch(0, Draft, Destination, ExpeditionOrder.Explore))).Committed);
        Assert.Equal("Unknown destination.", game.PreviewParty(Draft, Destination).Error);
        Assert.Empty(game.GetView().Rumours);
        var openingMap = game.GetView().RegionalMap;
        Assert.Equal("sterzing-basin", openingMap.MapId);
        Assert.Equal(new[] { "sterzing" }, openingMap.WaypointIds);
        Assert.Empty(openingMap.Connections);
        Assert.Empty(openingMap.Destinations);
        Assert.Empty(openingMap.Routes);
        File.Delete(pack);
        game = GameSession.Load(Save);
        var opening = await Commit(game, new GatherRumours(0));
        Assert.Equal((TownOutcome.RumoursGathered, 1), (opening.Outcome, opening.View.Time.Tick));
        Assert.Contains(opening.View.Rumours, r => r.Hearing is { Id: "thuins-haulers-rumour", Repeat: false });
        var learnedMap = opening.View.RegionalMap;
        Assert.Equal(new[] { "sterzing", "thuins-fork", "thuins-quarry" }, learnedMap.WaypointIds);
        Assert.Equal(new RegionalDestinationView(Destination, "Thuins Old Quarry", "thuins-quarry"),
            Assert.Single(learnedMap.Destinations));
        var route = Assert.Single(learnedMap.Routes);
        Assert.Equal(("thuins-quarry-approach", Destination), (route.Id, route.DestinationId));
        Assert.Equal(new[] { "sterzing--thuins-fork", "thuins-fork--thuins-quarry" }, route.ConnectionIds);
        Assert.Equal(new[]
        {
            new RegionalConnectionView(route.ConnectionIds[0], "sterzing", "thuins-fork", RegionalConnectionKnowledge.Rumoured),
            new RegionalConnectionView(route.ConnectionIds[1], "thuins-fork", "thuins-quarry", RegionalConnectionKnowledge.Rumoured)
        }, learnedMap.Connections.ToArray());
        var learned = Knowledge(game);
        Assert.Equal(new MapAnchor("sterzing-stage-a", 835, 720, 1769, 1388), learned.Mouth);
        Assert.Equal(new AuthoredApproach("thuins-quarry-approach", "sterzing", "thuins-mouth", 1, 1, 0), learned.Approach);
        Assert.Contains("thuins-mouth", opening.View.KnownLocations);
        Assert.Contains("thuins-quarry-approach", opening.View.KnownLocations);
        Assert.False(learned.ReportedClearBay);
        Assert.False(learned.ReportedExposedStash);
        Assert.Empty(learned.PublishedTags);
        Assert.Empty(learned.SurveyedPassages);

        await Hire(game);
        await Commit(game, new StartExpeditionPreparation(2));
        var departure = game.PreviewParty(Draft, Destination);
        Assert.Equal(6L, departure.ExpectedReturnTick);
        Assert.Equal(205, departure.CostKreuzer);
        Assert.Equal(24, departure.Party!.LightTurns);
        await Commit(game, Send(2));
        await PassTo(game, 4);
        Assert.Null(game.GetDeveloperQuarryDelve(3));
        await game.SaveCopyAsync(Copy);

        ReportReference journalReference = new(3, 0);
        string? publishedJournal = null;
        foreach (var replay in new[] { game, GameSession.Load(Copy) })
        {
            await PassTo(replay, 5);
            Assert.Empty(replay.GetView().Library[0].Reports);
            Assert.Equal(learnedMap.Connections.ToArray(), replay.GetView().RegionalMap.Connections.ToArray());
            Assert.Null(JournalProse.Render(replay.GetView(), journalReference));
            Assert.Empty(Knowledge(replay).MappedPassages);
            Assert.Empty(Knowledge(replay).PublishedTags);
            Assert.Empty(Knowledge(replay).SurveyedPassages);
            Assert.False(Knowledge(replay).ReportedExposedStash);
            var firstDelve = replay.GetDeveloperQuarryDelve(3)!;
            Assert.Equal((10, 14, 11), (firstDelve.Turns, firstDelve.RemainingLight, firstDelve.EncounterChecks));
            Assert.True(firstDelve.World.BayCleared);
            Assert.True(firstDelve.World.StashExposed);
            Assert.Equal("thuins-haulers-pay", Assert.Single(firstDelve.World.ClaimedPickups));

            var returned = await Commit(replay, new Pass(5));
            Assert.Equal((3, 6), (Assert.Single(returned.Arrivals).DepartureTick, returned.View.Time.Tick));
            Assert.Equal(learnedMap.Connections.Select(connection => connection with
                { Knowledge = RegionalConnectionKnowledge.Witnessed }).ToArray(),
                returned.View.RegionalMap.Connections.ToArray());
            var first = Assert.Single(returned.View.Library[0].Reports);
            Assert.Equal((140, 60), (first.TreasureSilver, first.Settlement.TavernSilver));
            Assert.All(first.Settlement.Awards, a => Assert.Equal((1m, 20, 35), (a.Shares, a.Silver, a.TreasureXp)));
            Assert.Equal(10, first.Settlement.Awards.Sum(a => a.CombatXp));
            Assert.Contains(first.Log, o => o is { Action: "MetBayDog", Subject: "thuins-bay-dog", Value: 20 });
            Assert.Contains(first.Log, o => o is { Action: "ExposedStash", Subject: "thuins-tally-stash", Value: 35 });
            Assert.Contains(first.Log, o => o is { Action: "TravelOut", Tick: 4 });
            Assert.Contains(first.Log, o => o is { Action: "TravelHome", Tick: 6 });
            var published = Knowledge(replay);
            Assert.True(published.ReportedClearBay);
            Assert.True(published.ReportedExposedStash);
            Assert.Equal("thuins-haulers-pay", Assert.Single(published.ReportedCoinPickups));
            Assert.Equal(3, published.MappedPassages.Length);
            Assert.Contains("thuins-fork-bay", published.MappedPassages);
            Assert.Contains(new PublishedSiteTag("thuins-bay-dog", "Feral dog", SiteTagKind.Creature, "thuins-loading-bay"), published.PublishedTags);
            Assert.Contains(published.PublishedTags, tag => tag is { Id: "thuins-loading-bay", Kind: SiteTagKind.Room });
            Assert.Contains(published.PublishedTags, tag => tag is { Id: "thuins-tally-stash", Kind: SiteTagKind.Feature });
            Assert.Contains(new SurveyedPassage("thuins-fork-bay", "thuins-cart-fork", "thuins-loading-bay"), published.SurveyedPassages);
            var journal = JournalProse.Render(returned.View, journalReference)!;
            Assert.Equal((JournalAccountKind.Main, "Thuins Old Quarry", 6), (journal.Kind, journal.Destination, journal.Arrival.Tick));
            Assert.Equal(new[] { 1, 2 }, journal.Days.Select(d => d.Number));
            Assert.Equal(new[] { 3, 4, 5, 6 }, journal.Days.SelectMany(d => d.Watches).Select(w => w.Time.Tick));
            Assert.Equal(new[] { 1, 2, 23, 2 }, journal.Days.SelectMany(d => d.Watches).Select(w => w.Lines.Length));
            var prose = journal.Days.SelectMany(d => d.Watches).SelectMany(w => w.Lines).ToArray();
            string[] expected =
            [
                "We set out from town for Thuins Old Quarry.",
                "Along the road, we made for Thuins Old Quarry.",
                "The approach brought us to the quarry mouth.",
                "We poured a flask of oil into the lantern and lit it.",
                "Next came the Cart Fork.",
                "On our map, we drew the way from the quarry mouth to the Cart Fork.",
                "A growl came from the passage to the bay.",
                "Paw prints marked the ground at the fork.",
                "We chose the right-hand passage.",
                "We reached the loading bay.",
                "The passage from the Cart Fork to the loading bay went on our map.",
                "A dog was 20 feet from us. Both sides moved at once.",
                "The dog bit Christina Auer.",
                "Christina Auer struck the dog.",
                "The dog was dead.",
                "Under the tray was the hauler’s pay pouch.",
                "Christina Auer packed the hauler’s pay pouch, with 14 Gulden in it.",
                "We reached the Cart Fork.",
                "Before going on, we took a rest.",
                "We reached the Tally Recess.",
                "The passage from the Cart Fork to the Tally Recess went on our map.",
                "Beside the tally mark, we noticed a scrape.",
                "The tally stash held 3 Gulden 5 Sechser.",
                "Our route took us to the Cart Fork.",
                "Next came the quarry mouth.",
                "We stepped outside.",
                "The road took us back toward town.",
                "We came back to town."
            ];
            Assert.Equal(expected, prose);
            Assert.All(journal.Days.SelectMany(d => d.Watches), watch =>
                Assert.DoesNotContain(Enumerable.Range(0, Math.Max(0, watch.Lines.Length - 2)),
                    i => watch.Lines.Skip(i).Take(3).All(line => line.StartsWith("We ", StringComparison.Ordinal))));
            string fighter = returned.View.Roster.Single(h => h.Person.Id == "fighter").Person.Name;
            Assert.Equal("MetBayDog", first.Log[11].Action);
            Assert.Equal("PackedCoins", first.Log[16].Action);
            var displayedName = JournalProse.Render(returned.View, journalReference, id => id == "fighter" ? "Katryne Blome" : null)!;
            Assert.Equal(prose.Select(line => line.Replace(fighter, "Katryne Blome")),
                displayedName.Days.SelectMany(d => d.Watches).SelectMany(w => w.Lines));
            string drawn = System.Text.Json.JsonSerializer.Serialize(journal);
            publishedJournal ??= drawn;
            Assert.Equal(publishedJournal, drawn);
        }
        Assert.Equal(File.ReadAllBytes(Save), File.ReadAllBytes(Copy));

        foreach (var path in new[] { Save, Copy })
        {
            game = GameSession.Load(path);
            byte[] saved = File.ReadAllBytes(path);
            Assert.Equal(publishedJournal, System.Text.Json.JsonSerializer.Serialize(JournalProse.Render(game.GetView(), journalReference)));
            Assert.Equal(6, game.GetView().Time.Tick);
            Assert.Equal(saved, File.ReadAllBytes(path));
            await Commit(game, new StartExpeditionPreparation(6));
            Assert.Single(game.GetView().Stock, item => item.Id == "lantern");
            Assert.DoesNotContain(game.GetView().Stock, item => item.SupplyId == "lamp-oil");
            var refill = game.PreviewParty(Draft, Destination);
            Assert.Equal(new SupplyPurchase("lamp-oil", 1, 25), Assert.Single(refill.SupplyPurchases));
            Assert.Equal("lamp-oil@2", Assert.Single(refill.Purchases).Item.Id);
            await Commit(game, Send(6));
            await PassTo(game, 9);
            var revisit = GameSession.Load(path);
            Assert.Empty(revisit.GetView().Library[1].Reports);
            var secondDelve = revisit.GetDeveloperQuarryDelve(7)!;
            Assert.Equal((5, 19, 5), (secondDelve.Turns, secondDelve.RemainingLight, secondDelve.EncounterChecks));
            Assert.Equal(new[] { "thuins-haulers-pay", "thuins-tally-stash" }, secondDelve.World.ClaimedPickups);
            var second = Assert.Single((await Commit(revisit, new Pass(9))).View.Library[1].Reports);
            Assert.Equal(publishedJournal, System.Text.Json.JsonSerializer.Serialize(JournalProse.Render(revisit.GetView(), journalReference)));
            Assert.Equal(35, second.TreasureSilver);
            Assert.DoesNotContain(second.Log, o => o.Action is "ExposedStash" or "SearchedTallyRecess" or "HeardDogWarning");
            Assert.Contains(second.Log, o => o is { Action: "PackedCoins", Subject: "thuins-tally-stash" });
        }
        Assert.Equal(File.ReadAllBytes(Save), File.ReadAllBytes(Copy));

        game = GameSession.Load(Save);
        await Commit(game, new StartExpeditionPreparation(10));
        await Commit(game, Send(10));
        await PassTo(game, 14);
        var third = Assert.Single(GameSession.Load(Save).GetView().Library[2].Reports);
        Assert.Equal(0, third.TreasureSilver);
        Assert.Contains(third.Log, o => o is { Action: "FoundBayClear", Subject: "thuins-bay-dog" });
        Assert.Contains(third.Log, o => o is { Action: "FoundTrayEmpty", Subject: "thuins-haulers-pay" });
    }

    [Fact]
    public async Task AdvanceWarningCanSendThePartyHomeInTwoTurns()
    {
        var game = GameSession.NewWithContent(SitePack, Save, seed: 68);
        await Commit(game, new GatherRumours(0));
        await Hire(game);
        await Commit(game, new StartExpeditionPreparation(2));
        await Commit(game, Send(2));
        await PassTo(game, 6);
        game = GameSession.Load(Save);
        var report = Assert.Single(game.GetView().Library[0].Reports);
        Assert.Equal(0, report.TreasureSilver);
        Assert.Contains(report.Log, o => o.Action == "HeardDogWarning");
        Assert.Contains(report.Log, o => o.Action == "TurnedBack");
        Assert.DoesNotContain(report.Log, o => o.Location == "thuins-loading-bay");
        var delve = game.GetDeveloperQuarryDelve(3)!;
        Assert.Equal((2, 22, 2), (delve.Turns, delve.RemainingLight, delve.EncounterChecks));
        Assert.False(delve.World.BayCleared);
        Assert.False(delve.World.StashExposed);
        Assert.Equal("Home", Assert.Single(game.GetDeveloperDecisions(3)).Selection.Action);
    }

    [Fact]
    public async Task RepeatedAndEmptyRumourSearchesUseOneWatchEach()
    {
        var game = GameSession.NewWithContent(SitePack, Save, seed: 4);
        await Commit(game, new GatherRumours(0));
        var gossip = Assert.Single((await Commit(game, new GatherRumours(1))).View.Rumours.Where(r => r.Hearing.Tick == 2));
        Assert.Equal(new RumourHearing(2, "sterzing-market-gossip", false, false), gossip.Hearing);
        game = GameSession.Load(Save);
        var repeat = (await Commit(game, new GatherRumours(2))).View.Rumours.Where(r => r.Hearing.Tick == 3).ToArray();
        Assert.Equal(2, repeat.Length);
        Assert.All(repeat, r => Assert.Equal(new RumourHearing(3, "thuins-haulers-rumour", true, true), r.Hearing));
        var beforeEmpty = await Commit(game, new GatherRumours(3));
        var empty = await Commit(game, new GatherRumours(4));
        Assert.Equal(5, empty.View.Time.Tick);
        Assert.Equal(beforeEmpty.View.Rumours.Length, empty.View.Rumours.Length);
    }

    [Fact]
    public void InvalidContentDoesNotCreateASave()
    {
        var pack = JsonNode.Parse(File.ReadAllText(SitePack))!;
        pack["approach"]!["to"] = "elsewhere";
        string path = Path.Combine(directory.FullName, "invalid.json");
        File.WriteAllText(path, pack.ToJsonString());
        Assert.Throws<InvalidDataException>(() => GameSession.NewWithContent(path, Save));
        Assert.False(File.Exists(Save));
    }

    private static QuarrySiteKnowledge Knowledge(GameSession game) =>
        game.GetView().Destinations.Single(d => d.Id == Destination).SiteKnowledge!;

    private static Dispatch Send(int tick) => new(tick, Draft, Destination, ExpeditionOrder.Explore);

    private static async Task Hire(GameSession game)
    {
        await Commit(game, new StartRecruitment(1));
        foreach (string member in Draft.MemberIds)
            Assert.Equal(TownOutcome.Hired, (await Commit(game, new Offer(1, member, OfferTerms.Improved))).Outcome);
        await Commit(game, new FinishRecruitment(1));
    }

    private static async Task PassTo(GameSession game, int tick)
    {
        while (game.GetView().Time.Tick < tick) await Commit(game, new Pass(game.GetView().Time.Tick));
    }

    private static async Task<CommandResult> Commit(GameSession game, TownCommand command)
    {
        var result = await game.CommitAsync(command);
        Assert.True(result.Committed, result.Error);
        return result;
    }

    public void Dispose() => directory.Delete(true);
}
