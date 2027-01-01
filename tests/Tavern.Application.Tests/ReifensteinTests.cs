using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;
using Tavern.Core.Town;
using Tavern.Core.World;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class ReifensteinTests : IDisposable
{
    private readonly DirectoryInfo dir = Directory.CreateTempSubdirectory("reifenstein-");
    private string Save => Path.Combine(dir.FullName, "castle.json");
    public void Dispose() => dir.Delete(true);
    private const string Castle = CastleForecast.SiteId;

    private static async Task<TavernView> Accept(GameSession game, TownCommand command)
    {
        var result = await game.CommitAsync(command);
        Assert.True(result.Committed, $"{command} {result.Error}");
        return result.View;
    }

    [Theory]
    [InlineData(8, "rf-baggage-rumour")]
    [InlineData(13, "rf-porter-rumour")]
    public async Task EitherRumourRevealsOnlyTheRoadAndEntryOrders(int seed, string lead)
    {
        var game = GameSession.NewBundledCampaign(Save, (ulong)seed);
        var opening = game.GetView();
        Assert.Equal("thuins-old-quarry", Assert.Single(opening.Destinations).Id);
        Assert.Empty(opening.Library);
        Assert.DoesNotContain(opening.KnownLocations, id => id.StartsWith("rf-"));
        Assert.DoesNotContain(opening.RegionalMap.WaypointIds, id => id.StartsWith(Castle));
        Assert.DoesNotContain(opening.RegionalMap.Routes, r => r.DestinationId == Castle);
        await Accept(game, new GatherRumours(0));
        var view = GameSession.Load(Save).GetView();
        Assert.Equal(lead, Assert.Single(view.Rumours).Hearing.Id);
        Assert.Contains("rf-01", view.KnownLocations);
        Assert.Contains("rf-approach", view.KnownLocations);
        var castle = view.Destinations.Single(d => d.Id == Castle);
        Assert.Empty(castle.DungeonKnowledge!.Rooms);
        Assert.Empty(castle.DungeonKnowledge.Passages);
        Assert.Empty(castle.DungeonKnowledge.Facts);
        Assert.Empty(castle.DungeonKnowledge.Finds);
        Assert.Equal(new[] { "sterzing--parish", "parish--reifenstein-foot", "reifenstein-foot--reifenstein" },
            view.RegionalMap.Routes.Single(r => r.DestinationId == Castle).ConnectionIds.ToArray());
        Assert.False(castle.CanAuthorizeRelease);
        Assert.Equal(new CastleForecast(6, 6, 9, 0, 0), CastleForecast.For(4, null));
        Assert.Equal(new CastleForecast(6, 8, 11, 2, 1), CastleForecast.For(4, Watch.Morning));
        Assert.Equal(new CastleForecast(7, 10, 13, 3, 1), CastleForecast.For(5, Watch.Evening));
        foreach (var watch in Enum.GetValues<Watch>())
        {
            var order = new ExpeditionBriefing(ExpeditionGoal.Explore) { EntryWatch = watch };
            Assert.True(castle.Briefings.Supports(order));
            Assert.False(view.Destinations.Single(d => d.Id == "thuins-old-quarry").Briefings.Supports(order));
            Assert.False(castle.Briefings.Supports(order with { AuthorizeRelease = true }));
        }
        Assert.False(castle.Briefings.Supports(new(ExpeditionGoal.Explore) { EntryWatch = (Watch)4 }));
    }

    [Fact]
    public async Task UnknownCastleCannotBeDispatchedByIdOrRevealedByReload()
    {
        var game = GameSession.NewBundledCampaign(Save, 4);
        var call = await Accept(game, new StartRecruitment(0));
        foreach (var applicant in call.Applicants.Where(a => a.Person.Level == 1).Take(2))
            await Accept(game, new Offer(0, applicant.Person.Id, OfferTerms.Improved));
        await Accept(game, new FinishRecruitment(0));
        var view = await Accept(game, new StartExpeditionPreparation(1));
        var draft = new PartyDraft([.. view.Roster.Select(h => h.Person.Id)], ["lantern"]);
        game = GameSession.Load(Save);
        var before = File.ReadAllBytes(Save);
        Assert.Null(game.PreviewParty(draft, Castle).Party);
        var rejected = await game.CommitAsync(new Dispatch(1, draft, Castle, ExpeditionOrder.Explore) { Confirmed = true });
        Assert.False(rejected.Committed);
        Assert.Equal("Unknown destination or orders.", rejected.Error);
        Assert.Empty(rejected.View.Library);
        Assert.Equal(before, File.ReadAllBytes(Save));
        Assert.NotNull(game.PreviewParty(draft, "thuins-old-quarry").Party);
    }

    private TownState State() => JsonNode.Parse(File.ReadAllText(Save))!["state"]!.Deserialize<TownState>(
        new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower })!;

    [Fact]
    public void FreightCheckUsesAllGatesOnTheRoute()
    {
        GameSession.NewBundledCampaign(Save);
        var castle = State().Reifenstein!;
        Assert.Equal(66, castle.Rooms.Length);
        Assert.Equal(91, castle.Edges.Length);
        Assert.Equal(39, castle.Pickups.Count(p => p.Silver > 0));
        Assert.Equal(20000, castle.Pickups.Sum(p => p.Silver));
        var flags = new HashSet<string>();
        bool Fits(string edge) => castle.Edges.Single(e => e.Id == "rf-" + edge).AllowsFreight(flags);
        Assert.False(Fits("24-58"));
        flags.Add("rf-lift-repaired");
        Assert.True(Fits("24-58"));
        Assert.False(Fits("08-49"));
        flags.Add("rf-leaf-down");
        Assert.True(Fits("08-49"));
        Assert.False(Fits("46-47"));
        flags.Add("rf-pump-primed");
        Assert.True(Fits("46-47"));
        Assert.False(Fits("11-33"));
    }

    [Fact]
    public void NextWatchCompletesReliefAndOnlyIntactFedGuardRises()
    {
        GameSession.NewBundledCampaign(Save);
        var castle = State().Reifenstein!;
        var prior = new DungeonWorld(["rf-joint-arranged"], [new("rf-pan", null, false, 4)], [])
        {
            Opponents = [new("rf-guard", 0, false), new("rf-lantern-guard", 0, false), new("rf-commander", 0, false)]
        };
        var next = prior.NextVisit(castle);
        Assert.Contains("rf-joint-complete", next.Flags);
        Assert.DoesNotContain(next.Opponents, o => o.Id == "rf-guard");
        Assert.Equal(2, next.Opponents.Length);
        Assert.Equal(4, next.Objects.Single().Claim);
        var ended = (prior with { Flags = ["rf-handover", "rf-joint-arranged", "rf-diverted"] }).NextVisit(castle);
        Assert.DoesNotContain("rf-joint-complete", ended.Flags);
        Assert.Equal(3, ended.Opponents.Length);
    }

    [Fact]
    public void ReleaseRequiresAnEarlierDeliveredWarningAndSeparateConsent()
    {
        GameSession.NewBundledCampaign(Save);
        var town = State();
        var order = new ExpeditionBriefing(ExpeditionGoal.Explore) { AuthorizeRelease = true };
        var entry = new LibraryEntry(4, Castle, ExpeditionOrder.Explore, [], [], []);
        var trip = new Expedition(entry, null, null, 1, []);
        town = town with { Tick = 9, Expeditions = [trip] };
        Assert.False(BriefingOptions.For(town, Castle).Supports(order));
        var report = new ReturnReport(9, false, [], [],
            [new(7, "DungeonCue", "rf-47", Subject: "rf-warning") { DungeonText = "Warning." }]);
        town = town with { Expeditions = [trip with { Entry = entry with { Reports = [report] } }] };
        Assert.False(BriefingOptions.For(town, Castle, 9).Supports(order));
        var options = BriefingOptions.For(town, Castle, 10);
        Assert.True(options.Supports(order));
        Assert.False(options.Supports(order with { Goal = ExpeditionGoal.GetTheGold }));
        Assert.False(new ExpeditionBriefing(ExpeditionGoal.Explore).AuthorizeRelease);
        Assert.Null(town.GameOverReason);
        // Isolate the actual three stages at 47, with the same weighted choice to restore the stop.
        var site = town.Reifenstein!;
        var pool = site with
        {
            Approach = site.Approach with { To = "rf-47" }, Edges = [],
            Triggers = [.. site.Triggers.Where(t => t.Id is "rf-act-stop" or "rf-act-cap" or "rf-act-pin")]
        };
        var witness = town.Expeditions.Single();
        var group = new TravelGroup(Activity.Delve, 1, [new("fighter", new(10, 10, 10, 10, true), ["lantern", "lamp-oil"])], []);
        var fixture = TownState.New(37) with { Tick = 12, FirstPlayable = true, Reifenstein = pool };
        fixture = fixture with { Negotiations = fixture.Negotiations.Add("fighter", new(12, 10, OfferTerms.Improved) { OfferTick = 0 }) };
        TownState AtPool(ulong seed, bool warned, bool authorized)
        {
            var later = new Expedition(new(10, Castle, ExpeditionOrder.Explore, ["fighter"], [], [])
                { Briefing = order with { AuthorizeRelease = authorized } }, group, null, seed, []);
            var opening = fixture with { Expeditions = warned ? [witness, later] : [later] };
            return new CompletedWatch(opening).CloseAfterPlayerAction(opening);
        }
        bool released = false, restored = false;
        for (ulong seed = 1; seed <= 64 && !(released && restored); seed++)
        {
            Assert.Null(AtPool(seed, false, true).GameOverReason);
            Assert.Null(AtPool(seed, true, false).GameOverReason);
            var result = AtPool(seed, true, true);
            var decisions = result.Expeditions.Last().Decisions.Select(d => d.Selection.Action).ToList();
            if (decisions.Contains("rf-restore-stop"))
            {
                restored = true;
                Assert.Null(result.GameOverReason);
            }
            if (result.GameOverReason == null) continue;
            released = true;
            Assert.Contains("Sterzing", result.GameOverReason);
            Assert.True(decisions.IndexOf("rf-first") >= 0 && decisions.IndexOf("rf-unseal") > decisions.IndexOf("rf-first") &&
                decisions.IndexOf("rf-draw-pin") > decisions.IndexOf("rf-unseal"));
        }
        Assert.True(released && restored);
    }

    [Fact]
    public void EarlierBeneathCampaignKeepsItsOwnWorld()
    {
        GameSession.NewBundledCampaign(Save);
        var legacy = JsonNode.Parse(File.ReadAllText(Save))!;
        legacy["save_version"] = 30;
        legacy["content_version"] = "beneath-sterzing-1";
        legacy["rules_version"] = "beneath-sterzing-1";
        File.WriteAllText(Save, legacy.ToJsonString());
        Assert.Throws<InvalidDataException>(() => GameSession.Load(Save));
        legacy["state"]!.AsObject().Remove("reifenstein");
        File.WriteAllText(Save, legacy.ToJsonString());
        Assert.DoesNotContain(GameSession.Load(Save).GetView().Destinations, d => d.Id == Castle);
    }

    [Fact]
    public void LiveApproachUsesKnownProfilesAndConnectionsWithoutChangingTheSavedRoute()
    {
        GameSession.NewBundledCampaign(Save);
        var pack = State().AuthoredQuarry!.RoadEncounters!;
        ReifensteinApproach.Validate(pack);
        var legacy = pack.MvpOutboundWatches[Castle];
        Assert.Equal(("safe-road", "sterzing--parish"), (legacy[0].Profile, legacy[0].AnchorConnection));
        Assert.Equal(new[] { "parish--reifenstein-foot", "reifenstein-foot--reifenstein" }, legacy[1].Connections);
        Assert.Throws<InvalidDataException>(() => ReifensteinApproach.Validate(pack with
            { Profiles = pack.Profiles.Remove("moos-south") }));
        Assert.Throws<InvalidDataException>(() => ReifensteinApproach.Validate(pack with
            { ConnectionProfiles = pack.ConnectionProfiles.Remove("sterzing--parish") }));
    }

    [Theory]
    [InlineData(null, "safe-thuins")]
    [InlineData(Watch.Morning, "safe-thuins")]
    [InlineData(Watch.Evening, "thuins-terraces")]
    [InlineData(null, null)]
    public async Task RoadCampAndDelveReplayThroughPublicBoundary(Watch? watch, string? roadProfile)
    {
        bool delay = roadProfile == "thuins-terraces";
        var game = GameSession.NewBundledCampaign(Save, seed: 4, roadProfile: roadProfile);
        if (roadProfile == null)
        {
            // Force a harmless local witness on each live watch, in either direction.
            var root = JsonNode.Parse(File.ReadAllText(Save))!;
            var roads = root["state"]!["authored_quarry"]!["road_encounters"]!;
            foreach (string profile in new[] { "moos-south", "castle-spurs" })
            {
                roads["profiles"]![profile]!["check_percent"] = 100;
                roads["profiles"]![profile]!["local_percent"] = 100;
                var discovery = roads["tables"]![profile]!.AsArray()
                    .Single(e => (string?)e!["kind"] == "discovery")!.DeepClone();
                discovery["when"] = null;
                roads["tables"]![profile] = new JsonArray(discovery);
            }
            File.WriteAllText(Save, root.ToJsonString());
            game = GameSession.Load(Save);
        }
        if (delay)
        {
            var root = JsonNode.Parse(File.ReadAllText(Save))!;
            root["state"]!["authored_quarry"]!["road_encounters"] =
                BasinRoadEncounterTests.LocalRoadFixture("road-moos-hay-cart", 1, null);
            File.WriteAllText(Save, root.ToJsonString());
            game = GameSession.Load(Save);
        }
        var call = await Accept(game, new StartRecruitment(0));
        foreach (var applicant in call.Applicants.Where(a => a.Person.Level == 1).Take(2))
            await Accept(game, new Offer(0, applicant.Person.Id, OfferTerms.Improved));
        await Accept(game, new FinishRecruitment(0));
        await Accept(game, new Pass(1));
        await Accept(game, new GatherRumours(2));
        var view = await Accept(game, new StartExpeditionPreparation(3));
        var draft = new PartyDraft([.. view.Roster.Select(h => h.Person.Id)], ["lantern", "lamp-oil"])
            { SupplyQuantities = [new("rations", 4)] };
        var order = new ExpeditionBriefing(ExpeditionGoal.Explore, GoalVariation.ReturnSafely,
            ExpeditionCaution.Cautious) { EntryWatch = watch };
        var dispatch = new Dispatch(3, draft, Castle, ExpeditionOrder.Explore) { Confirmed = true, Briefing = order };
        Assert.Equal(CastleForecast.For(4, watch).ReturnTick, game.PreviewParty(draft, Castle, order).ExpectedReturnTick);
        Assert.False((await game.CommitAsync(dispatch with { Briefing = order with { AuthorizeRelease = true } })).Committed);
        view = await Accept(game, dispatch);
        if (watch == null) await CheckCastleHistory("active");
        var forecast = CastleForecast.For(4, watch);
        Assert.Equal(forecast.ReturnTick, view.Library.Single().ExpectedReturnTick);
        var copy = Path.Combine(dir.FullName, "replay.json");
        await game.SaveCopyAsync(copy);
        var replay = GameSession.Load(copy);
        var actual = CastleForecast.For(delay ? 5 : 4, watch);
        for (int tick = 4; tick < actual.ReturnTick; tick++)
        {
            Assert.Empty(view.Library.Single().Reports);
            Assert.Empty(view.Destinations.Single(d => d.Id == Castle).DungeonKnowledge!.Rooms);
            await Accept(replay, new Pass(tick));
            view = await Accept(game, new Pass(tick));
            game = GameSession.Load(Save);
            Assert.Equal(tick >= actual.EntryTick, game.GetDeveloperDungeonDelve(4) != null);
        }
        Assert.Equal(File.ReadAllBytes(copy), File.ReadAllBytes(Save));
        var report = Assert.Single(game.GetView().Library.Single().Reports);
        Assert.Equal(forecast.ReturnTick, view.Library.Single().ExpectedReturnTick);
        Assert.Equal(actual.ArrivalTick, report.Log.Single(o => o.Action == "ReachedEntrance").Tick);
        Assert.Equal(actual.WaitWatches, report.Log.Count(o => o.Subject == "rf-camp"));
        Assert.Equal(actual.EntryTick + 1, report.Log.Single(o => o.Subject == "rf-entry").Tick);
        Assert.Equal(actual.ReturnTick, report.ReturnTick);
        if (roadProfile == null)
        {
            const string lower = "parish--reifenstein-foot", upper = "reifenstein-foot--reifenstein";
            Assert.Equal(new[] { lower, upper, upper, lower },
                report.Log.Where(o => o.Action == "RoadEncounterResolved").Select(o => o.Location));
        }
        if (watch == null) await CheckCastleHistory("returned");
        Assert.Contains(report.Log, o => o.Action == "DungeonRoomMapped");
        if (watch == Watch.Morning)
            Assert.Equal(view.Library.Single().Roster.Length, report.Log.Count(o => o is { Tick: 8, Subject: "night-meal" }));
    }

    private async Task CheckCastleHistory(string stage)
    {
        var path = Path.Combine(dir.FullName, stage + ".json");
        var doc = JsonNode.Parse(File.ReadAllText(Save))!;
        var hearing = doc["state"]!["rumour_history"]!.AsArray().Single(h => (string?)h!["id"] == "rf-baggage-rumour")!.DeepClone();
        hearing["tick"] = 4;
        doc["state"]!["rumour_history"] = new JsonArray(hearing);
        File.WriteAllText(path, doc.ToJsonString());
        Assert.Throws<InvalidDataException>(() => GameSession.Load(path));
        doc["state"]!["rumour_history"] = new JsonArray();
        File.WriteAllText(path, doc.ToJsonString());
        Assert.Throws<InvalidDataException>(() => GameSession.Load(path));
        doc["save_version"] = 31;
        doc["rules_version"] = "reifenstein-1";
        File.WriteAllText(path, doc.ToJsonString());
        var old = GameSession.Load(path);
        Assert.Contains(old.GetView().Destinations, d => d.Id == Castle);
        Assert.Contains("rf-approach", old.GetView().KnownLocations);
        var copy = path + ".copy";
        await old.SaveCopyAsync(copy);
        Assert.Equal(Castle, Assert.Single(GameSession.Load(copy).GetView().Library).Destination);
    }
}
