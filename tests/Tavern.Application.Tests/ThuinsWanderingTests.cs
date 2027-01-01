using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Tavern.Application;
using Tavern.Core.Expeditions;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class ThuinsWanderingTests : IDisposable
{
    private const string Site = "thuins-old-quarry";
    private const string Ticket = "ThuinsWanderingTicket";
    private const string LanternSearch = "We angled the lantern’s light across the scrape beneath the shelf.";
    private static readonly string Pack = Path.Combine(AppContext.BaseDirectory, Site + ".json");
    private static readonly string Sidecar = Path.Combine(AppContext.BaseDirectory, Site + "-wandering.json");
    private static readonly ImmutableArray<string> Crew = ["fighter", "cleric", "archer", "specialist"];
    private readonly DirectoryInfo scratch = Directory.CreateTempSubdirectory("thuins-wandering-");
    private string PathFor(string file) => Path.Combine(scratch.FullName, file + ".json");

    [Fact]
    public async Task LitWarnedBayMeetingsIncludeBothAmbushAndOrdinaryExchange()
    {
        var faces = new System.Collections.Generic.HashSet<int>();
        for (ulong seed = 1; seed <= 600 && faces.Count < 6; seed++)
        {
            var game = GameSession.NewWithContent(Pack, seed: seed, wanderingPath: Sidecar);
            await Commit(game, new GatherRumours(0));
            await Commit(game, new StartRecruitment(1));
            foreach (string id in Crew) await Commit(game, new Offer(1, id, OfferTerms.Improved));
            if ((await Commit(game, new FinishRecruitment(1))).View.Roster.Length != 4) continue;
            if (!game.GetView().Destinations.Any(d => d.Id == Site)) continue;
            await DispatchParty(game, ["lantern"]);
            for (int i = 3; i <= 5; i++) await Commit(game, new Pass(i));
            var meeting = game.GetView().Library[0].Reports.SelectMany(r => r.Log)
                .FirstOrDefault(o => o.Opening != null && o.Value == 20);
            if (meeting?.Opening is not { } opening) continue;
            faces.Add(opening.Awareness);
            Assert.True(opening.Valid);
            Assert.Equal(opening.Ambush ? "DogSurprisedParty" : "MetBayDog", meeting.Action);
        }
        Assert.Equal(6, faces.Count);
    }

    [Fact]
    public async Task WeightedFirstHaulPublishesOnlyOnReturnAndReplaysWithoutEitherContentFile()
    {
        string pack = PathFor("pack"), sidecar = PathFor("wandering"), save = PathFor("town"), copy = PathFor("copy");
        File.Copy(Pack, pack);
        File.Copy(Sidecar, sidecar);
        var game = GameSession.NewWithContent(pack, save, seed: 11948, wanderingPath: sidecar);
        await Hire(game);
        await DispatchParty(game, ["lantern"]);
        await Commit(game, new Pass(3));
        await game.SaveCopyAsync(copy);
        File.Delete(pack);
        File.Delete(sidecar);

        foreach (var branch in new[] { game, GameSession.Load(copy) })
        {
            await Commit(branch, new Pass(4));
            Assert.Empty(branch.GetView().Library[0].Reports);
            Assert.Null(JournalProse.Render(branch.GetView(), new(3, 0)));
            var delve = branch.GetDeveloperQuarryDelve(3)!;
            Assert.Equal((10, 11, 14), (delve.Turns, delve.EncounterChecks, delve.RemainingLight));
            Assert.True(delve.World.StashExposed);
            var tickets = branch.GetDeveloperDecisions(3).Where(d => d.Context == Ticket).ToArray();
            Assert.All(tickets, d => Assert.Equal(new[] { 4, 3, 2, 1, 1, 1 }, d.Selection.EligibleActions.Select(a => a.BaseWeight)));
            Assert.Contains(tickets, d => d.Selection.Action == "thuins-quiet");

            var view = (await Commit(branch, new Pass(5))).View;
            var report = Assert.Single(view.Library[0].Reports);
            Assert.Equal(140, report.TreasureSilver);
            Assert.Equal(new[] { "SawFallingGrit", "WatchedQuarryBats", "SawQuarryMouse" },
                report.Log.Where(o => o.WanderingCue != null).Select(o => o.Action));
            Assert.Contains(report.Log, o => o is { Action: "SawFallingGrit", Location: "thuins-fork-bay", Mapped: false });
            Assert.Contains(report.Log, o => o is { Action: "RakedTallyScrape", Subject: "lantern" });
            var lines = JournalProse.Render(view, new(3, 0))!.Days.SelectMany(d => d.Watches).SelectMany(w => w.Lines).ToArray();
            Assert.Contains("Small bats passed overhead. They came out of a seam in the ceiling.", lines);
            int searchIndex = report.Log.IndexOf(report.Log.Single(o => o.Action == "RakedTallyScrape"));
            Assert.Equal(LanternSearch, lines[searchIndex]);
            Assert.Equal("ExposedStash", report.Log[searchIndex + 1].Action);
        }
        Assert.Equal(File.ReadAllBytes(save), File.ReadAllBytes(copy));
        Assert.Equal(6, GameSession.Load(save).GetView().Time.Tick);
    }

    [Theory]
    [InlineData(5915, "SpokeToSpoilPicker")]
    [InlineData(6738, "SpokeToSpoilPicker")]
    [InlineData(9440, "PassedSpoilPicker")]
    [InlineData(4128, "SawBayMarten")]
    public async Task MappedBayRevisitTakesFourMovesAndReportsOnlyChosenResponses(int seed, string expected)
    {
        var game = GameSession.NewWithContent(Pack, seed: (ulong)seed, wanderingPath: Sidecar);
        await Hire(game);
        await DispatchParty(game, ["lantern"]);
        Assert.Equal(140, (await Return(game)).TreasureSilver);
        await DispatchParty(game, ["lantern"], new(ExpeditionGoal.GetTheGold));
        var report = await Return(game);
        var delve = game.GetDeveloperQuarryDelve(7)!;
        Assert.Equal((4, 4, 20, 0), (delve.Turns, delve.EncounterChecks, delve.RemainingLight, report.TreasureSilver));
        Assert.Contains(report.Log, o => o.Action == "FoundTrayEmpty");
        var cue = Assert.Single(report.Log.Where(o => o.WanderingCue != null));
        Assert.Equal(expected, cue.Action);
        if (expected == "SawBayMarten")
        {
            Assert.Equal("thuins-loading-bay", cue.Location);
            return;
        }
        Assert.Equal("thuins-mouth", cue.Location);
        Assert.Equal(expected == "SpokeToSpoilPicker", cue.WanderingCue!.Contains("wedges", StringComparison.Ordinal));
        var response = Assert.Single(game.GetDeveloperDecisions(7).Where(d => d.Context == "thuins-spoil-picker"));
        Assert.Equal(new[] { 7, 3 }, response.Selection.EligibleActions.Select(a => a.BaseWeight));
    }

    [Fact]
    public async Task ReturningToMappedStashRecoversTheSeparatePurseAndChecksWanderingOnThePickupTurn()
    {
        var game = GameSession.NewWithContent(Pack, seed: 15, wanderingPath: Sidecar);
        await Hire(game);
        await DispatchParty(game, ["lantern"]);
        var first = await Return(game);
        Assert.Equal(140, first.TreasureSilver);
        // The occupied-at-start bay suppresses marten and the repeated bat ticket gives no extra cue.
        Assert.Equal(new[] { "thuins-bay-marten", "thuins-roost-bats", "thuins-roost-bats" },
            game.GetDeveloperDecisions(3).Where(d => d.Context == Ticket).Select(d => d.Selection.Action));
        Assert.Equal("WatchedQuarryBats", Assert.Single(first.Log.Where(o => o.WanderingCue != null)).Action);
        await DispatchParty(game, ["lantern"]);
        var report = await Return(game);
        var delve = game.GetDeveloperQuarryDelve(7)!;
        Assert.Equal((5, 5, 19, 35), (delve.Turns, delve.EncounterChecks, delve.RemainingLight, report.TreasureSilver));
        Assert.Equal(new[] { "thuins-haulers-pay", "thuins-tally-stash" }, delve.World.ClaimedPickups);
        Assert.DoesNotContain(report.Log, o => o.Action == "RakedTallyScrape");
        Assert.Contains(report.Log, o => o is { Action: "SawQuarryMouse", Location: "thuins-tally-recess" });
    }

    [Fact]
    public async Task APartyCanExchangeNewsWithTheSpoilPickerInDarkness()
    {
        var game = GameSession.NewWithContent(Pack, seed: 5368, wanderingPath: Sidecar);
        await Hire(game);
        await DispatchParty(game, []);
        var report = await Return(game);
        Assert.Equal(0, game.GetDeveloperQuarryDelve(3)!.RemainingLight);
        var talk = Assert.Single(report.Log, o => o.Action == "SpokeToSpoilPicker");
        Assert.Contains("wedges", talk.WanderingCue);
        Assert.Equal("ExchangeWords", Assert.Single(game.GetDeveloperDecisions(3),
            d => d.Context == "thuins-spoil-picker").Selection.Action);
    }

    [Fact]
    public async Task DarkRetreatReportsSoundAndLeavesItsUnchartedPassagesUnmapped()
    {
        var game = GameSession.NewWithContent(Pack, seed: 10509, wanderingPath: Sidecar);
        await Hire(game);
        await game.SaveCopyAsync(PathFor("dark"));
        game = ScriptedCrew.WithQuirks(PathFor("dark"), ("archer", Personality.LightTouch));
        await DispatchParty(game, []);
        var report = await Return(game);
        var delve = game.GetDeveloperQuarryDelve(3)!;
        Assert.Equal((4, 4, 0), (delve.Turns, delve.EncounterChecks, delve.RemainingLight));
        Assert.Empty(delve.MappedPassages);
        Assert.Contains(report.Log, o => o.Action == "TurnedBack");
        Assert.Collection(report.Log.Where(o => o.WanderingCue != null),
            mouse => Assert.Equal(("HeardQuarryMouse", "thuins-mouth-fork", "We heard a squeak and a scamper."),
                (mouse.Action, mouse.Location, mouse.WanderingCue)),
            bats => Assert.Equal(("HeardQuarryBats", "thuins-cart-fork", "We heard wingbeats overhead."),
                (bats.Action, bats.Location, bats.WanderingCue)));
    }

    [Fact]
    public async Task BatTicketInAnUnfinishedPassageDoesNotConsumeTheEncounterAtTheFork()
    {
        var game = GameSession.NewWithContent(Pack, seed: 1705, wanderingPath: Sidecar);
        await Hire(game);
        await DispatchParty(game, []);
        var report = await Return(game);
        Assert.Equal(new long[] { 8, 8 },
            game.GetDeveloperDecisions(3).Where(d => d.Context == Ticket).Select(d => d.Selection.Roll));
        var cue = Assert.Single(report.Log.Where(o => o.WanderingCue != null));
        Assert.Equal(("HeardQuarryBats", "thuins-cart-fork"), (cue.Action, cue.Location));
    }

    [Fact]
    public async Task DogNoiseAddsOneCheckAndFailedLitSearchLeavesStashHidden()
    {
        var game = GameSession.NewWithContent(Pack, seed: 3933, wanderingPath: Sidecar);
        await Hire(game);
        await DispatchParty(game, ["lantern"]);
        var report = await Return(game);
        var delve = game.GetDeveloperQuarryDelve(3)!;
        Assert.Equal((10, 11, 14), (delve.Turns, delve.EncounterChecks, delve.RemainingLight));
        Assert.False(delve.World.StashExposed);
        var grit = Assert.Single(report.Log.Where(o => o.Action == "SawFallingGrit"));
        Assert.Equal("DogSlain", report.Log[report.Log.IndexOf(grit) - 1].Action);
        var search = Assert.Single(report.Log.Where(o => o.Action == "RakedTallyScrape"));
        int searchIndex = report.Log.IndexOf(search);
        Assert.Equal("SearchedTallyRecess", report.Log[searchIndex + 1].Action);
        var lines = JournalProse.Render(game.GetView(), new(3, 0))!.Days.SelectMany(d => d.Watches).SelectMany(w => w.Lines).ToArray();
        Assert.Equal(LanternSearch, lines[searchIndex]);
    }

    [Fact]
    public async Task EditedGateAndWeightsReachTheDelveAfterReload()
    {
        var node = JsonNode.Parse(File.ReadAllText(Sidecar))!;
        node["gate"]!["faces"] = 1;
        var picker = node["results"]![4]!;
        picker["weight"] = 10000;
        picker["responses"]![0]!["weight"] = 1;
        picker["responses"]![1]!["weight"] = 5;
        File.WriteAllText(PathFor("edited"), node.ToJsonString());

        var game = GameSession.NewWithContent(Pack, seed: 11948, wanderingPath: PathFor("edited"));
        await Hire(game);
        await game.SaveCopyAsync(PathFor("town"));
        File.Delete(PathFor("edited"));
        game = GameSession.Load(PathFor("town"));
        await DispatchParty(game, ["lantern"]);
        await Return(game);

        var decisions = game.GetDeveloperDecisions(3);
        var tickets = decisions.Where(d => d.Context == Ticket).ToArray();
        Assert.Equal(game.GetDeveloperQuarryDelve(3)!.EncounterChecks, tickets.Length);
        Assert.All(tickets, d => Assert.Equal(10000, d.Selection.EligibleActions[4].BaseWeight));
        var response = Assert.Single(decisions, d => d.Context == "thuins-spoil-picker");
        Assert.Equal(new[] { 1, 5 }, response.Selection.EligibleActions.Select(a => a.BaseWeight));
    }

    [Fact]
    public void LastGateFaceAndMaximumResponseWeightsAreValid()
    {
        var node = JsonNode.Parse(File.ReadAllText(Sidecar))!;
        node["gate"]!["faces"] = 20;
        node["gate"]!["trigger"] = 20;
        node["results"]![2]!["responses"]![0]!["weight"] = 10000;
        node["results"]![2]!["responses"]![1]!["weight"] = 10000;
        File.WriteAllText(PathFor("edited"), node.ToJsonString());
        GameSession.NewWithContent(Pack, wanderingPath: PathFor("edited"));
    }

    [Fact]
    public void WrongIDsWeightsSelectorsAndOutcomesFailBeforeCreatingASave()
    {
        foreach (var mutation in new Action<JsonNode>[]
        {
            node => node["gate"]!["faces"] = 0,
            node => node["gate"]!["faces"] = 21,
            node => node["gate"]!["trigger"] = 0,
            node => node["gate"]!["trigger"] = 7,
            node => node["results"]![0]!["weight"] = 10001,
            node => node["results"]![1]!["id"] = "thuins-quiet",
            node => node["results"]![1]!["weight"] = 0,
            node => node["results"]![1]!["weight"] = int.MaxValue,
            node => node["results"]![2]!["selector"] = "not-a-room",
            node => node["results"]![2]!["responses"]![0]!["weight"] = 0,
            node => node["results"]![2]!["responses"]![1]!["requires_light"] = false,
            node => node["results"]![3]!["outcome"] = "damage",
            node => node["results"]![4]!["responses"]![0]!["weight"] = 10001,
            node => node["results"]![4]!["responses"]![1]!["weight"] = int.MaxValue,
            node => node["results"]![4]!["responses"]![1]!["weight"] = 0,
            node => node["results"]![4]!["responses"]![1]!["weight"] = (long)int.MaxValue + 1,
            node => node["results"]![4]!["responses"]![0]!["id"] = "ExchangeWords",
            node => node["site_id"] = "old-quarry"
        })
        {
            var node = JsonNode.Parse(File.ReadAllText(Sidecar))!;
            mutation(node);
            File.WriteAllText(PathFor("invalid"), node.ToJsonString());
            Assert.Throws<InvalidDataException>(() => GameSession.NewWithContent(Pack, PathFor("town"),
                wanderingPath: PathFor("invalid")));
            Assert.False(File.Exists(PathFor("town")));
        }
    }

    private static async Task Hire(GameSession game)
    {
        await Commit(game, new GatherRumours(0));
        await Commit(game, new StartRecruitment(1));
        foreach (string id in Crew)
            Assert.Equal(TownOutcome.Hired, (await Commit(game, new Offer(1, id, OfferTerms.Improved))).Outcome);
        await Commit(game, new FinishRecruitment(1));
    }

    private static async Task DispatchParty(GameSession game, ImmutableArray<string> supplies, ExpeditionBriefing? briefing = null)
    {
        int tick = game.GetView().Time.Tick;
        await Commit(game, new StartExpeditionPreparation(tick));
        var draft = new PartyDraft(Crew, supplies)
            { SupplyQuantities = supplies.Contains("lantern") ? [new("lamp-oil", 1)] : [] };
        await Commit(game, new Dispatch(tick, draft, Site, ExpeditionOrder.Explore) { Briefing = briefing });
    }

    private static async Task<ReturnReport> Return(GameSession game)
    {
        for (int i = 0; i < 3; i++)
            await Commit(game, new Pass(game.GetView().Time.Tick));
        return Assert.Single(game.GetView().Library.Last().Reports);
    }

    private static async Task<CommandResult> Commit(GameSession game, TownCommand command)
    {
        var result = await game.CommitAsync(command);
        Assert.True(result.Committed, result.Error);
        return result;
    }

    public void Dispose() => scratch.Delete(recursive: true);
}
