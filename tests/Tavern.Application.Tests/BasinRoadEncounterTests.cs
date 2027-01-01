using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Tavern.Application;
using Tavern.Core.Expeditions;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class BasinRoadEncounterTests : IDisposable
{
    private const string Destination = "thuins-old-quarry";
    private const string Profile = "thuins-terraces";
    private static readonly string Site = Path.Combine(AppContext.BaseDirectory, Destination + ".json");
    private static readonly string Roads = Path.Combine(AppContext.BaseDirectory, "basin-road-encounters.json");
    private readonly DirectoryInfo scratch = Directory.CreateTempSubdirectory("basin-road-");

    [Fact]
    public async Task SafeThuinsRoadPreservesTheExistingCourseAndDraws()
    {
        var control = GameSession.NewWithContent(Site, seed: 4);
        var game = GameSession.NewWithContent(Site, PathFor("safe"), 4, roadEncountersPath: Roads);
        foreach (var session in new[] { control, game })
        {
            await Dispatch(session);
            await AdvanceTo(session, 6);
        }

        Assert.Equal(JsonSerializer.Serialize(control.GetDeveloperDecisions(3)),
            JsonSerializer.Serialize(game.GetDeveloperDecisions(3)));
        var report = Assert.Single(game.GetView().Library[0].Reports);
        Assert.Equal(140, report.TreasureSilver);
        Assert.Equal(new[] { "TravelOut", "TravelHome" },
            report.Log.Where(o => o.Action.StartsWith("Travel", StringComparison.Ordinal)).Select(o => o.Action));
        Assert.DoesNotContain(report.Log, o => o.RoadWitness != null);
        Assert.Equal(report.Log, GameSession.Load(PathFor("safe")).GetView().Library[0].Reports[0].Log.AsEnumerable());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WorkDelaysOnlyTheChosenBoundaryAndReplaysFromItsSavedStart(bool outbound)
    {
        var tables = LocalRoadFixture("road-moos-hay-cart", choiceIndex: 1, daylight: outbound ? null : false);
        string pack = PathFor("road-work"), save = PathFor("town"), copy = PathFor("copy");
        File.WriteAllText(pack, tables.ToJsonString());

        var game = GameSession.NewWithContent(Site, save, 4, roadEncountersPath: pack, roadProfileOverride: Profile);
        await Dispatch(game, outbound ? 2 : 4);
        int departure = game.GetView().Library[0].DepartureTick;
        int workStart = outbound ? departure + 1 : departure + 3;
        await AdvanceTo(game, workStart);
        Assert.Empty(game.GetView().Library[0].Reports);
        Assert.Null(JournalProse.Render(game.GetView(), new(departure, 0)));
        Assert.Contains(game.GetDeveloperDecisions(departure),
            decision => decision.Tick == workStart && decision.Selection.Action == "help-free-cart");
        await game.SaveCopyAsync(copy);
        File.Delete(pack);

        foreach (var branch in new[] { game, GameSession.Load(copy) })
        {
            await AdvanceTo(branch, departure + 4);
            var entry = Assert.Single(branch.GetView().Library);
            Assert.Equal(departure + 3, entry.ExpectedReturnTick);
            var report = Assert.Single(entry.Reports);
            Assert.Equal(departure + 4, report.ReturnTick);
            Assert.Collection(report.Log.Where(o => o.RoadWitness != null),
                start => Assert.Equal(("RoadWorkStarted", workStart), (start.Action, start.Tick)),
                finish => Assert.Equal(("RoadWorkFinished", workStart + 1), (finish.Action, finish.Tick)));
            Assert.Equal(2, report.Log.Count(o => o.Action is "TravelOut" or "TravelHome"));
            Assert.Contains(JournalProse.Render(branch.GetView(), new(departure, 0))!.Days
                .SelectMany(day => day.Watches).SelectMany(watch => watch.Lines),
                line => line.Contains("dragged the hay cart clear", StringComparison.Ordinal));
        }
        Assert.Equal(File.ReadAllBytes(save), File.ReadAllBytes(copy));
    }

    [Fact]
    public async Task APrivateRoadLeadEntersTheMapOnlyWhenTheWitnessReturns()
    {
        const string Waypoint = "moos-site";
        const string Connection = "moos-margin--moos-site";
        const string Rumour = "road-rumour-drowned-chapel-stakes";
        var tables = LocalRoadFixture("road-moos-reed-cutters", choiceIndex: 1, daylight: null);
        var gossip = tables["rumour_tables"]!["road-talk-moos-cutters"]!.AsArray();
        gossip.RemoveAt(0);
        string pack = PathFor("road-lead"), save = PathFor("town");
        File.WriteAllText(pack, tables.ToJsonString());
        var game = GameSession.NewWithContent(Site, save, 4, roadEncountersPath: pack, roadProfileOverride: Profile);
        await Dispatch(game);
        await AdvanceTo(game, 4);
        Assert.Contains(game.GetDeveloperDecisions(3), decision => decision.Selection.Action == Rumour);

        game = GameSession.Load(save);
        var away = game.GetView();
        Assert.DoesNotContain(Waypoint, away.KnownLocations);
        Assert.DoesNotContain(Waypoint, away.RegionalMap.WaypointIds);
        Assert.Empty(away.Library[0].Reports);

        await AdvanceTo(game, 6);
        var returned = GameSession.Load(save).GetView();
        var report = Assert.Single(returned.Library[0].Reports);
        var account = Assert.Single(report.Log.Where(observation => observation.Action == "RoadRumourHeard"));
        Assert.Equal((4, Rumour), (account.Tick, account.Subject));
        Assert.Contains(Waypoint, returned.KnownLocations);
        Assert.Contains(Waypoint, returned.RegionalMap.WaypointIds);
        Assert.Contains(returned.RegionalMap.Connections,
            connection => connection.Id == Connection && connection.Knowledge == RegionalConnectionKnowledge.Rumoured);
        Assert.DoesNotContain(returned.Destinations, destination => destination.Id == Waypoint);
    }

    [Fact]
    public void RefusesUnknownProfilesAndBadAuthoredReferencesBeforeTheOpeningSave()
    {
        Assert.Throws<InvalidDataException>(() => GameSession.NewWithContent(Site, PathFor("invalid"),
            roadEncountersPath: Roads, roadProfileOverride: "moos-worked"));
        var pack = JsonNode.Parse(File.ReadAllText(Roads))!;
        pack["connection_profiles"]!["sterzing--thuins-fork"] = "missing";
        string path = PathFor("invalid-pack");
        File.WriteAllText(path, pack.ToJsonString());
        Assert.Throws<InvalidDataException>(() => GameSession.NewWithContent(Site, PathFor("invalid"), roadEncountersPath: path));
        Assert.False(File.Exists(PathFor("invalid")));
    }

    internal static JsonNode LocalRoadFixture(string encounterId, int choiceIndex, bool? daylight)
    {
        // Put an authored Moos entry on the playable Thuins approach to drive the watch boundary.
        var tables = JsonNode.Parse(File.ReadAllText(Roads))!;
        var profile = tables["profiles"]![Profile]!;
        profile["check_percent"] = 100;
        profile["local_percent"] = 100;
        var source = tables["tables"]!["moos-worked"]!.AsArray();
        var matching = source.Single(row => row!["id"]!.GetValue<string>() == encounterId)!;
        var encounter = matching.DeepClone();
        source.Remove(matching);
        encounter["when"] = daylight == null ? null : new JsonObject { ["daylight"] = daylight.Value };
        encounter["choices"] = new JsonArray(encounter["choices"]![choiceIndex]!.DeepClone());
        tables["tables"]!["thuins-terraces"] = new JsonArray(encounter);
        foreach (var row in tables["tables"]!["shared"]!.AsArray())
            row!["when"] = new JsonObject { ["connections"] = new JsonArray("wiesen--wiesen-site") };
        return tables;
    }

    private static async Task Dispatch(GameSession game, int startPreparation = 2)
    {
        await Commit(game, new GatherRumours(0));
        await Commit(game, new StartRecruitment(1));
        string[] crew = ["fighter", "cleric", "archer", "specialist"];
        foreach (string id in crew)
            Assert.Equal(TownOutcome.Hired, (await Commit(game, new Offer(1, id, OfferTerms.Improved))).Outcome);
        await Commit(game, new FinishRecruitment(1));
        await AdvanceTo(game, startPreparation);
        await Commit(game, new StartExpeditionPreparation(startPreparation));
        await Commit(game, new Dispatch(startPreparation, new([.. crew], ["lantern", "lamp-oil"]), Destination, ExpeditionOrder.Explore));
    }

    private static async Task AdvanceTo(GameSession game, int tick)
    {
        while (game.GetView().Time.Tick < tick)
            await Commit(game, new Pass(game.GetView().Time.Tick));
    }

    private static async Task<CommandResult> Commit(GameSession game, TownCommand command)
    {
        var result = await game.CommitAsync(command);
        Assert.True(result.Committed, result.Error);
        return result;
    }

    private string PathFor(string name) => Path.Combine(scratch.FullName, name + ".json");
    public void Dispose() => scratch.Delete(recursive: true);
}
