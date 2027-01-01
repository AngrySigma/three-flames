using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Tavern.Core.Expeditions;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class MegadungeonTests : IDisposable
{
    private readonly DirectoryInfo dir = Directory.CreateTempSubdirectory("beneath-");
    private string Save => Path.Combine(dir.FullName, "game.json");
    public void Dispose() => dir.Delete(true);

    private static async Task<TavernView> Accept(GameSession game, TownCommand command)
    {
        var result = await game.CommitAsync(command);
        Assert.True(result.Committed, $"{command}: {result.Error} {result.Confirmation}");
        return result.View;
    }

    private static async Task PassWhileAway(GameSession game, int tick)
    {
        if (game.GetView().Visitor is { } visitor)
        {
            Assert.Equal("scholar", visitor.Id);
            await Accept(game, new AnswerIntroduction(tick, visitor.Id, false));
        }
        await Accept(game, new Pass(tick));
    }

    private static async Task Recruit(GameSession game)
    {
        int tick = game.GetView().Time.Tick;
        var call = await Accept(game, new StartRecruitment(tick));
        foreach (var a in call.Applicants.Where(a => a.Person.Level == 1).Take(2))
            await Accept(game, new Offer(tick, a.Person.Id, OfferTerms.Improved));
        await Accept(game, new FinishRecruitment(tick));
    }

    private static PartyDraft Pack(TavernView view) =>
        new([.. view.Roster.Where(h => h.Condition?.Mobile == true).Select(h => h.Person.Id)], ["lantern"])
        { SupplyQuantities = [new("lamp-oil", 1), new("torch", 7), new("rations", 8)] };

    private static async Task Send(GameSession game, string id, string? target = null)
    {
        var view = game.GetView();
        int tick = view.Time.Tick;
        var draft = Pack(view);
        var briefing = target == null ? null : new ExpeditionBriefing(ExpeditionGoal.RecoverKnownTarget, TargetId: target);
        Assert.Null(game.PreviewParty(draft, id, briefing).Error);
        await Accept(game, new StartExpeditionPreparation(tick));
        await Accept(game, new Dispatch(tick, draft, id, ExpeditionOrder.Explore) { Confirmed = true, Briefing = briefing });
    }

    private static async Task<ReturnReport> Return(GameSession game)
    {
        while (game.GetView().Library[^1].Reports.IsEmpty)
        {
            var view = game.GetView();
            Assert.True(view.Time.Tick < view.Library[^1].DepartureTick + 20);
            if (view.Visitor is { } v) await Accept(game, new AnswerIntroduction(view.Time.Tick, v.Id, false));
            await Accept(game, new Pass(view.Time.Tick));
        }
        return Assert.Single(game.GetView().Library[^1].Reports);
    }

    private static MegadungeonView Map(TavernView view, string id) =>
        view.Destinations.Single(d => d.Id == id).Megadungeon!;

    // Before depth-based encounters, these seeds reached the ship on the first
    // trip. Keep the original journeys as regressions for existing v30 towns.
    private GameSession LegacyTown()
    {
        var doc = JsonNode.Parse(File.ReadAllText(Save))!;
        var site = doc["state"]!["beneath"]!;
        int[] rates = [4, 8, 8, 24, 19, 30, 40];
        int i = 0;
        foreach (var room in site["rooms"]!.AsArray())
        {
            foreach (string key in new[] { "sections", "surface", "depth" }) room!.AsObject().Remove(key);
            room!["find_rate"] = rates[i++];
        }
        int[] prizes = [72, 145, 95, 840, 235, 460, 560, 3200];
        i = 0;
        foreach (var pickup in site["pickups"]!.AsArray()) pickup!["silver"] = prizes[i++];
        site["opponents"] = new JsonArray();
        site["triggers"]!.AsArray().Single(t => (string?)t!["id"] == "blue-eye")!["requires"]!["set"] = new JsonArray();
        File.WriteAllText(Save, doc.ToJsonString());
        return GameSession.Load(Save);
    }

    [Theory]
    [InlineData(47, "trestle-adit", "split-workings", 18, true)]
    [InlineData(10, "reed-mouth", "bellwater", 15, false)]
    public async Task LegacyWatchTravelKeepsDirectionsPrivateUntilReportAndReplaysAcrossLoad(
        int seed, string id, string start, int arrival, bool bundled)
    {
        var game = ScriptedCrew.BeforeCastle(Save, (ulong)seed, bundled);
        Assert.DoesNotContain(game.GetView().Destinations, d => d.Megadungeon != null);
        var heard = await Accept(game, new GatherRumours(0));
        Assert.Null(Map(heard, id).EntranceRegionId);
        Assert.Empty(Map(heard, id).Targets);
        Assert.DoesNotContain(start, heard.KnownLocations);
        await Recruit(game);
        game = LegacyTown();
        var draft = Pack(game.GetView());
        var invalid = new ExpeditionBriefing(ExpeditionGoal.RecoverKnownTarget, TargetId: "kiln-bank");
        Assert.NotNull(game.PreviewParty(draft, id, invalid).Error);
        await Accept(game, new StartExpeditionPreparation(2));
        var send = new Dispatch(2, draft, id, ExpeditionOrder.Explore);
        var before = File.ReadAllBytes(Save);
        Assert.False((await game.CommitAsync(send with { Briefing = invalid })).Committed);
        Assert.Equal(before, File.ReadAllBytes(Save));
        await Accept(game, send);
        for (int tick = 3; tick < 8; tick++) await PassWhileAway(game, tick);
        var away = GameSession.Load(Save).GetView();
        Assert.Empty(Map(away, id).Routes);
        Assert.Empty(Map(away, id).Regions);
        Assert.Empty(Assert.Single(away.Library).Reports);
        Assert.Null(JournalProse.Render(away, new(3, 0)));
        var path = Path.Combine(dir.FullName, "copy.json");
        await game.SaveCopyAsync(path);
        var report = await Return(game);
        await Return(GameSession.Load(path));
        Assert.Equal(File.ReadAllBytes(Save), File.ReadAllBytes(path));
        Assert.Equal(arrival, report.ReturnTick);
        var incidents = game.GetDeveloperDecisions(3).Where(d => d.Context.EndsWith("-watch")).ToArray();
        Assert.NotEmpty(incidents);
        Assert.All(incidents, d =>
        {
            Assert.True(d.Selection.IsValidReplay());
            Assert.Equal(100, d.Selection.EligibleActions.Length);
            Assert.All(d.Selection.EligibleActions, a => Assert.Equal(1, a.BaseWeight));
        });
        Assert.Contains(report.Returned.SelectMany(m => m.Loot), loot => loot.Id.StartsWith("regional:"));
        Assert.Equal(2, report.Log.Count(o => o.Action == "TravelOut"));
        Assert.Equal(2, report.Log.Count(o => o.Action == "TravelHome"));
        var route = report.Log.Where(o => o.Action == "DungeonPassageMapped").ToArray();
        Assert.Equal(route.Length, route.Select(o => o.Tick).Distinct().Count());
        Assert.Contains(report.Log, o => o.Action == "LitTorch");
        Assert.Contains(report.Log, o => o.Subject == "night-meal" && o.Tick == 4);
        game = GameSession.Load(Save);
        var view = game.GetView();
        Assert.Contains(view.Notices, n => n.Title == "Report from " + view.Destinations.Single(d => d.Id == id).Name);
        var map = Map(view, id);
        Assert.Equal(start, map.EntranceRegionId);
        Assert.Equal(route.Length, map.Routes.Length);
        Assert.All(map.Routes, r => Assert.Equal(1, r.TravelWatches));
        Assert.Contains(map.Targets, r => r.Id == "engine-cradle");
        Assert.DoesNotContain(map.Routes, r => r.Id == "warm-gutter");
        var lines = JournalProse.Render(view, new(3, 0))!.Days.SelectMany(d => d.Watches).SelectMany(w => w.Lines);
        Assert.Contains(lines, line => line.Contains(map.Regions.Single(r => r.Id == "engine-cradle").Name));
        Assert.DoesNotContain(lines, line => line.Contains("river-shelf"));

        await Send(game, id, "kiln-bank");
        int departure = arrival + 1;
        for (int tick = departure; tick < departure + 3; tick++)
        {
            if (game.GetView().Visitor is { } v) await Accept(game, new AnswerIntroduction(tick, v.Id, false));
            await Accept(game, new Pass(tick));
        }
        game = GameSession.Load(Save);
        var revisit = await Return(game);
        Assert.Contains(revisit.Log, o => o.Action == "DungeonRoomMapped" && o.Subject == "kiln-bank");
        Assert.DoesNotContain(game.GetDeveloperDecisions(departure), d => d.Context == "RegionalExploration");
        Assert.True(revisit.ReturnTick - departure < arrival - 3);
        Assert.Equal("kiln-bank", GameSession.Load(Save).GetView().Library[^1].Briefing!.TargetId);
    }

    [Fact]
    public async Task PaidChargeStaysWithTheLanternForExactlyOneMoreWatchAcrossReload()
    {
        var game = ScriptedCrew.BeforeCastle(Save, 47);
        await Accept(game, new GatherRumours(0));
        await Recruit(game);
        game = LegacyTown();
        await Send(game, "trestle-adit");
        for (int tick = 3; tick < 6; tick++) await PassWhileAway(game, tick);

        JsonNode Journey() => JsonNode.Parse(File.ReadAllText(Save))!["state"]!["expeditions"]![0]!["beneath"]!;
        var first = Journey();
        Assert.Equal("lantern", (string?)first["charged_lantern"]);
        var invalid = Path.Combine(dir.FullName, "wrong-lantern.json");
        first["charged_lantern"] = "lantern@99";
        File.WriteAllText(invalid, first.Root.ToJsonString());
        Assert.Throws<InvalidDataException>(() => GameSession.Load(invalid));

        game = GameSession.Load(Save);
        await PassWhileAway(game, 6);
        Assert.Null(Journey()["charged_lantern"]);
        var report = await Return(GameSession.Load(Save));
        Assert.Equal(6, Assert.Single(report.Log, o => o.Action == "LitLantern").Tick);
        Assert.Equal(8, report.Log.First(o => o.Action == "LitTorch").Tick);
        Assert.Contains("lantern", report.Returned.SelectMany(m => m.Supplies));
        Assert.DoesNotContain("lamp-oil", report.Returned.SelectMany(m => m.Supplies));
    }

    [Fact]
    public async Task LegacySecondEntranceSharesKilnWagesButNeedsItsOwnDirections()
    {
        const string adit = "trestle-adit", mouth = "reed-mouth";
        var game = ScriptedCrew.BeforeCastle(Save, 47);
        await Accept(game, new GatherRumours(0));
        await Recruit(game);
        game = LegacyTown();
        await Send(game, adit);
        var first = await Return(game);
        Assert.Single(first.Returned.SelectMany(m => m.Loot), p => p.Id == "kiln-wages");
        for (int tick = first.ReturnTick; tick < 28; tick++)
        {
            if (game.GetView().Visitor is { } v) await Accept(game, new AnswerIntroduction(tick, v.Id, false));
            await Accept(game, new GatherRumours(tick));
        }
        game = GameSession.Load(Save);
        var view = game.GetView();
        if (view.Visitor is { } visitor)
            view = await Accept(game, new AnswerIntroduction(view.Time.Tick, visitor.Id, false));
        Assert.Null(Map(view, mouth).EntranceRegionId);
        Assert.Empty(Map(view, mouth).Targets);
        Assert.Equal(Map(view, adit).Routes.ToArray(), Map(view, mouth).Routes.ToArray());
        var kiln = new ExpeditionBriefing(ExpeditionGoal.RecoverKnownTarget, TargetId: "kiln-bank");
        Assert.Null(game.PreviewParty(Pack(view), adit, kiln).Error);
        Assert.NotNull(game.PreviewParty(Pack(view), mouth, kiln).Error);
        await Send(game, mouth);
        var second = await Return(game);
        Assert.Contains(second.Log, o => o.Action == "DungeonRoomMapped" && o.Location == "kiln-bank");
        Assert.DoesNotContain(second.Log, o => o.Subject is "kiln-wages" or "pond-sluice-cue");
        var done = GameSession.Load(Save).GetView();
        Assert.Single(done.Library.SelectMany(e => e.Reports).SelectMany(r => r.Returned)
            .SelectMany(m => m.Loot), p => p.Id == "kiln-wages");
        Assert.Contains(Map(done, mouth).Targets, r => r.Id == "kiln-bank");
        Assert.Contains(Map(done, mouth).Targets, r => r.Id == "split-workings");
        Assert.Equal(Map(done, adit).Routes.ToArray(), Map(done, mouth).Routes.ToArray());
    }

    [Fact]
    public async Task MissingPartyCannotPublishPrivateFindsOrTeachRoutesOnReload()
    {
        const string adit = "trestle-adit";
        var game = ScriptedCrew.BeforeCastle(Save, 6);
        await Accept(game, new GatherRumours(0));
        await Recruit(game);
        game = LegacyTown();
        await Send(game, adit);
        for (int tick = 3; tick < 30; tick++)
        {
            if (game.GetView().Visitor is { } v) await Accept(game, new AnswerIntroduction(tick, v.Id, false));
            await Accept(game, new Pass(tick));
            if (tick == 19) game = GameSession.Load(Save);
        }
        var view = GameSession.Load(Save).GetView();
        var entry = Assert.Single(view.Library);
        Assert.Empty(entry.Reports);
        Assert.Equal(entry.Roster.ToArray(), entry.Disappeared.ToArray());
        Assert.Empty(Map(view, adit).Routes);
        Assert.Empty(Map(view, adit).Targets);
        Assert.Null(JournalProse.Render(view, new(3, 0)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RepeatedFindsSettleAndReplayAcrossLoadWithoutClaimingFinitePrizes(bool legacy)
    {
        var game = ScriptedCrew.BeforeCastle(Save, 6);
        await Accept(game, new GatherRumours(0));
        await Recruit(game);
        game = LegacyTown();
        var doc = JsonNode.Parse(File.ReadAllText(Save))!;
        var site = doc["state"]!["beneath"]!;
        if (legacy)
            foreach (var room in site["rooms"]!.AsArray()) room!.AsObject().Remove("find_rate");
        site["triggers"] = new JsonArray();
        site["stages"] = JsonNode.Parse("""
            [{"id":"loose-silver","options":[{"id":"collect","weight":1,"turns":1,"purpose":"treasure",
              "result":{"effects":[{"kind":"regional-find","id":"seam","value":"We chipped out the silver."}]}}]}]
            """);
        foreach (var table in site["wandering"]!.AsArray())
            foreach (var result in table!["results"]!.AsArray()) result!["stage"] = "loose-silver";
        File.WriteAllText(Save, doc.ToJsonString());
        game = GameSession.Load(Save);
        await Send(game, "trestle-adit");
        for (int tick = 3; tick < 7; tick++) await PassWhileAway(game, tick);
        var copy = Path.Combine(dir.FullName, "copy.json");
        await game.SaveCopyAsync(copy);
        var report = await Return(game);
        await Return(GameSession.Load(copy));
        Assert.Equal(File.ReadAllBytes(Save), File.ReadAllBytes(copy));
        var loot = report.Returned.SelectMany(m => m.Loot).ToArray();
        Assert.True(loot.Length >= 2);
        Assert.Equal(loot.Length, loot.DistinctBy(i => i.Id).Count());
        Assert.All(loot, item =>
        {
            var pickup = Assert.Single(report.Log, o => o.Subject == item.Id);
            int rate = legacy ? RegionalFind.Rate(pickup.Location)
                : site["rooms"]!.AsArray().Single(r => (string?)r!["id"] == pickup.Location)!["find_rate"]!.GetValue<int>();
            Assert.Equal(0, item.SilverValue % rate);
            Assert.InRange(item.SilverValue / rate, 2, 12);
            Assert.Equal(item.SilverValue, pickup.Value);
        });
        Assert.True(report.Settlement.TavernSilver > 0);
        Assert.Contains(report.Settlement.Awards, award => award.TreasureXp > 0);
        GameSession.Load(Save);
        doc = JsonNode.Parse(File.ReadAllText(Save))!;
        var trip = doc["state"]!["expeditions"]![0]!;
        Assert.Empty(trip["beneath"]!["claimed"]!.AsArray());
        var first = trip["entry"]!["reports"]![0]!["returned"]!.AsArray().SelectMany(m => m!["loot"]!.AsArray()).First();
        first!["silver_value"] = 9999;
        File.WriteAllText(Save, doc.ToJsonString());
        Assert.Throws<InvalidDataException>(() => GameSession.Load(Save));
    }

    [Fact]
    public async Task RejectsMissingEmbeddedSiteAndDisconnectedPrivateTrail()
    {
        var game = GameSession.NewBundledCampaign(Save, seed: 32);
        await Accept(game, new GatherRumours(0));
        await Recruit(game);
        await Send(game, "trestle-adit");
        for (int tick = 3; tick < 7; tick++) await PassWhileAway(game, tick);
        var doc = JsonNode.Parse(File.ReadAllText(Save))!;
        Assert.Equal(32, doc["save_version"]!.GetValue<int>());
        var state = doc["state"]!;
        var malformed = doc.DeepClone();
        malformed["state"]!.AsObject().Remove("beneath");
        File.WriteAllText(Save, malformed.ToJsonString());
        Assert.Throws<InvalidDataException>(() => GameSession.Load(Save));
        state["expeditions"]![0]!["beneath"]!["trail"] = new JsonArray("casting-line");
        File.WriteAllText(Save, doc.ToJsonString());
        Assert.Throws<InvalidDataException>(() => GameSession.Load(Save));
    }

    [Theory]
    [InlineData(32, "trestle-adit")]
    [InlineData(115, "reed-mouth")]
    public async Task SurveyRewardsThePartyWithoutMappingUnderground(int seed, string mouth)
    {
        var game = GameSession.NewBundledCampaign(Save, (ulong)seed);
        await Accept(game, new GatherRumours(0));
        await Recruit(game);
        var draft = Pack(game.GetView());
        await Accept(game, new StartExpeditionPreparation(2));
        await Accept(game, new Dispatch(2, draft, mouth, ExpeditionOrder.Explore)
            { Briefing = new(ExpeditionGoal.SurveySurface), Confirmed = true });
        var report = await Return(game);
        var view = GameSession.Load(Save).GetView();
        var map = Map(view, mouth);
        Assert.Empty(map.Regions);
        Assert.Null(map.EntranceRegionId);
        Assert.Empty(map.Targets);
        Assert.NotEmpty(map.FieldNotes);
        Assert.DoesNotContain(report.Log, o => o.Action == "DungeonRoomMapped");
        Assert.All(report.Returned.SelectMany(m => m.Loot), loot =>
            Assert.EndsWith(":surface-job", loot.Id));
        Assert.True(report.Settlement.TavernSilver > 0);
        Assert.Equal(20, Assert.Single(game.GetDeveloperDecisions(3), d => d.Context == mouth + "-surface")
            .Selection.EligibleActions.Length);
    }

    [Fact]
    public async Task FreshTrestleStaysShallowAndOnlyDeliveredReportsConveyDepth()
    {
        var game = ScriptedCrew.BeforeCastle(Save, 6);
        await Accept(game, new GatherRumours(0));
        await Recruit(game);
        const string mouth = "trestle-adit";
        await Send(game, mouth);
        for (int tick = 3; tick < 7; tick++) await PassWhileAway(game, tick);
        var away = Map(GameSession.Load(Save).GetView(), mouth);
        Assert.Equal(0, away.DepthOf("split-workings"));
        Assert.Empty(away.FieldNotes);
        var copy = Path.Combine(dir.FullName, "depth.json");
        await game.SaveCopyAsync(copy);
        var report = await Return(game);
        await Return(GameSession.Load(copy));
        Assert.Equal(File.ReadAllBytes(Save), File.ReadAllBytes(copy));
        var map = Map(GameSession.Load(Save).GetView(), mouth);
        Assert.Equal("split-workings", Assert.Single(map.Regions).Id);
        Assert.Equal(1, map.DepthOf("split-workings"));
        Assert.Equal(0, map.DepthOf("engine-cradle"));
        Assert.NotEmpty(map.FieldNotes);
        Assert.Contains(report.Log, o => o.Subject == "section-split-workings-0");
        Assert.DoesNotContain(report.Log, o => o.Action == "DungeonPassageMapped");
    }

    [Fact]
    public void GradedLootIsSkewedAndAlwaysBelowTheLens()
    {
        var grades = Enumerable.Range(1, 100).Select(RegionalFind.Grade).ToList();
        Assert.Equal(new[] { 50, 25, 15, 7, 2, 1 }, grades.GroupBy(g => g.Multiple).Select(g => g.Count()));
        Assert.Equal(48000, grades.Max(g => g.Multiple) * 2000);
        var room = new DungeonRoom("engine-cradle", "Engine Cradle", new("id", "text")) { Depth = 5, FindRate = 2000 };
        Assert.All(grades, grade => Assert.Equal(grade.Kind, RegionalFind.KindFor(room, 2000 * grade.Multiple, false)));
        Assert.Null(RegionalFind.KindFor(room, 6000, false));
    }

    [Fact]
    public void StandalonePointcrawlCannotBypassRegionalTravel()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "content", "dungeons", "beneath-sterzing.json");
        Assert.Throws<InvalidDataException>(() => GameSession.NewWithContent(path, Save));
        Assert.False(File.Exists(Save));
    }

    [Theory]
    [InlineData(4811, "trestle-adit", "reed-mouth")]
    [InlineData(11867, "reed-mouth", "trestle-adit")]
    public async Task RoadConversationOnlyGivesDirectionsToTheOtherMouthOnReturn(int seed, string id, string other)
    {
        var game = ScriptedCrew.BeforeCastle(Save, (ulong)seed);
        var opening = await Accept(game, new GatherRumours(0));
        Assert.Equal(id, Assert.Single(opening.Destinations, d => d.Megadungeon != null).Id);
        await Recruit(game);
        game = LegacyTown();
        var traveller = game.GetView().Roster.First().Person.Id;
        var party = new PartyDraft([traveller], ["lantern", "lamp-oil"]) { SupplyQuantities = [new("rations", 2)] };
        await Accept(game, new StartExpeditionPreparation(2));
        await Accept(game, new Dispatch(2, party, id, ExpeditionOrder.Explore));
        await Accept(game, new Pass(3));
        await PassWhileAway(game, 4);
        game = GameSession.Load(Save);
        Assert.DoesNotContain(game.GetView().Destinations, d => d.Id == other);
        var report = await Return(game);
        Assert.Contains(report.Log, o => o.Action == "RoadRumourHeard" && o.Tick == 5 && o.Subject == "road-rumour-" + other);
        var view = GameSession.Load(Save).GetView();
        Assert.Contains(view.RegionalMap.Routes, r => r.DestinationId == other);
        Assert.Empty(Map(view, other).Targets);
        Assert.Null(Map(view, other).EntranceRegionId);
    }
}
