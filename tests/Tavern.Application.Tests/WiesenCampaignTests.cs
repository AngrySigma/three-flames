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

public sealed class WiesenCampaignTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("wiesen-campaign-");
    private string Save => Path.Combine(directory.FullName, "town.json");
    private string Candidate => Path.Combine(directory.FullName, "dungeons", "wiesen.json");

    public WiesenCampaignTests()
    {
        string content = Path.Combine(AppContext.BaseDirectory, "content");
        foreach (string source in Directory.EnumerateFiles(content, "*.json", SearchOption.AllDirectories))
        {
            string target = Path.Combine(directory.FullName, Path.GetRelativePath(content, source));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(source, target);
        }
        Assert.True(File.Exists(Candidate), "The terminal campaign must ship the authored Icehouse.");
    }

    [Fact]
    public async Task BundledAndFileCampaignsShareTheSameSecretAndTownBridge()
    {
        var terminal = Start();
        string bundledSave = Path.Combine(directory.FullName, "bundled.json");
        var bundled = GameSession.NewBundledCampaign(bundledSave, seed: 4);
        Assert.Equal(File.ReadAllBytes(Save), File.ReadAllBytes(bundledSave));

        foreach (var game in new[] { terminal, bundled })
        {
            Assert.Equal(new[] { "thuins-old-quarry" }, game.GetView().Destinations.Select(d => d.Id).Order());
            Assert.DoesNotContain("wiesen-site", game.GetView().RegionalMap.WaypointIds);
            var result = await game.CommitAsync(new GatherRumours(0));
            Assert.True(result.Committed, result.Error);
            var site = Assert.Single(result.View.Destinations, d => d.Id == "wiesen");
            Assert.Equal("The Icehouse of the Blue Wren", site.Name);
            Assert.Empty(site.DungeonKnowledge!.Rooms);
            var map = result.View.RegionalMap;
            Assert.Equal("wiesen-site", Assert.Single(map.Destinations, d => d.Id == site.Id).WaypointId);
            var route = Assert.Single(map.Routes, r => r.DestinationId == site.Id);
            Assert.Equal(new[] { "town-east-fork--sterzing", "town-east-fork--wiesen", "wiesen--wiesen-site" },
                route.ConnectionIds.ToArray());
            Assert.Equal("town-bridge", Assert.Single(map.Connections, c => c.Id == "town-east-fork--wiesen").CrossingId);
        }
        Assert.Equal(File.ReadAllBytes(Save), File.ReadAllBytes(bundledSave));
    }

    private GameSession Start(bool funded = false) => GameSession.NewCampaign(directory.FullName, Save, 4, fundedMarket: funded);

    [Fact]
    public void OnlyTheUsableIceTongsKeepTheirOwnItemAmongWiesenFinds()
    {
        _ = Start();
        var town = JsonNode.Parse(File.ReadAllText(Save))!["state"]!.Deserialize<Tavern.Core.Simulation.TownState>(
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower })!;
        Assert.NotNull(town.Dungeon);
        var site = Assert.IsType<DungeonSite>(town.Wiesen);
        Assert.Contains(site.Pickups, p => p.Id == "wiesen-tongs");
        foreach (var pickup in site.Pickups)
        {
            var kind = pickup.Kind == "coins" ? LootKind.Coins : LootKind.Valuable;
            var item = new RecoveredLoot(pickup.Id, kind, pickup.Silver).CarriedItem(town);
            if (pickup.Id == "wiesen-tongs")
                Assert.Equal((pickup.Id, pickup.Name), (item.Id, item.Name));
            else
                Assert.Same(TownFixtures.Treasure, item);
        }
    }

    [Theory]
    [InlineData("wiesen-tongs", "a pair of silver ice tongs")]
    [InlineData("wiesen-offerings", "Treasure · 95 Gulden")]
    [InlineData("wiesen-box", "Treasure · 120 Gulden")]
    public async Task WiesenMemorialUsesTheWitnessedFindAndSharedArt(string id, string label)
    {
        // Put the find and a fatal trap on the threshold so the same party witnesses each case.
        var site = JsonNode.Parse(File.ReadAllText(Candidate))!;
        var pickup = site["pickups"]!.AsArray().Single(p => p!["id"]!.GetValue<string>() == id)!;
        pickup["room"] = "wiesen-1-door";
        pickup["hidden"] = false;
        site["triggers"]!.AsArray().Add(JsonNode.Parse("""
            {"id":"ice-fall","activation":"entry","location":"wiesen-1-door","stage":"ice-fall-stage",
             "cue":{"id":"ice-fall-cue","text":"Ice cracked overhead."}}
            """));
        site["stages"]!.AsArray().Add(JsonNode.Parse($$"""
            {"id":"ice-fall-stage","options":[{"id":"fall","weight":1,"turns":0,"result":{"effects":[
              {"kind":"take","id":"{{id}}"},
              {"kind":"damage","id":"impact","value":"Ice struck {actor}.","damage":{"dice":6,"faces":12,"direct_wounds":true} },
              {"kind":"withdraw","id":"home"}]} }]}
            """));
        File.WriteAllText(Candidate, site.ToJsonString());

        var game = Start(funded: true);
        await Commit(new GatherRumours(0));
        await Commit(new StartRecruitment(1));
        foreach (var applicant in game.GetView().Applicants.Where(a => a.Person.Level == 1).Take(4))
            await Commit(new Offer(1, applicant.Person.Id, OfferTerms.Improved));
        await Commit(new FinishRecruitment(1));
        await Commit(new StartExpeditionPreparation(2));
        var party = new PartyDraft([.. game.GetView().Roster.Select(h => h.Person.Id)], ["lantern", "lamp-oil"]);
        await Commit(new Dispatch(2, party, "wiesen", ExpeditionOrder.Explore));
        await Commit(new Pass(3));
        Assert.Null(game.GetView().Visitor); // Only Thuins and Wiesen are known.
        await Commit(new Pass(4));
        Assert.Empty(game.GetView().Memorial);
        await Commit(new Pass(5));

        var memorial = Assert.Single(GameSession.Load(Save).GetView().Memorial);
        var find = Assert.Single(memorial.Equipment.Carried, i => i.Id == id);
        Assert.Equal((label, "treasure"), (find.Name, find.ArtKey));

        async Task Commit(TownCommand command)
        {
            var result = await game.CommitAsync(command);
            Assert.True(result.Committed, $"{command}: {result.Error}");
        }
    }

    [Fact]
    public async Task PrivateLeadTwoQuietTripsAndIndependentLinkedQuarriesSurviveReplay()
    {
        var game = Start(funded: true);
        Assert.Equal(new[] { "thuins-old-quarry" }, game.GetView().Destinations.Select(d => d.Id).Order());
        Assert.DoesNotContain("wiesen-1-door", game.GetView().KnownLocations);
        Assert.DoesNotContain("wiesen-site", game.GetView().RegionalMap.WaypointIds);
        var draft = new PartyDraft(["recruit-1"], ["lantern"]);
        Assert.Null(game.PreviewParty(draft, "wiesen").Party);
        await Commit(new GatherRumours(0));
        var lead = Assert.Single(game.GetView().Rumours);
        Assert.Equal("wiesen-dairymaid", lead.Hearing.Id);
        Assert.Equal(new[] { "wiesen-1-door", "wiesen-approach" }, lead.Grants.Order());
        var destination = game.GetView().Destinations.Single(d => d.Id == "wiesen");
        Assert.Empty(destination.DungeonKnowledge!.Rooms);
        Assert.Empty(destination.DungeonKnowledge.Finds);
        Assert.Equal(941, destination.DungeonKnowledge.Anchor.X);
        Assert.Equal(685, destination.DungeonKnowledge.Anchor.Y);
        Assert.DoesNotContain(game.GetView().Destinations, d => d.Id == "ktt-old-quarry");
        Assert.Equal(3, Assert.Single(game.GetView().RegionalMap.Routes, r => r.DestinationId == "wiesen").ConnectionIds.Length);
        Assert.Equal(3, WiesenRoad().Length);
        Assert.All(WiesenRoad(), c => Assert.Equal(RegionalConnectionKnowledge.Rumoured, c.Knowledge));

        await Commit(new StartRecruitment(1));
        foreach (var a in game.GetView().Applicants.Where(a => a.Person.Level == 1).Take(4))
            await Commit(new Offer(1, a.Person.Id, OfferTerms.Improved));
        await Commit(new FinishRecruitment(1));
        for (int visit = 0; visit < 2; ++visit)
        {
            var view = game.GetView();
            int tick = view.Time.Tick;
            var party = new PartyDraft([.. view.Roster.Where(h => h.Status == Whereabouts.InTown &&
                h.Condition?.Mobile == true).Select(h => h.Person.Id)], ["lantern"]) { SupplyQuantities = [new("lamp-oil", 1), new("torch", 2)] };
            var goal = new ExpeditionBriefing(ExpeditionGoal.GetTheGold);
            Assert.Null(game.PreviewParty(party, "wiesen", goal).Error);
            await Commit(new StartExpeditionPreparation(tick));
            await Commit(new Dispatch(tick, party, "wiesen", ExpeditionOrder.Explore) { Briefing = goal });
            int departure = tick + 1;
            Assert.Equal(departure + 3, game.GetView().Library.Last().ExpectedReturnTick);
            await Commit(new Pass(departure));
            string copy = Path.Combine(directory.FullName, "branch.json");
            await game.SaveCopyAsync(copy);
            var replay = GameSession.Load(copy);
            await Commit(new Pass(departure + 1));
            if (visit == 0)
            {
                Assert.Empty(game.GetView().Library.Last().Reports);
                Assert.All(WiesenRoad(), c => Assert.Equal(RegionalConnectionKnowledge.Rumoured, c.Knowledge));
            }
            await Commit(new Pass(departure + 2));
            for (int step = 1; step <= 2; step++) await Apply(replay, new Pass(departure + step));
            Assert.Equal(File.ReadAllBytes(Save), File.ReadAllBytes(copy));
            var report = Assert.Single(game.GetView().Library.Last().Reports);
            Assert.Equal(departure + 3, report.ReturnTick);
            Assert.Single(report.Log, o => o.Action == "TravelOut" && o.Location == "wiesen-approach");
            Assert.Single(report.Log, o => o.Action == "TravelHome" && o.Location == "wiesen-approach");
            Assert.All(WiesenRoad(), c => Assert.Equal(RegionalConnectionKnowledge.Witnessed, c.Knowledge));
            Assert.DoesNotContain(game.GetView().Destinations, d => d.Id == "ktt-old-quarry");
            Assert.Contains(game.GetView().Destinations, d => d.Id == "thuins-old-quarry");
            Assert.Contains(game.GetView().Destinations.Single(d => d.Id == "wiesen").DungeonKnowledge!.Rooms,
                r => r.Id == "wiesen-1-door");
        }
        var first = game.GetDeveloperDungeonDelve(3)!.World;
        var second = game.GetDeveloperDungeonDelve(7)!.World;
        Assert.All(first.Flags, f => Assert.Contains(f, second.Flags));
        Assert.All(first.Objects.Where(o => o.Claim == 3), item =>
            Assert.Contains(second.Objects, later => later.Id == item.Id && later.Claim == 3));
        var claims = game.GetView().Library.SelectMany(t => t.Reports).SelectMany(r => r.Returned)
            .SelectMany(m => m.Loot).Where(i => i.Id.StartsWith("wiesen-", StringComparison.Ordinal)).ToArray();
        Assert.NotEmpty(claims);
        Assert.Equal(claims.Length, claims.DistinctBy(i => i.Id).Count());

        var paidSave = File.ReadAllBytes(Save);
        var prize = second.Objects.Single(o => o.Id == claims[0].Id);
        int visitPaid = prize.Claim == 3 ? 0 : 1;
        for (int visit = visitPaid; visit < 2; visit++)
        {
            var document = JsonNode.Parse(paidSave)!;
            var world = document["state"]!["expeditions"]![visit]!["dungeon_delve"]!["world"]!;
            var item = world["objects"]!.AsArray().Single(o => o!["id"]!.GetValue<string>() == prize.Id)!;
            item["claim"] = null;
            item["exposed"] = false;
            item["room"] = "wiesen-1-door";
            string edited = Path.Combine(directory.FullName, "reset-stock.json");
            File.WriteAllText(edited, document.ToJsonString());
            var before = File.ReadAllBytes(edited);
            Assert.Throws<InvalidDataException>(() => GameSession.Load(edited));
            Assert.Equal(before, File.ReadAllBytes(edited));
        }

        var returning = game.GetView();
        var quarryParty = new PartyDraft([.. returning.Roster.Where(h => h.Status == Whereabouts.InTown &&
            h.Condition?.Mobile == true).Select(h => h.Person.Id)], ["lantern"]) { SupplyQuantities = [new("lamp-oil", 1)] };
        int start = returning.Time.Tick;
        await Commit(new StartExpeditionPreparation(start));
        await Commit(new Dispatch(start, quarryParty, "thuins-old-quarry", ExpeditionOrder.Explore));
        await Commit(new Pass(start + 1));
        await Commit(new Pass(start + 2));
        Assert.DoesNotContain(game.GetView().Destinations, d => d.Id == "ktt-old-quarry");
        await Commit(new Pass(start + 3));
        var linked = game.GetView();
        Assert.Equal(new[] { "ktt-old-quarry", "thuins-old-quarry", "wiesen" }, linked.Destinations.Select(d => d.Id).Order());
        Assert.Empty(linked.Destinations.Single(d => d.Id == "ktt-old-quarry").DungeonKnowledge!.Rooms);
        Assert.Equal(returning.Destinations.Single(d => d.Id == "wiesen").DungeonKnowledge!.Rooms.ToArray(),
            linked.Destinations.Single(d => d.Id == "wiesen").DungeonKnowledge!.Rooms.ToArray());

        var otherParty = new PartyDraft([.. linked.Roster.Where(h => h.Status == Whereabouts.InTown &&
            h.Condition?.Mobile == true).Select(h => h.Person.Id)], ["lantern"]) { SupplyQuantities = [new("lamp-oil", 1)] };
        int next = linked.Time.Tick;
        await Commit(new StartExpeditionPreparation(next));
        await Commit(new Dispatch(next, otherParty, "ktt-old-quarry", ExpeditionOrder.Explore));
        for (int step = 1; step <= 3; step++) await Commit(new Pass(next + step));
        var quarry = Assert.IsType<DungeonDelveRecord>(game.GetDeveloperDungeonDelve(next + 1)).World;
        Assert.DoesNotContain(quarry.Objects, item => item.Id.StartsWith("wiesen-", StringComparison.Ordinal));
        Assert.Equal(second.Objects.ToArray(), game.GetDeveloperDungeonDelve(7)!.World.Objects.ToArray());

        var node = JsonNode.Parse(File.ReadAllText(Save))!;
        node["state"]!["expeditions"]![0]!["entry"]!["destination"] = "ktt-old-quarry";
        File.WriteAllText(Save, node.ToJsonString());
        Assert.Throws<InvalidDataException>(() => GameSession.Load(Save));

        RegionalConnectionView[] WiesenRoad() => game.GetView().RegionalMap.Connections
            .Where(c => c.Id.Contains("town-east-fork") || c.Id.Contains("wiesen")).ToArray();

        async Task Commit(TownCommand command)
        {
            await Apply(game, command);
            game = GameSession.Load(Save);
        }

        static async Task Apply(GameSession session, TownCommand command)
        {
            if (session.GetView().Visitor is { } guest)
                Assert.True((await session.CommitAsync(new AnswerIntroduction(command.ExpectedTick, guest.Id, false))).Committed);
            var result = await session.CommitAsync(command);
            Assert.True(result.Committed, $"{command}: {result.Error}");
        }
    }

    [Fact]
    public void EmbeddedSiteIsRequiredByItsSaveAndLegacyCampaignKeepsItsOriginalPool()
    {
        File.Delete(Path.Combine(directory.FullName, "dungeons", "beneath-sterzing.json"));
        _ = Start();
        var candidate = JsonNode.Parse(File.ReadAllText(Save))!;
        Assert.Equal(29, candidate["save_version"]!.GetValue<int>());
        File.Delete(Candidate);
        Assert.True(GameSession.Load(Save).GetView().Rumours.IsEmpty);
        candidate["state"]!.AsObject().Remove("wiesen");
        File.WriteAllText(Save, candidate.ToJsonString());
        Assert.Throws<InvalidDataException>(() => GameSession.Load(Save));
        _ = Start();
        var legacy = File.ReadAllBytes(Save);
        Assert.Equal(28, JsonNode.Parse(legacy)!["save_version"]!.GetValue<int>());
        File.Copy(Path.Combine(directory.FullName, "dungeons", "keep-them-at-table.json"), Candidate);
        Assert.Throws<InvalidDataException>(() => Start());
        Assert.Equal(legacy, File.ReadAllBytes(Save));
        Assert.Equal("thuins-old-quarry", Assert.Single(GameSession.Load(Save).GetView().Destinations).Id);
    }

    [Theory]
    [InlineData("weight")]
    [InlineData("duplicate-pickup")]
    [InlineData("travel")]
    public void IncompatibleCandidateIsRejectedBeforeCreatingASave(string change)
    {
        var site = JsonNode.Parse(File.ReadAllText(Candidate))!;
        if (change == "weight") site["rumours"]![0]!["weight"] = 9;
        if (change == "travel") site["approach"]!["outward_watches"] = 2;
        if (change == "duplicate-pickup")
        {
            var linked = JsonNode.Parse(File.ReadAllText(Path.Combine(directory.FullName, "dungeons", "keep-them-at-table.json")))!;
            site["pickups"]![0]!["id"] = linked["pickups"]![0]!["id"]!.DeepClone();
        }
        File.WriteAllText(Candidate, site.ToJsonString());
        Assert.Throws<InvalidDataException>(() => Start());
        Assert.False(File.Exists(Save));
    }

    public void Dispose() => directory.Delete(true);
}
