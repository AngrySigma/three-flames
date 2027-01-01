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

public sealed class DungeonPointcrawlTests : IDisposable
{
    private const string Destination = "keep-them-at-table";
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("pointcrawl-");
    private static readonly string Fixture = FixturePath("shallow");
    private static string FixturePath(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", "pointcrawl-" + name + ".json");
    private static readonly string[] Roster = ["fighter", "cleric", "archer", "specialist"];

    [Fact]
    public async Task OldQuarryApproachIsPublishedWithItsRumourAndWitnessedOnlyOnReturn()
    {
        string pack = Path.Combine(directory.FullName, "regional.json");
        File.WriteAllText(pack, File.ReadAllText(Fixture).Replace(Destination, "ktt-old-quarry")
            .Replace("ktt-approach", "ktt-quarry-approach"));
        var game = GameSession.NewWithContent(pack, seed: 63);
        Assert.Empty(game.GetView().RegionalMap.Destinations);
        await Commit(game, new GatherRumours(0));
        var map = game.GetView().RegionalMap;
        var route = Assert.Single(map.Routes);
        Assert.Equal("ktt-quarry-approach", route.Id);
        Assert.Equal("ktt-old-quarry", route.DestinationId);
        Assert.Equal("thuins-quarry", Assert.Single(map.Destinations).WaypointId);
        Assert.Equal(new[] { "sterzing--thuins-fork", "thuins-fork--thuins-quarry" }, route.ConnectionIds);
        Assert.All(map.Connections, c => Assert.Equal(RegionalConnectionKnowledge.Rumoured, c.Knowledge));
        await Hire(game, 1);
        await Commit(game, new StartExpeditionPreparation(2));
        await Commit(game, new Dispatch(2, new([.. Roster], ["torch"]), route.DestinationId, ExpeditionOrder.Explore)
            { Briefing = new(ExpeditionGoal.GetTheGold) });
        await PassTo(game, 5);
        Assert.All(game.GetView().RegionalMap.Connections, c => Assert.Equal(RegionalConnectionKnowledge.Rumoured, c.Knowledge));
        await PassTo(game, 6);
        Assert.All(game.GetView().RegionalMap.Connections, c => Assert.Equal(RegionalConnectionKnowledge.Witnessed, c.Knowledge));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AuthoredLocalCupTaskCanFreeACompanionBeforeTheOriginPartyReturns(bool freshOrder)
    {
        string pack = Path.Combine(directory.FullName, "local-cup.json");
        string save = Path.Combine(directory.FullName, "local-cup-save.json");
        var fixture = JsonNode.Parse(File.ReadAllText(FixturePath("supper")).Replace("\"kind\": \"capture\"", "\"kind\": \"capture-and-stay\""))!;
        if (freshOrder)
        {
            var stages = fixture["stages"]!.AsArray();
            var fill = stages[4]!["options"]![0]!["result"]!;
            fill["effects"] = JsonNode.Parse("""[{"kind":"release-and-stay","id":"cup"}]""");
            fill["next"] = "ktt-fresh-order";
            stages.Add(JsonNode.Parse("""
                { "id": "ktt-fresh-order", "options": [
                  { "id": "new-order", "weight": 1, "turns": 0,
                    "requires": { "set": [], "clear": [], "no_captive": true },
                    "result": { "effects": [{ "kind": "capture", "id": "encore" }] } }
                ] }
                """));
        }
        File.WriteAllText(pack, fixture.ToJsonString());
        var game = GameSession.NewWithContent(pack, save, seed: 15);
        await Commit(game, new GatherRumours(0));
        await Hire(game, 1);
        await Commit(game, new StartExpeditionPreparation(2));
        // The fighter takes the burning lamp into captivity. The cleric needs separate light.
        var draft = new PartyDraft([.. Roster], ["lantern", "lamp-oil"]) { SupplyQuantities = [new("torch", 1)] };
        var cleric = game.PreviewParty(draft, Destination).Party!.Formation.Single(c => c.Member.Id == "cleric");
        Assert.Contains(cleric.Supplies, item => item.Id == "torch");
        await Commit(game, new Dispatch(2, draft, Destination, ExpeditionOrder.Explore));
        await PassTo(game, 5);
        var delve = game.GetDeveloperDungeonDelve(3)!;
        Assert.Contains(delve.Turns, t => t.Action == "repair");
        Assert.Contains(delve.Turns, t => t.Action == "divert");
        Assert.Contains(delve.Turns, t => t.Action == "fill");
        Assert.Equal("torch", delve.Turns.Single(t => t.Action == "repair").LightSource);
        game = GameSession.Load(save);
        await PassTo(game, 6);
        var report = Assert.Single(Assert.Single(game.GetView().Library).Reports);
        Assert.Contains(report.Log, o => o.Action == "FreedCaptive" && o.Subject == "fighter");
        if (freshOrder)
        {
            Assert.Equal(Roster.Where(id => id != "cleric").Order(), report.Returned.Select(m => m.Id).Order());
            Assert.Equal("cleric", Assert.Single(Knowledge(game).Rescues).PersonId);
        }
        else
        {
            Assert.Equal(Roster.Order(), report.Returned.Select(m => m.Id).Order());
            Assert.Empty(Knowledge(game).Rescues);
        }
    }

    [Fact]
    public async Task LoosePlacementDropsACarriedFittingWithoutClaimingOrDestroyingIt()
    {
        var fixture = JsonNode.Parse(File.ReadAllText(FixturePath("bindings")))!;
        var opening = fixture["stages"]![0]!["options"]!.AsArray();
        opening.RemoveAt(0);
        var effects = opening[0]!["result"]!["effects"]!.AsArray();
        effects.Add(new JsonObject { ["kind"] = "take", ["id"] = "ktt-demo-blank" });
        effects.Add(new JsonObject { ["kind"] = "place-loose", ["id"] = "ktt-demo-blank" });
        effects.Add(new JsonObject { ["kind"] = "withdraw", ["id"] = "ktt-blank-loose" });
        string pack = Path.Combine(directory.FullName, "loose.json");
        string save = Path.Combine(directory.FullName, "loose-save.json");
        File.WriteAllText(pack, fixture.ToJsonString());
        var game = GameSession.NewWithContent(pack, save, seed: 4);
        await Commit(game, new GatherRumours(0));
        await Hire(game, 1);
        await Commit(game, new StartExpeditionPreparation(2));
        await Commit(game, Send(2, new([.. Roster], ["lantern", "lamp-oil"])));
        await PassTo(game, 6);
        game = GameSession.Load(save);
        var blank = game.GetDeveloperDungeonDelve(3)!.World.Objects.Single(o => o.Id == "ktt-demo-blank");
        Assert.Equal("ktt-demo-ward", blank.Room);
        Assert.True(blank.Exposed);
        Assert.False(blank.Bound);
        Assert.Null(blank.Claim);
        var report = Assert.Single(Assert.Single(game.GetView().Library).Reports);
        Assert.DoesNotContain(report.Returned.SelectMany(m => m.Loot), i => i.Id == blank.Id);
        Assert.Contains(report.Log, o => o.Action == "DungeonPickupPlaced" && o.Subject == blank.Id);
        Assert.False(Knowledge(game).Finds.Single(f => f.Id == blank.Id).Collected);
        Assert.Contains(game.GetView().Destinations.Single(d => d.Id == Destination).Briefings.IndividualInstructions,
            option => option.SubjectId == blank.Id);
    }

    [Fact]
    public async Task ReturnedPropCanBeIssuedInstalledAndRecoveredWithoutDuplicatingCommonProperty()
    {
        const string prop = "ktt-demo-blank";
        var fixture = JsonNode.Parse(File.ReadAllText(FixturePath("bindings")))!;
        fixture["pickups"]![1]!["silver"] = 0;
        fixture["pickups"]![1]!["kind"] = "equipment";
        fixture["triggers"]![0]!.AsObject().Remove("requires");
        fixture["stages"] = JsonNode.Parse("""
            [{ "id": "ktt-demo-open-choice", "options": [
              { "id": "recover-prop", "weight": 1, "turns": 1,
                "requires": { "set": [], "clear": ["ktt-demo-open"] },
                "result": { "effects": [{ "kind": "take", "id": "ktt-demo-blank" },
                  { "kind": "set-flag", "id": "ktt-demo-open" }, { "kind": "withdraw", "id": "ktt-home" }] } },
              { "id": "mount-prop", "weight": 1, "turns": 1,
                "requires": { "set": ["ktt-demo-open"], "clear": ["ktt-demo-blank-in-place"], "item": "ktt-demo-blank" },
                "result": { "effects": [{ "kind": "bind", "id": "ktt-demo-blank" },
                  { "kind": "set-flag", "id": "ktt-demo-blank-in-place" }, { "kind": "withdraw", "id": "ktt-home" }] } },
              { "id": "recover-fitted-prop", "weight": 1, "turns": 1,
                "requires": { "set": ["ktt-demo-blank-in-place"], "clear": [] },
                "result": { "effects": [{ "kind": "expose", "id": "ktt-demo-blank" },
                  { "kind": "take", "id": "ktt-demo-blank" }, { "kind": "withdraw", "id": "ktt-home" }] } }
            ] }]
            """);
        string pack = Path.Combine(directory.FullName, "prop.json");
        string save = Path.Combine(directory.FullName, "prop-save.json");
        File.WriteAllText(pack, fixture.ToJsonString());
        var game = GameSession.NewWithContent(pack, save, seed: 4);
        await Commit(game, new GatherRumours(0));
        await Hire(game, 1);
        var issued = new PartyDraft([.. Roster], ["lantern", prop]) { SupplyQuantities = [new("lamp-oil", 1)] };
        Assert.NotNull(game.PreviewParty(issued, Destination).Error);

        foreach (int tick in new[] { 2, 6, 10 })
        {
            await Commit(game, new StartExpeditionPreparation(tick));
            await Commit(game, Send(tick, tick == 6 ? issued : new([.. Roster], ["lantern"]) { SupplyQuantities = [new("lamp-oil", 1)] }));
            await PassTo(game, tick + 4);
            game = GameSession.Load(save);
            var item = game.GetDeveloperDungeonDelve(tick + 1)!.World.Objects.Single(o => o.Id == prop);
            Assert.Equal(tick == 6, item.Bound);
            Assert.Equal(tick == 6 ? null : tick + 1, item.Claim);
            Assert.Equal(tick == 6, game.PreviewParty(issued, Destination).Error != null);
        }
        var reports = game.GetView().Library.SelectMany(e => e.Reports).ToArray();
        Assert.Single(reports.SelectMany(r => r.Settlement.CommonProperty), i => i.Id == prop);
        Assert.Contains(reports[2].Returned.SelectMany(m => m.Supplies), id => id == prop);
        Assert.Empty(reports[2].Returned.SelectMany(m => m.Loot));
    }

    [Fact]
    public async Task EmptyPackSqueezeStagesLongPersonalGearAndSuppliesAndRetrievesThemOnReturn()
    {
        var fixture = JsonNode.Parse(File.ReadAllText(Fixture))!;
        fixture["rooms"]!.AsArray().RemoveAt(2);
        fixture["edges"]!.AsArray().RemoveAt(1);
        fixture["edges"]![0]!["access"] = "empty-pack";
        foreach (string field in new[] { "pickups", "flags", "triggers", "stages", "objectives", "wandering" }) fixture[field] = new JsonArray();
        foreach (var room in fixture["rooms"]!.AsArray()) room!.AsObject().Remove("wandering");
        string pack = Path.Combine(directory.FullName, "staging.json");
        string save = Path.Combine(directory.FullName, "staging-save.json");
        File.WriteAllText(pack, fixture.ToJsonString());
        var game = GameSession.NewWithContent(pack, save, seed: 63);
        await Commit(game, new GatherRumours(0));
        await Hire(game, 1);
        await Commit(game, new StartExpeditionPreparation(2));
        var draft = new PartyDraft([.. Roster], ["lantern", "lamp-oil"]) { SupplyQuantities = [new("pole", 2)] };
        await Commit(game, Send(2, draft));
        await PassTo(game, 6);
        game = GameSession.Load(save);
        var delve = game.GetDeveloperDungeonDelve(3)!;
        Assert.Empty(delve.World.StagedGear);
        Assert.All(delve.Turns.Where(t => t.Action == "move"), t => Assert.Equal(Roster.Order(), t.CrossingOrder.Order()));
        var report = Assert.Single(Assert.Single(game.GetView().Library).Reports);
        Assert.Contains(report.Log, o => o.Subject == "bow" && o.DungeonText!.Contains("left"));
        Assert.Contains(report.Log, o => o.Subject == "bow" && o.DungeonText!.Contains("collected"));
        Assert.Contains(game.GetView().Roster.Single(a => a.Person.Id == "archer").Person.Equipped, i => i.Id == "bow");
        Assert.Equal(2, report.Returned.SelectMany(m => m.Supplies).Count(id => id.StartsWith("pole")));

        // Fork a prior return in which one pole and the bow remained at the
        // entrance-side cache. Neither original owner joins the second party.
        var boundary = JsonNode.Parse(File.ReadAllText(save))!;
        var origin = boundary["state"]!["expeditions"]![0]!;
        var returned = origin["entry"]!["reports"]![0]!["returned"]!.AsArray();
        var archer = returned.Single(m => m!["id"]!.GetValue<string>() == "archer")!;
        archer["personal_kit"] = new JsonArray();
        var poleOwner = returned.First(m => m!["supplies"]!.AsArray().Any(id => id!.GetValue<string>().StartsWith("pole")))!;
        var pole = poleOwner["supplies"]!.AsArray().First(id => id!.GetValue<string>().StartsWith("pole"))!;
        string poleId = pole.GetValue<string>(), ownerId = poleOwner["id"]!.GetValue<string>();
        poleOwner["supplies"]!.AsArray().Remove(pole);
        var staged = origin["dungeon_delve"]!["world"]!["staged_gear"]!.AsArray();
        staged.Add(new JsonObject { ["owner_id"] = ownerId, ["id"] = poleId, ["room"] = "ktt-mouth", ["personal"] = false });
        staged.Add(new JsonObject { ["owner_id"] = "archer", ["id"] = "bow", ["room"] = "ktt-mouth", ["personal"] = true });
        File.WriteAllText(save, boundary.ToJsonString());
        game = GameSession.Load(save);
        Assert.Equal("A selected supply is unavailable.", game.PreviewParty(new(["cleric"], [poleId]), Destination).Error);
        string[] visitors = Roster.Where(id => id != "archer" && id != ownerId).ToArray();
        await Commit(game, new StartExpeditionPreparation(6));
        await Commit(game, Send(6, new([.. visitors], ["lantern"]) { SupplyQuantities = [new("lamp-oil", 1)] }));
        await PassTo(game, 10);
        game = GameSession.Load(save);
        Assert.Empty(game.GetDeveloperDungeonDelve(7)!.World.StagedGear);
        var recovered = Assert.Single(game.GetView().Library[1].Reports);
        Assert.Contains(recovered.Returned.SelectMany(m => m.Supplies), id => id == poleId);
        Assert.Contains(recovered.Settlement.CommonProperty, i => i.Id == "kit:archer:bow" && i.TreasureXp == 0);
        Assert.DoesNotContain(game.GetView().Roster.Single(a => a.Person.Id == "archer").Person.Equipped, i => i.Id == "bow");
        var issue = new PartyDraft([.. visitors], [poleId, "kit:archer:bow", "lantern"]) { SupplyQuantities = [new("lamp-oil", 1)] };
        Assert.Null(game.PreviewParty(issue, Destination).Error);
        await Commit(game, new StartExpeditionPreparation(10));
        await Commit(game, Send(10, issue));
        await PassTo(game, 14);
        game = GameSession.Load(save);
        Assert.Single(game.GetView().CommonProperty, i => i.Id == "kit:archer:bow");
    }

    [Fact]
    public async Task PorterTransferChecksOnlyAReceiverWhoOccupiesTheDeliverySquare()
    {
        string pack = Path.Combine(directory.FullName, "receiving.json");
        File.WriteAllText(pack, File.ReadAllText(FixturePath("porter")).Replace("\"kind\": \"move-item\"", "\"kind\": \"deliver-load\""));
        bool sawClear = false, sawInjury = false;
        foreach (ulong seed in new ulong[] { 4, 15, 32, 63, 68, 136, 143, 444, 836, 1250, 2017, 2161 })
        {
            string save = Path.Combine(directory.FullName, "receiving-" + seed + ".json");
            var game = GameSession.NewWithContent(pack, save, seed);
            await Commit(game, new GatherRumours(0));
            await Hire(game, 1);
            await Commit(game, new StartExpeditionPreparation(2));
            await Commit(game, Send(2, new([.. Roster], ["lantern", "lamp-oil"])));
            await PassTo(game, 6);
            game = GameSession.Load(save);
            var delve = game.GetDeveloperDungeonDelve(3)!;
            var transfer = Assert.Single(delve.Transfers);
            Assert.Equal("ktt-porter-sack", transfer.ItemId);
            Assert.Equal("ktt-carriers-arcade", transfer.From);
            Assert.Equal("ktt-freight-platform", transfer.To);
            Assert.Equal("haul", delve.Turns[transfer.Turn - 1].Action);
            var report = Assert.Single(Assert.Single(game.GetView().Library).Reports);
            if (transfer.Receiver == null)
            {
                sawClear = true;
                Assert.Null(transfer.DeviceRoll);
                Assert.Null(transfer.Damage);
                Assert.DoesNotContain(report.Log, o => o.Subject == transfer.ItemId && o.DungeonText!.Contains("was struck"));
            }
            else
            {
                Assert.Contains(report.Log, o => o.Subject == transfer.ItemId && o.Location == transfer.To && o.Actor == transfer.Receiver);
                if (transfer.DeviceRoll < transfer.DeviceTarget)
                {
                    sawInjury = true;
                    Assert.InRange(transfer.Damage!.Value, 1, 6);
                    Assert.Contains(report.Log, o => o.Location == transfer.To && o.Actor == transfer.Receiver && o.Value == transfer.Damage);
                }
            }
            if (sawClear && sawInjury) break;
        }
        Assert.True(sawClear);
        Assert.True(sawInjury);
    }

    [Fact]
    public async Task LastLitHaulMapsOnlyTheAccompanyingCrossing()
    {
        var fixture = JsonNode.Parse(File.ReadAllText(FixturePath("porter")).Replace("\"kind\": \"move-item\"", "\"kind\": \"deliver-load\""))!;
        // Place the haul on the sixth active turn with exactly one light left.
        fixture["stages"]![0]!["options"]![0]!["turns"] = 4;
        fixture["stages"]![1]!["options"]![0]!["emergency"] = true;
        foreach (var room in fixture["rooms"]!.AsArray()) room!.AsObject().Remove("wandering");
        fixture["wandering"] = new JsonArray();
        string pack = Path.Combine(directory.FullName, "last-haul.json");
        File.WriteAllText(pack, fixture.ToJsonString());
        bool accompanied = false, stoodClear = false;
        foreach (ulong seed in new ulong[] { 4, 15, 32, 63, 68, 136, 143, 444, 836, 1250, 2017, 2161 })
        {
            var game = GameSession.NewWithContent(pack, seed: seed);
            await Commit(game, new GatherRumours(0));
            await Hire(game, 1);
            await Commit(game, new StartExpeditionPreparation(2));
            await Commit(game, Send(2, new([.. Roster], ["torch"])));
            await PassTo(game, 6);
            var delve = game.GetDeveloperDungeonDelve(3)!;
            var transfer = Assert.Single(delve.Transfers);
            var haul = delve.Turns[transfer.Turn - 1];
            Assert.Equal(0, haul.LightRemaining);
            Assert.NotNull(haul.LightSource);
            bool inSquare = transfer.Receiver != null;
            var knowledge = Knowledge(game);
            Assert.Equal(inSquare, knowledge.Passages.Any(p => p.Id == "ktt-e15"));
            Assert.Equal(inSquare, knowledge.Rooms.Any(r => r.Id == "ktt-freight-platform"));
            accompanied |= inSquare;
            stoodClear |= !inSquare;
            if (accompanied && stoodClear) break;
        }
        Assert.True(accompanied);
        Assert.True(stoodClear);
    }

    [Fact]
    public async Task DecoyIsARealMarketSackLeftAtTheReachAndScreensOnlyOneCrossing()
    {
        var fixture = JsonNode.Parse(File.ReadAllText(FixturePath("embrace")))!;
        fixture["edges"]!.AsArray().RemoveAt(2);
        fixture["visit_flags"] = new JsonArray("ktt-decoy-placed");
        fixture["triggers"]![0]!["repeatable"] = true;
        fixture["stages"]![0]!["options"] = JsonNode.Parse("""
            [
              { "id": "place-decoy", "weight": 1, "turns": 1,
                "requires": { "set": [], "clear": ["ktt-decoy-placed"], "item": "sack" },
                "result": { "effects": [{ "kind": "stage-decoy", "id": "sack", "value": "ktt-e06" },
                  { "kind": "set-flag", "id": "ktt-decoy-placed" }, { "kind": "embrace", "id": "ktt-embrace" }] } },
              { "id": "cross", "weight": 1, "turns": 0,
                "requires": { "set": ["ktt-decoy-placed"], "clear": [] },
                "result": { "effects": [{ "kind": "embrace", "id": "ktt-embrace" }] } }
            ]
            """);
        string pack = Path.Combine(directory.FullName, "decoy.json");
        File.WriteAllText(pack, fixture.ToJsonString());
        foreach (ulong seed in new ulong[] { 4, 15, 32, 47, 63, 68, 136, 143, 444, 453, 836, 859, 1250, 2017, 2161 })
        {
            string save = Path.Combine(directory.FullName, "decoy-save-" + seed + ".json");
            var game = GameSession.NewWithContent(pack, save, seed: seed,
                marketCataloguePath: Path.Combine(AppContext.BaseDirectory, "vogelfrei.json"));
            await Commit(game, new GatherRumours(0));
            await Hire(game, 1);
            await Commit(game, new StartTownVisit(2, "market"));
            var purchase = await Commit(game, new FinishTownVisit(2) { MarketPurchase = new("sack", 1) });
            string sack = Assert.Single(purchase.MarketReceipt!.InstanceIds);
            await Commit(game, new StartExpeditionPreparation(3));
            await Commit(game, Send(3, new([.. Roster], ["lantern", "lamp-oil", sack])));
            await PassTo(game, 6);
            var delve = game.GetDeveloperDungeonDelve(4)!;
            if (delve.World.Decoys.IsEmpty) continue;
            var decoy = Assert.Single(delve.World.Decoys);
            Assert.Equal(sack, decoy.Id);
            Assert.Equal("ktt-e06", decoy.Passage);
            Assert.True(decoy.Crossed);
            var encounters = game.GetDeveloperDecisions(4).Where(d => d.Context == "DungeonStage:ktt-embrace-stage").ToArray();
            Assert.Equal("place-decoy", encounters[0].Selection.Action);
            Assert.All(encounters.Skip(1), d => Assert.Equal("cross", d.Selection.Action));
            var firstCross = delve.Turns.First(t => t.Action == "move" && t.Location == "ktt-e06");
            Assert.DoesNotContain(delve.Turns.Take(firstCross.Number), t => t.Action == "embrace-wrestle");
            game = GameSession.Load(save);
            await PassTo(game, 7);
            Assert.DoesNotContain(game.GetView().Library[0].Reports.SelectMany(r => r.Returned).SelectMany(m => m.Supplies), id => id == sack);
            Assert.NotNull(game.PreviewParty(new([.. Roster], [sack]), Destination).Error);
            return;
        }
        Assert.Fail("No seeded crossing staged the decoy.");
    }

    [Fact]
    public async Task HeldPassageMustAgreeWithTheFightAndThePersistentDefender()
    {
        var site = JsonNode.Parse(File.ReadAllText(Fixture))!;
        string passage = site["edges"]![0]!["id"]!.GetValue<string>();
        site["edges"]![0]!["inward_flag"] = "post-clear";
        site["flags"]!.AsArray().Add("post-clear");
        site["opponents"] = JsonNode.Parse("""
            [{ "id":"guard", "name":"the guard", "hit_dice":2, "stamina":3, "wounds":30,
               "defence":0, "armour":1, "damage_die":4, "morale":12, "persistent":true }]
            """);
        site["triggers"]!.AsArray().Add(JsonNode.Parse($$"""
            { "id":"challenge", "location":"{{passage}}", "activation":"approach", "stage":"guard-stage",
              "cue":{ "id":"guard-cue", "text":"Someone barred the way." },
              "requires":{ "set":[], "clear":["post-clear"] } }
            """));
        site["stages"]!.AsArray().Add(JsonNode.Parse("""
            { "id":"guard-stage", "options":[
                { "id":"attack", "weight":1, "turns":0, "check":{ "kind":"combat", "subject":"guard" },
                  "result":{ "effects":[{ "kind":"set-flag", "id":"post-clear" }] },
                  "failure":{ "effects":[{ "kind":"withdraw", "id":"retreat" }] } }
            ] }
            """));
        string pack = Path.Combine(directory.FullName, "guard.json");
        string save = Path.Combine(directory.FullName, "guard-save.json");
        File.WriteAllText(pack, site.ToJsonString());
        var game = GameSession.NewWithContent(pack, save, seed: 4);
        await Commit(game, new GatherRumours(0));
        await Hire(game, 1);
        await Commit(game, new StartExpeditionPreparation(2));
        await Commit(game, Send(2, new([Roster[0]], ["lantern", "lamp-oil"])));
        await PassTo(game, 5);
        var fight = Assert.Single(GameSession.Load(save).GetDeveloperDungeonDelve(3)!.Fights);
        Assert.False(fight.Won);
        Assert.True(fight.WoundsRemaining > 0);
        var clean = File.ReadAllBytes(save);
        var edited = JsonNode.Parse(clean)!;
        var world = edited["state"]!["expeditions"]![0]!["dungeon_delve"]!["world"]!;
        world["flags"]!.AsArray().Add("post-clear");
        File.WriteAllText(save, edited.ToJsonString());
        Assert.Throws<InvalidDataException>(() => GameSession.Load(save));
        world["flags"]!.AsArray().RemoveAt(world["flags"]!.AsArray().Count - 1);
        world["opponents"]![0]!["remaining"] = fight.WoundsRemaining - 1;
        File.WriteAllText(save, edited.ToJsonString());
        Assert.Throws<InvalidDataException>(() => GameSession.Load(save));
    }

    [Fact]
    public async Task ADisplacedPersistentFoxDoesNotSpawnAnotherFightOnRevisit()
    {
        var fixture = JsonNode.Parse(File.ReadAllText(Fixture))!;
        fixture["rooms"]!.AsArray().RemoveAt(2);
        fixture["edges"]!.AsArray().RemoveAt(1);
        foreach (string field in new[] { "pickups", "flags", "objectives", "wandering" }) fixture[field] = new JsonArray();
        foreach (var room in fixture["rooms"]!.AsArray()) room!.AsObject().Remove("wandering");
        fixture["opponents"] = JsonNode.Parse("""
            [{ "id": "ktt-fox", "name": "the fox", "hit_dice": 1, "stamina": 2, "wounds": 10,
               "defence": 0, "armour": 0, "damage_die": 4, "morale": 2,
               "persistent": true, "opening_feet": 20, "stays_at_encounter": true }]
            """);
        fixture["triggers"] = JsonNode.Parse("""
            [{ "id": "ktt-fox-contact", "location": "ktt-dare-stair", "activation": "entry", "stage": "ktt-fox-stage",
               "cue": { "id": "ktt-fox-contact-cue", "text": "The fox guarded the den." } }]
            """);
        fixture["stages"] = JsonNode.Parse("""
            [{ "id": "ktt-fox-stage", "options": [
              { "id": "approach-den", "weight": 1, "turns": 0, "check": { "kind": "combat", "subject": "ktt-fox", "noisy": false },
                "result": { "effects": [{ "kind": "withdraw", "id": "ktt-home" }] },
                "failure": { "effects": [{ "kind": "local-withdraw", "id": "ktt-home" }] } }
            ] }]
            """);
        string pack = Path.Combine(directory.FullName, "fox.json");
        File.WriteAllText(pack, fixture.ToJsonString());
        bool displaced = false;
        foreach (ulong seed in new ulong[] { 4, 15, 32, 63, 68, 136, 143, 444, 836, 1250, 2017, 2161 })
        {
            var game = GameSession.NewWithContent(pack, seed: seed);
            await Commit(game, new GatherRumours(0));
            await Hire(game, 1);
            await Commit(game, new StartExpeditionPreparation(2));
            await Commit(game, Send(2, new([.. Roster], ["lantern", "lamp-oil"])));
            await PassTo(game, 6);
            var opening = game.GetDeveloperDungeonDelve(3)!;
            var fight = Assert.Single(opening.Fights);
            Assert.Equal(20, fight.OpeningFeet);
            var fox = Assert.Single(opening.World.Opponents);
            Assert.Equal(fight.WoundsRemaining, fox.Remaining);
            if (!fox.Displaced) continue;
            displaced = true;
            Assert.True(fox.Remaining > 0);
            await Commit(game, new StartExpeditionPreparation(6));
            await Commit(game, Send(6, new([.. Roster], ["lantern"]) { SupplyQuantities = [new("lamp-oil", 1)] }));
            await PassTo(game, 10);
            var second = game.GetDeveloperDungeonDelve(7)!;
            Assert.Empty(second.Fights);
            Assert.Equal(fox, Assert.Single(second.World.Opponents));
            break;
        }
        Assert.True(displaced);

        // A visible one-Wound fox can die to the ranged phase, leaving no bite.
        fixture["opponents"]![0]!["stamina"] = 0;
        fixture["opponents"]![0]!["wounds"] = 1;
        File.WriteAllText(pack, fixture.ToJsonString());
        bool killedBeforeMelee = false;
        foreach (ulong seed in new ulong[] { 4, 15, 32, 63, 68, 136, 143, 444, 836, 1250, 2017, 2161 })
        {
            var game = GameSession.NewWithContent(pack, seed: seed);
            await Commit(game, new GatherRumours(0));
            await Hire(game, 1);
            await Commit(game, new StartExpeditionPreparation(2));
            await Commit(game, Send(2, new([.. Roster], ["lantern", "lamp-oil"])));
            await PassTo(game, 6);
            var fight = Assert.Single(game.GetDeveloperDungeonDelve(3)!.Fights);
            if (fight.RangedDamage == 0 || fight.EnemyAttacks != 0) continue;
            Assert.True(fight.Won);
            Assert.Equal(1, fight.Rounds);
            Assert.Equal(0, fight.WoundsRemaining);
            Assert.DoesNotContain(game.GetView().Library[0].Reports.SelectMany(r => r.Log),
                o => o.Subject == "ktt-fox" && o.DungeonText!.Contains("was struck"));
            killedBeforeMelee = true;
            break;
        }
        Assert.True(killedBeforeMelee);

        fixture["triggers"]![0]!["location"] = "ktt-mouth";
        fixture["triggers"]![0]!["requires_light"] = false;
        File.WriteAllText(pack, fixture.ToJsonString());
        var darkGame = GameSession.NewWithContent(pack, seed: 63);
        await Commit(darkGame, new GatherRumours(0));
        await Hire(darkGame, 1);
        await Commit(darkGame, new StartExpeditionPreparation(2));
        await Commit(darkGame, Send(2, new([.. Roster], [])));
        await PassTo(darkGame, 5);
        var darkFight = Assert.Single(darkGame.GetDeveloperDungeonDelve(3)!.Fights);
        Assert.Null(darkFight.OpeningFeet);
        Assert.Equal(0, darkFight.RangedDamage);
        Assert.True(darkFight.EnemyAttacks > 0);
    }

    [Theory]
    [InlineData(ExpeditionGoal.Explore)]
    [InlineData(ExpeditionGoal.GetTheGold)]
    public async Task ExplorersCanRetraceToAKnownForkOrChooseHomeAtABlindEnd(ExpeditionGoal goal)
    {
        var fixture = JsonNode.Parse(File.ReadAllText(Fixture))!;
        fixture["route_weights"] = JsonNode.Parse("""
            {"cautious_silver_per_share":50,"retrace_for_gold":true,"slower_pace_penalty":2}
            """);
        foreach (var field in new[] { "triggers", "stages", "pickups" }) fixture[field] = new JsonArray();
        fixture["rooms"]!.AsArray().Add(JsonNode.Parse("""
            {"id":"ktt-alcove","name":"Alcove","cue":{"id":"ktt-alcove-cue","text":"A blind alcove."},"wandering":"shallow"}
            """));
        fixture["edges"]!.AsArray().Add(JsonNode.Parse("""
            {"id":"ktt-side","from":"ktt-dare-stair","to":"ktt-alcove","feet":120,
             "cue":{"id":"ktt-side-cue","text":"A second tunnel opens beside the stair."}}
            """));
        string pack = Path.Combine(directory.FullName, "fork.json"), save = Path.Combine(directory.FullName, "fork-save.json");
        File.WriteAllText(pack, fixture.ToJsonString());
        var game = GameSession.NewWithContent(pack, save, seed: 63);
        await Commit(game, new GatherRumours(0));
        await Hire(game, 1);
        await Commit(game, new StartExpeditionPreparation(2));
        await Commit(game, Send(2, new([.. Roster], ["lantern", "lamp-oil"])) with { Briefing = new(goal) });
        await PassTo(game, 4);
        var checkpoint = JsonNode.Parse(File.ReadAllText(save))!;
        bool continued = false, returned = false;
        for (ulong state = 0; state < 24 && !(continued && returned); state++)
        {
            checkpoint["state"]!["expeditions"]![0]!["random_state"] = state;
            File.WriteAllText(save, checkpoint.ToJsonString());
            game = GameSession.Load(save);
            await PassTo(game, 6);
            var routes = game.GetDeveloperDecisions(3).Where(d => d.Context == "DungeonRoute").ToArray();
            var decision = routes[2];
            Assert.Equal(0, decision.DungeonLight!.Band);
            Assert.Equal(3, Assert.Single(decision.Selection.EligibleActions, a => a.Id == "retrace:ktt-dare-stair").AdjustedWeight);
            Assert.Equal(2, Assert.Single(decision.Selection.EligibleActions, a => a.Id == "home").AdjustedWeight);
            Assert.True(decision.Selection.IsValidReplay());
            Assert.Equal("ktt-mouth", game.GetDeveloperDungeonDelve(3)!.EndRoom);
            var log = game.GetView().Library[0].Reports.SelectMany(r => r.Log);
            if (decision.Selection.Action == "home")
            {
                returned = true;
                Assert.Equal(3, routes.Length);
                Assert.Contains(log, o => o.Subject == "branch-home");
            }
            else
            {
                continued = true;
                Assert.Contains(log, o => o.Subject == "branch-retrace");
                Assert.Equal("ktt-dare-stair", routes[3].DungeonLight!.Room);
                Assert.True(routes[3].ExplorationTurn > decision.ExplorationTurn);
                Assert.NotEqual(routes[1].Selection.Action, routes[3].Selection.Action);
                Assert.Equal("home", Assert.Single(routes[4].Selection.EligibleActions).Id);
            }
        }
        Assert.True(continued && returned);
    }

    [Fact]
    public void OrdinaryQuarryFindsShareAnItemWhileBindingsAndTaskObjectsKeepTheirOwn()
    {
        var source = Path.Combine(AppContext.BaseDirectory, "content", "dungeons", "keep-them-at-table.json");
        var site = JsonSerializer.Deserialize<DungeonSite>(File.ReadAllText(source),
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower })!;
        var town = Tavern.Core.Simulation.TownState.New(1) with { Dungeon = site };
        foreach (var pickup in site.Pickups)
        {
            var kind = pickup.Kind == "equipment" ? LootKind.Equipment : LootKind.Valuable;
            var carried = new RecoveredLoot(pickup.Id, kind, pickup.Silver).CarriedItem(town);
            if (kind == LootKind.Equipment || pickup.Id is "ktt-demo-blank" or "ktt-demo-silver-cuff" or
                "ktt-porter-belt" or "ktt-porter-sack")
                Assert.Equal((pickup.Id, pickup.Name), (carried.Id, carried.Name));
            else
                Assert.Same(TownFixtures.Treasure, carried);
        }
    }

    [Fact]
    public async Task HeavyFindsUseOtherCarriersAndLeaveExcessBehind()
    {
        var fixture = JsonNode.Parse(File.ReadAllText(Fixture))!;
        var pickups = new JsonArray();
        var effects = new JsonArray();
        // Bring the three real horse finds together with more unillustrated cups than the party can carry.
        var source = Path.Combine(AppContext.BaseDirectory, "content", "dungeons", "keep-them-at-table.json");
        var horses = JsonNode.Parse(File.ReadAllText(source))!["pickups"]!.AsArray()
            .Where(p => p!["id"]!.ToString() is "ktt-horses-basin-near" or "ktt-pool-grey-team" or "ktt-horses-gutter")
            .OrderBy(p => p!["silver"]!.GetValue<int>()).ToArray();
        Assert.Equal(new[] { 70, 202, 216 }, horses.Select(p => p!["silver"]!.GetValue<int>()));
        foreach (var horse in horses)
        {
            var pickup = horse!.DeepClone();
            pickup["room"] = "ktt-dare-stair";
            pickup["hidden"] = false;
            pickups.Add(pickup);
            effects.Add(new JsonObject { ["kind"] = "take", ["id"] = pickup["id"]!.ToString() });
        }
        for (int i = 0; i < 80; i++)
        {
            string id = $"parcel-{i}";
            pickups.Add(new JsonObject { ["id"] = id, ["name"] = "a silver cup", ["kind"] = "valuable",
                ["room"] = "ktt-dare-stair", ["silver"] = 10 });
            effects.Add(new JsonObject { ["kind"] = "take", ["id"] = id });
        }
        fixture["pickups"] = pickups;
        fixture["triggers"] = JsonNode.Parse("""
            [{"id":"collect","activation":"entry","location":"ktt-dare-stair","stage":"gather",
              "cue":{"id":"found","text":"Silver cups fill the shelves."}}]
            """);
        fixture["stages"] = JsonNode.Parse("""
            [{"id":"gather","options":[{"id":"pack","weight":1,"turns":1,"result":{}}]}]
            """);
        fixture["stages"]![0]!["options"]![0]!["result"]!["effects"] = effects;
        string pack = Path.Combine(directory.FullName, "cups.json");
        File.WriteAllText(pack, fixture.ToJsonString());
        string save = Path.Combine(directory.FullName, "cups-save.json");
        var game = GameSession.NewWithContent(pack, save, seed: 63);
        await Commit(game, new GatherRumours(0));
        await Hire(game, 1);
        await Commit(game, new StartExpeditionPreparation(2));
        await Commit(game, Send(2, new([.. Roster], ["lantern", "lamp-oil"])));
        await PassTo(game, 6);
        var original = TreasureLoad.From(Assert.Single(game.GetView().Library[0].Reports)).ToArray();
        game = GameSession.Load(save);
        var delve = game.GetDeveloperDungeonDelve(3)!;
        Assert.Equal("ktt-mouth", delve.EndRoom);
        Assert.Contains(delve.World.Objects, o => o.Claim == null && o.Room == "ktt-dare-stair");
        var view = game.GetView();
        var report = Assert.Single(view.Library[0].Reports);
        var loads = TreasureLoad.From(report).ToArray();
        Assert.Equal(original, loads);
        Assert.True(loads.Select(l => l.CarrierId).Distinct().Count() > 1);
        Assert.Equal(delve.World.Objects.Where(o => o.Claim == 3).Select(o => o.Id).Order(), loads.Select(l => l.Id).Order());
        var lines = JournalProse.Render(view, new(3, 0))!.Days.SelectMany(d => d.Watches).SelectMany(w => w.Lines).ToArray();
        foreach (var horse in horses)
        {
            string id = horse!["id"]!.ToString();
            var load = Assert.Single(loads, l => l.Id == id);
            Assert.Equal(horse["silver"]!.GetValue<int>(), load.Sechser);
            Assert.Contains(lines, line => line.Contains(horse["name"]!.ToString()));
            Assert.Contains(Knowledge(game).Finds, f => f.Id == id && f.Collected);
        }
        Assert.Contains(loads, l => l.Id.StartsWith("parcel-") && l.Sechser == 10);
        int total = 70 + 202 + 216 + 10 * (loads.Length - 3);
        Assert.Equal(total, report.TreasureSilver);
        Assert.Equal(total, report.Settlement.TavernSilver + report.Settlement.Awards.Sum(a => a.Silver));
        Assert.Equal(total, report.Settlement.Awards.Sum(a => a.TreasureXp));
        Assert.Empty(report.Settlement.CommonProperty);
    }

    [Theory]
    [InlineData(1, 1, 0)]
    [InlineData(56, 56, 0)]
    [InlineData(450, 450, 0)]
    [InlineData(450, 450, 0, ExpeditionCaution.Usual, ExpeditionGoal.GetTheGold)]
    [InlineData(348, 1, 0, ExpeditionCaution.Cautious, ExpeditionGoal.GetTheGold)]
    [InlineData(349, 1, 1, ExpeditionCaution.Cautious, ExpeditionGoal.GetTheGold)]
    [InlineData(699, 1, 2, ExpeditionCaution.Cautious, ExpeditionGoal.GetTheGold)]
    [InlineData(604, 604, 0, ExpeditionCaution.Cautious)]
    [InlineData(604, 605, 1, ExpeditionCaution.Cautious)]
    [InlineData(900, 912, 0)]
    [InlineData(900, 913, 1)]
    [InlineData(1800, 1825, 2)]
    [InlineData(1800, 1824, 0, ExpeditionCaution.Bold)]
    [InlineData(1800, 1825, 1, ExpeditionCaution.Bold)]
    [InlineData(11000, 11000, 12)]
    public async Task HaulUsesThePartyLevelCostOnceWithoutPenalizingThePassage(
        int coins, int valuable, int expectedHome, ExpeditionCaution caution = ExpeditionCaution.Usual,
        ExpeditionGoal goal = ExpeditionGoal.Explore)
    {
        // Two Fighters, a Cleric and a Specialist need 7,250 XP together. A quarter is 1,812.5.
        var fixture = JsonNode.Parse(File.ReadAllText(Fixture))!;
        fixture["route_weights"] = JsonNode.Parse("""
            {"cautious_silver_per_share":50,"retrace_for_gold":true,"slower_pace_penalty":2}
            """);
        fixture["pickups"] = JsonNode.Parse($$"""
            [{"id":"purse","name":"a purse","room":"ktt-dare-stair","silver":{{coins}}},
             {"id":"brooch","name":"a brooch","room":"ktt-dare-stair","kind":"valuable","silver":{{valuable}}}]
            """);
        fixture["triggers"] = JsonNode.Parse("""
            [{"id":"collect","activation":"entry","location":"ktt-dare-stair","stage":"gather",
              "cue":{"id":"found","text":"A purse and a brooch lie here."}}]
            """);
        fixture["stages"] = JsonNode.Parse("""
            [{"id":"gather","options":[{"id":"pack","weight":1,"turns":1,"result":{"effects":[
              {"kind":"take","id":"purse"},{"kind":"take","id":"brooch"}]}}]}]
            """);
        string pack = Path.Combine(directory.FullName, "haul.json");
        File.WriteAllText(pack, fixture.ToJsonString());
        var game = GameSession.NewWithContent(pack, seed: 63);
        await Commit(game, new GatherRumours(0));
        await Hire(game, 1);
        await Commit(game, new StartExpeditionPreparation(2));
        await Commit(game, Send(2, new([.. Roster], ["lantern", "lamp-oil"])) with { Briefing = new(goal, Caution: caution) });
        await PassTo(game, 6);
        var routes = game.GetDeveloperDecisions(3).Where(d => d.Context == "DungeonRoute")
            .SkipWhile(d => d.DungeonLight?.Room != "ktt-dare-stair").ToArray();
        var decision = routes.First().Selection;
        var actions = decision.EligibleActions;
        Assert.Equal(3, Assert.Single(actions, a => a.Id == "ktt-e02").AdjustedWeight);
        var home = actions.SingleOrDefault(a => a.Id == "home");
        Assert.Equal(expectedHome, home?.AdjustedWeight ?? 0);
        if (expectedHome == 0) Assert.Equal("ktt-e02", decision.Action);
        else Assert.Equal("CarryingTreasure", Assert.Single(home!.Contributions).Source);
        Assert.True(decision.IsValidReplay());
        Assert.DoesNotContain(routes.Skip(1).SelectMany(d => d.Selection.EligibleActions).SelectMany(a => a.Contributions),
            c => c.Source == "CarryingTreasure");
    }

    [Fact]
    public async Task DispatchPublishesOnlyReturnedDiscoveriesAndNeverPaysForTheParcelTwice()
    {
        string pack = Path.Combine(directory.FullName, "content.json");
        string save = Path.Combine(directory.FullName, "game.json");
        string copy = Path.Combine(directory.FullName, "copy.json");
        File.Copy(Fixture, pack);
        var game = GameSession.NewWithContent(pack, save, seed: 105);
        var draft = new PartyDraft([.. Roster], ["torch"]);
        Assert.False((await game.CommitAsync(Send(0, draft))).Committed);
        File.Delete(pack);
        game = GameSession.Load(save);
        await Commit(game, new GatherRumours(0));
        Assert.Equal("Quarry mouth", Knowledge(game).EntranceName);
        Assert.Empty(Knowledge(game).Rooms);
        Assert.Empty(Knowledge(game).Passages);
        Assert.Empty(Knowledge(game).Finds);
        Assert.Empty(Knowledge(game).UnresolvedExits);
        Assert.Empty(Knowledge(game).Facts);
        await Hire(game, 1);
        await Commit(game, new StartExpeditionPreparation(2));
        await Commit(game, CautiousGold(2, draft));
        await PassTo(game, 4);
        Assert.Null(game.GetDeveloperDungeonDelve(3));
        await game.SaveCopyAsync(copy);

        foreach (var replay in new[] { game, GameSession.Load(copy) })
        {
            await PassTo(replay, 5);
            Assert.Empty(Knowledge(replay).Finds);
            Assert.Empty(Knowledge(replay).Passages);
            Assert.Empty(Knowledge(replay).UnresolvedExits);
            Assert.Empty(Knowledge(replay).Facts);
            Assert.Empty(Assert.Single(replay.GetView().Library).Reports);
            var delve = replay.GetDeveloperDungeonDelve(3)!;
            Assert.Equal(new[] { "move", "take", "move" }, delve.Turns.Select(t => t.Action));
            Assert.Equal(new[] { 5, 4, 3 }, delve.Turns.Select(t => t.LightRemaining));
            Assert.All(delve.Turns, t => Assert.True(t.EncounterCheck));
            await PassTo(replay, 6);
            Assert.Equal("ktt-e01", Assert.Single(Knowledge(replay).Passages).Id);
            var found = Assert.Single(Knowledge(replay).Finds);
            Assert.Equal("ktt-horses-stair", found.Id);
            Assert.True(found.Collected);
            Assert.Equal(new ReportReference(3, 0), found.Report);
            var exit = Assert.Single(Knowledge(replay).UnresolvedExits);
            Assert.Equal("ktt-e02-cue:ktt-dare-stair", exit.Id);
            Assert.Equal("ktt-dare-stair", exit.OriginRoom);
            Assert.Equal("A second passage went in below the landing.", exit.Text);
            Assert.Equal(new ReportReference(3, 0), exit.Report);
            Assert.DoesNotContain(Knowledge(replay).Rooms, r => r.Id == "ktt-red-dog");
            var report = Assert.Single(Assert.Single(replay.GetView().Library).Reports);
            Assert.Equal((112, 48), (report.TreasureSilver, report.Settlement.TavernSilver));
            Assert.All(report.Settlement.Awards, a => Assert.Equal((1m, 16, 28), (a.Shares, a.Silver, a.TreasureXp)));
            Assert.NotNull(JournalProse.Render(replay.GetView(), new(3, 0)));
        }
        Assert.Equal(File.ReadAllBytes(save), File.ReadAllBytes(copy));

        game = GameSession.Load(save);
        await Commit(game, new StartExpeditionPreparation(6));
        await Commit(game, Send(6, new([.. Roster], ["lantern"]) { SupplyQuantities = [new("lamp-oil", 1)] }));
        await PassTo(game, 10);
        Assert.Empty(Knowledge(game).UnresolvedExits);
        Assert.Contains(Knowledge(game).Rooms, r => r.Id == "ktt-red-dog");
        var second = game.GetDeveloperDungeonDelve(7)!;
        Assert.Equal(3, second.World.Objects.Single(o => o.Id == "ktt-horses-stair").Claim);
        Assert.Equal(new[] { "move", "move", "move", "search", "take", "rest", "move", "move" },
            second.Turns.Select(t => t.Action));
        Assert.Equal(16, second.Turns[^1].LightRemaining);
        var reserve = Assert.Single(game.GetView().Library[1].Reports);
        Assert.Equal((84, 36), (reserve.TreasureSilver, reserve.Settlement.TavernSilver));
        Assert.All(reserve.Settlement.Awards, a => Assert.Equal((1m, 12, 21), (a.Shares, a.Silver, a.TreasureXp)));
        Assert.DoesNotContain(reserve.Returned.SelectMany(m => m.Loot), item => item.Id == "ktt-horses-stair");
        await Commit(game, new StartExpeditionPreparation(10));
        await Commit(game, Send(10, new([.. Roster], ["lantern"]) { SupplyQuantities = [new("lamp-oil", 1)] }));
        await PassTo(game, 14);
        Assert.Equal(0, Assert.Single(GameSession.Load(save).GetView().Library[2].Reports).TreasureSilver);
    }

    [Theory]
    [InlineData(60, 8, "ktt-red-dog")]
    [InlineData(120, 7, "ktt-dare-stair")]
    public async Task OneSearchMeetsThePaceAndRestBenchmarks(int pace, int reserveTurns, string rest)
    {
        var game = GameSession.NewWithContent(Fixture, seed: 105);
        var crew = pace == 60 ? Roster : ["scholar", "cleric", "archer", "specialist"];
        await Commit(game, new GatherRumours(0));
        await Hire(game, 1, crew);
        foreach (var (tick, light) in new[] { (2, "torch"), (6, "lantern") })
        {
            var draft = new PartyDraft([.. crew], light == "lantern" ? ["lantern", "lamp-oil"] : [light])
                { SupplyQuantities = pace == 60 ? [new("pole", 6)] : [] };
            await Commit(game, new StartExpeditionPreparation(tick));
            Assert.Equal(pace, game.PreviewParty(draft, Destination).Party!.FeetPerTurn);
            await Commit(game, tick == 2 ? CautiousGold(tick, draft) : Send(tick, draft));
            await PassTo(game, tick + 4);
        }
        var opening = game.GetDeveloperDungeonDelve(3)!;
        Assert.Equal(3, opening.Turns.Length);
        Assert.Equal(3, opening.Turns[^1].LightRemaining);
        var reserve = game.GetDeveloperDungeonDelve(7)!;
        Assert.Equal(reserveTurns, reserve.Turns.Length);
        Assert.Equal(rest, Assert.Single(reserve.Turns.Where(t => t.Action == "rest")).Location);
        Assert.Single(reserve.Turns.Where(t => t.Action == "search"));
        Assert.All(reserve.Turns.Where(t => t.Action == "move"), t => Assert.Equal(pace, t.Pace));
        Assert.All(reserve.Turns, t => Assert.True(t.EncounterCheck));
        Assert.Equal(84, Assert.Single(game.GetView().Library[1].Reports).TreasureSilver);
        var fork = game.GetDeveloperDecisions(7).Select(d => d.DungeonLight)
            .First(f => f?.Room == "ktt-dare-stair")!;
        Assert.Equal(1, fork.ReturnNow);
        Assert.Equal(3, Assert.Single(fork.Advance, p => p.Choice == "ktt-e02").Current);
    }

    [Fact]
    public async Task UnknownForkOffersItsVisibleDirectionsAndPublishesOnlyTheSurveyedBranch()
    {
        var game = GameSession.NewWithContent(FixturePath("fork"), seed: 32);
        await Commit(game, new GatherRumours(0));
        await Hire(game, 1);
        await Commit(game, new StartExpeditionPreparation(2));
        var draft = new PartyDraft([.. Roster], ["lantern", "lamp-oil"]) { SupplyQuantities = [new("pole", 6)] };
        await Commit(game, new Dispatch(2, draft, Destination, ExpeditionOrder.Explore));
        await PassTo(game, 5);
        Assert.Empty(Knowledge(game).Rooms);
        var trace = game.GetDeveloperDungeonDelve(3)!;
        Assert.Equal(8, trace.Turns.Length);
        Assert.Equal(16, trace.Turns[^1].LightRemaining);
        Assert.All(trace.Turns, t => Assert.True(t.EncounterCheck));
        Assert.Equal("ktt-red-dog", Assert.Single(trace.Turns, t => t.Action == "rest").Location);
        var fork = game.GetDeveloperDecisions(3).Select(d => d.DungeonLight).First(f => f?.Room == "ktt-red-dog")!;
        Assert.Equal(21, fork.Available);
        Assert.Equal(2, fork.ReturnNow);
        Assert.Equal(new[] { "action:ktt-reserve-cache", "ktt-e03", "ktt-e10", "ktt-e16" }.Order(),
            fork.Advance.Select(p => p.Choice).Order());
        Assert.Equal(5, Assert.Single(fork.Advance, p => p.Choice == "ktt-e03").Current);
        await PassTo(game, 6);
        Assert.Equal(new[] { "ktt-e01", "ktt-e02", "ktt-e03" }, Knowledge(game).Passages.Select(p => p.Id));
        Assert.Equal(new[] { "ktt-e10-cue:ktt-red-dog", "ktt-e16-cue:ktt-red-dog" }, Knowledge(game).UnresolvedExits.Select(e => e.Id));
        Assert.DoesNotContain(Knowledge(game).Rooms, r => r.Id is "ktt-scullery" or "ktt-service-landing");
    }

    [Fact]
    public async Task AShortHomeDetourKeepsHomeAsTheGoalWhileCarryingACasualtyAndTreasure()
    {
        var fixture = JsonNode.Parse(File.ReadAllText(Fixture))!;
        fixture["rooms"]!.AsArray().Add(JsonNode.Parse("""
            {"id":"side-room","name":"Side room","cue":{"id":"side-room-cue","text":"A narrow alcove."}}
            """));
        fixture["edges"]!.AsArray().Add(JsonNode.Parse("""
            {"id":"side-passage","from":"ktt-dare-stair","to":"side-room","feet":30,"estimated_feet":30,
             "cue":{"id":"side-passage-cue","text":"A short alcove is visible."}}
            """));
        foreach (var room in fixture["rooms"]!.AsArray()) room!.AsObject().Remove("wandering");
        fixture["wandering"] = new JsonArray();
        fixture["pickups"] = JsonNode.Parse("""
            [{"id":"haul","name":"a small purse","room":"ktt-red-dog","silver":20}]
            """);
        fixture["triggers"] = JsonNode.Parse("""
            [{"id":"take-haul","activation":"entry","location":"ktt-red-dog","stage":"haul-stage",
              "cue":{"id":"take-haul-cue","text":"A purse and loose stones."}}]
            """);
        fixture["stages"] = JsonNode.Parse("""
            [{"id":"haul-stage","options":[{"id":"collect-haul","weight":1,"turns":0,"result":{"effects":[
              {"kind":"take","id":"haul"}, {"kind":"damage","id":"loose-stone","value":"{actor} was struck.",
               "damage":{"dice":1,"faces":4,"direct_wounds":true}}]}}]}]
            """);
        string pack = Path.Combine(directory.FullName, "home-detour.json");
        File.WriteAllText(pack, fixture.ToJsonString());
        string save = Path.Combine(directory.FullName, "home-detour-save.json");
        var game = GameSession.NewWithContent(pack, save, seed: 63);
        await Commit(game, new GatherRumours(0));
        await Hire(game, 1);
        await Commit(game, new StartExpeditionPreparation(2));
        await Commit(game, Send(2, new([.. Roster], ["lantern", "lamp-oil"])));
        await PassTo(game, 4);
        var checkpoint = JsonNode.Parse(File.ReadAllText(save))!;
        var trip = checkpoint["state"]!["expeditions"]![0]!;
        var members = trip["main"]!["members"]!.AsArray();
        members.Single(m => m!["id"]!.GetValue<string>() == "fighter")!["health"]!["wounds"] = 1;
        bool detoured = false;
        for (ulong randomState = 0; randomState < 300; randomState++)
        {
            trip["random_state"] = randomState;
            File.WriteAllText(save, checkpoint.ToJsonString());
            game = GameSession.Load(save);
            await PassTo(game, 6);
            var decisions = game.GetDeveloperDecisions(3);
            var detour = decisions.FirstOrDefault(d => d.Context == "DungeonHomeDetour" && d.Selection.Action == "side-passage");
            if (detour == null) continue;
            var report = Assert.Single(game.GetView().Library[0].Reports);
            if (report.Returned.Single(m => m.Id == "fighter").Health.Wounds >= 0) continue;
            Assert.Equal(20, report.TreasureSilver);
            var delve = game.GetDeveloperDungeonDelve(3)!;
            Assert.Equal("ktt-mouth", delve.EndRoom);
            Assert.Equal(2, delve.Turns.Skip(detour.ExplorationTurn!.Value).Count(t => t.Location == "side-passage"));
            Assert.DoesNotContain(decisions.SkipWhile(d => d != detour), d => d.Context == "DungeonRoute");
            detoured = true;
            break;
        }
        Assert.True(detoured);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(60)]
    public async Task HomeDetourRetracesOnlyItsPlannedSegmentOfAnUnchartedLongPassage(int? estimate)
    {
        var fixture = JsonNode.Parse(File.ReadAllText(FixturePath("fork")))!;
        fixture["edges"]![4]!["feet"] = 180;
        if (estimate is int feet) fixture["edges"]![4]!["estimated_feet"] = feet;
        fixture["edges"]![3]!["feet"] = 120;
        foreach (var room in fixture["rooms"]!.AsArray()) room!.AsObject().Remove("wandering");
        foreach (string field in new[] { "wandering", "pickups", "stages", "triggers" }) fixture[field] = new JsonArray();
        string pack = Path.Combine(directory.FullName, "long-home-detour.json");
        File.WriteAllText(pack, fixture.ToJsonString());
        string save = Path.Combine(directory.FullName, "long-home-detour-save.json");
        var game = GameSession.NewWithContent(pack, save, seed: 63);
        await Commit(game, new GatherRumours(0));
        await Hire(game, 1);
        await Commit(game, new StartExpeditionPreparation(2));
        var draft = new PartyDraft([.. Roster], []) { SupplyQuantities = [new("torch", 2), new("pole", 6), new("rope", 1)] };
        Assert.Equal(60, game.PreviewParty(draft, Destination).Party!.FeetPerTurn);
        await Commit(game, Send(2, draft));
        await PassTo(game, 4);
        var checkpoint = JsonNode.Parse(File.ReadAllText(save))!;
        var trip = checkpoint["state"]!["expeditions"]![0]!;
        trip["random_state"] = 92;
        File.WriteAllText(save, checkpoint.ToJsonString());
        game = GameSession.Load(save);
        await PassTo(game, 6);
        var decisions = game.GetDeveloperDecisions(3);
        var detour = Assert.Single(decisions, d => d.Context == "DungeonHomeDetour" && d.Selection.Action == "ktt-e16");
        Assert.Equal(7, detour.ExplorationTurn);
        var delve = game.GetDeveloperDungeonDelve(3)!;
        Assert.Equal(5, delve.Turns[6].LightRemaining);
        var excursion = delve.Turns.Skip(7).Take(2).ToArray();
        Assert.Collection(excursion,
            t => Assert.Equal(("move", "ktt-e16", 60, 4), (t.Action, t.Location, t.PassageFeet, t.LightRemaining)),
            t => Assert.Equal(("backtrack", "ktt-e16", 0, 3), (t.Action, t.Location, t.PassageFeet, t.LightRemaining)));
        Assert.Equal(2, delve.Turns.Count(t => t.Location == "ktt-e16"));
        Assert.All(delve.Turns, t => Assert.NotNull(t.LightSource));
        Assert.Equal("ktt-mouth", delve.EndRoom);
        Assert.Equal(1, delve.Turns[^1].LightRemaining);
        Assert.DoesNotContain(decisions.SkipWhile(d => d != detour), d => d.Context == "DungeonRoute");
        Assert.DoesNotContain(Knowledge(game).Passages, p => p.Id == "ktt-e16");
        Assert.Contains(Knowledge(game).UnresolvedExits, e => e.Id == "ktt-e16-cue:ktt-red-dog");
        string expected = File.ReadAllText(save);
        File.WriteAllText(save, checkpoint.ToJsonString());
        await PassTo(GameSession.Load(save), 6);
        Assert.Equal(expected, File.ReadAllText(save));
    }

    [Fact]
    public async Task FinalLightBandKeepsAllFourForkAlternativesWithHomeAtLeastFourTimesTheirWeight()
    {
        var fixture = JsonNode.Parse(File.ReadAllText(FixturePath("fork")))!;
        fixture["edges"]![1]!["purpose"] = "treasure";
        fixture["triggers"]!.AsArray().Add(JsonNode.Parse("""
            { "id": "ktt-pause-for-inspection", "location": "ktt-red-dog", "activation": "entry", "stage": "ktt-inspection",
              "cue": { "id": "ktt-inspection-cue", "text": "The group looked over the stonework." } }
            """));
        fixture["stages"]!.AsArray().Add(JsonNode.Parse("""
            { "id": "ktt-inspection", "options": [{ "id": "inspect", "weight": 1, "turns": 1, "result": { "effects": [] } }] }
            """));
        string pack = Path.Combine(directory.FullName, "final-fork.json");
        File.WriteAllText(pack, fixture.ToJsonString());
        foreach (ulong seed in new ulong[] { 4, 15, 32, 47, 63, 68, 136, 143, 444, 453, 836, 859, 1250, 2017, 2161 })
        {
            var game = GameSession.NewWithContent(pack, seed: seed);
            await Commit(game, new GatherRumours(0));
            await Hire(game, 1);
            await Commit(game, new StartExpeditionPreparation(2));
            var draft = new PartyDraft([.. Roster], ["torch"]) { SupplyQuantities = [new("pole", 6)] };
            await Commit(game, Send(2, draft));
            await PassTo(game, 6);
            var fork = game.GetDeveloperDecisions(3).FirstOrDefault(d => d.Context == "DungeonRoute" && d.DungeonLight is { Room: "ktt-red-dog", Band: 3 });
            if (fork == null) continue;
            Assert.Equal(2, fork.DungeonLight!.Available);
            var alternatives = fork.Selection.EligibleActions.Where(a => a.Id != "home").ToArray();
            Assert.Equal(new[] { "action:ktt-reserve-cache", "ktt-e03", "ktt-e10", "ktt-e16" }.Order(), alternatives.Select(a => a.Id).Order());
            Assert.All(alternatives, a => Assert.True(a.AdjustedWeight > 0));
            var home = Assert.Single(fork.Selection.EligibleActions, a => a.Id == "home");
            Assert.True(home.AdjustedWeight >= 4 * alternatives.Sum(a => a.AdjustedWeight));
            return;
        }
        Assert.Fail("No seeded approach reached the final light band at the red dog fork.");
    }

    [Fact]
    public async Task ANewLightMarginInsideTheStairRepricesTheRealDistanceAlreadyWalked()
    {
        var fixture = JsonNode.Parse(File.ReadAllText(Fixture))!;
        fixture["edges"]![0]!["feet"] = 180;
        fixture["edges"]![1]!["feet"] = 180;
        fixture["edges"]![1]!["estimated_feet"] = 180;
        fixture["edges"]![1]!["purpose"] = "treasure";
        fixture["pickups"]!.AsArray().Clear();
        fixture["triggers"]!.AsArray().Clear();
        fixture["stages"]!.AsArray().Clear();
        string pack = Path.Combine(directory.FullName, "long-stair.json");
        File.WriteAllText(pack, fixture.ToJsonString());
        var samples = new System.Collections.Generic.List<string>();
        foreach (ulong seed in new ulong[] { 4, 15, 32, 47, 63, 68, 136, 143, 444, 453, 836, 859, 1250, 2017, 2161 })
        {
            var game = GameSession.NewWithContent(pack, seed: seed);
            await Commit(game, new GatherRumours(0));
            await Hire(game, 1);
            await Commit(game, new StartExpeditionPreparation(2));
            var draft = new PartyDraft([.. Roster], ["torch"]) { SupplyQuantities = [new("pole", 6)] };
            await Commit(game, Send(2, draft) with { Briefing = new(ExpeditionGoal.GetTheGold, GoalVariation.MaximumHaul, ExpeditionCaution.Bold) });
            await PassTo(game, 6);
            var decisions = game.GetDeveloperDecisions(3);
            var progress = decisions.FirstOrDefault(d => d.Context == "DungeonPassageLight" && d.DungeonLight!.Passage == "ktt-e02");
            if (progress == null)
            {
                samples.Add(seed + ": " + string.Join(";", decisions.Where(d => d.DungeonLight != null).Select(d => $"{d.Context}:{d.DungeonLight}:{d.Selection.Action}")) + " turns " + string.Join(";", game.GetDeveloperDungeonDelve(3)!.Turns.Select(t => $"{t.Location}:{t.Pace}:{t.LightRemaining}")));
                continue;
            }
            var fork = decisions.First(d => d.Context == "DungeonRoute" && d.DungeonLight?.Room == "ktt-dare-stair");
            Assert.Equal(2, fork.DungeonLight!.Band);
            Assert.Equal(60, progress.DungeonLight!.PassageFeet);
            Assert.True(progress.DungeonLight.ReturnNow > fork.DungeonLight.ReturnNow);
            Assert.True(progress.DungeonLight.Available < fork.DungeonLight.Available);
            var home = Assert.Single(progress.Selection.EligibleActions, a => a.Id == "home");
            Assert.Equal(4 * Assert.Single(progress.Selection.EligibleActions, a => a.Id == "ktt-e02").AdjustedWeight, home.AdjustedWeight);
            return;
        }
        Assert.Fail("No seeded approach proceeded far enough to change the light margin. " + string.Join("\n", samples));
    }

    [Fact]
    public async Task ExposingTheReserveInSevenTurnsMakesAFiveTurnCollectionPossible()
    {
        string save = Path.Combine(directory.FullName, "exposed-reserve.json");
        var game = GameSession.NewWithContent(Fixture, save, seed: 2319);
        await Commit(game, new GatherRumours(0));
        await Hire(game, 1);
        var draft = new PartyDraft([.. Roster], ["lantern"]) { SupplyQuantities = [new("lamp-oil", 1), new("pole", 6)] };
        foreach (int tick in new[] { 2, 6, 10 })
        {
            game = GameSession.Load(save);
            await Commit(game, new StartExpeditionPreparation(tick));
            await Commit(game, CautiousGold(tick, draft));
            await PassTo(game, tick + 4);
            if (tick == 6)
            {
                var lead = Assert.Single(Knowledge(game).Finds, p => p.Id == "ktt-reserve-outer");
                Assert.False(lead.Collected);
            }
        }
        var exposed = game.GetDeveloperDungeonDelve(7)!;
        Assert.Equal(7, exposed.Turns.Length);
        Assert.Single(exposed.Turns, t => t.Action == "search");
        Assert.DoesNotContain(exposed.Turns, t => t.Action == "take");
        var stored = Assert.Single(exposed.World.Objects, o => o.Id == "ktt-reserve-outer");
        Assert.True(stored.Exposed);
        Assert.Null(stored.Claim);
        Assert.Equal(0, Assert.Single(game.GetView().Library[1].Reports).TreasureSilver);
        var collected = game.GetDeveloperDungeonDelve(11)!;
        Assert.Equal(5, collected.Turns.Length);
        Assert.DoesNotContain(collected.Turns, t => t.Action == "search");
        Assert.Equal(11, Assert.Single(collected.World.Objects, o => o.Id == stored.Id).Claim);
        var report = Assert.Single(game.GetView().Library[2].Reports);
        Assert.Equal((84, 36), (report.TreasureSilver, report.Settlement.TavernSilver));
        Assert.All(report.Settlement.Awards, a => Assert.Equal((12, 21), (a.Silver, a.TreasureXp)));
    }

    [Fact]
    public async Task PorterMovesOnePhysicalSackAndTheOssuaryCanBeSurveyedFromCover()
    {
        string save = Path.Combine(directory.FullName, "porter.json");
        var game = GameSession.NewWithContent(FixturePath("porter"), save, seed: 63);
        await Commit(game, new GatherRumours(0));
        await Hire(game, 1);
        await Commit(game, new StartExpeditionPreparation(2));
        await Commit(game, Send(2, new([.. Roster], ["lantern", "lamp-oil"])));
        await PassTo(game, 6);
        game = GameSession.Load(save);
        var first = game.GetDeveloperDungeonDelve(3)!;
        Assert.Equal(new[] { "move", "release", "haul", "move" }, first.Turns.Select(t => t.Action));
        var sack = Assert.Single(first.World.Objects, o => o.Id == "ktt-porter-sack");
        Assert.Equal("ktt-freight-platform", sack.Room);
        Assert.Null(sack.Claim);
        Assert.Equal(140, Assert.Single(game.GetView().Library[0].Reports).TreasureSilver);
        Assert.DoesNotContain(Knowledge(game).Passages, p => p.Id == "ktt-e15");

        await Commit(game, new StartExpeditionPreparation(6));
        await Commit(game, CautiousGold(6, new([.. Roster], ["lantern"]) { SupplyQuantities = [new("lamp-oil", 1)] }));
        await PassTo(game, 10);
        var repeat = game.GetDeveloperDungeonDelve(7)!;
        var report = Assert.Single(game.GetView().Library[1].Reports);
        Assert.Equal(70, report.TreasureSilver);
        Assert.Equal("ktt-porter-sack", Assert.Single(report.Returned.SelectMany(m => m.Loot)).Id);
        Assert.Equal(7, Assert.Single(repeat.World.Objects, o => o.Id == sack.Id).Claim);

        await Commit(game, new StartExpeditionPreparation(10));
        await Commit(game, Send(10, new([.. Roster], ["lantern"]) { SupplyQuantities = [new("lamp-oil", 1)] }));
        await PassTo(game, 13);
        var third = game.GetDeveloperDungeonDelve(11)!;
        Assert.Empty(third.Fights);
        Assert.Equal(0, third.NoiseChecks);
        Assert.DoesNotContain("ktt-ossuary-sweep-cue", Knowledge(game).CueIds);
        var survey = Assert.Single(third.Turns, t => t.Action == "survey");
        Assert.True(survey.EncounterCheck);
        Assert.Equal("ktt-ossuary-view", survey.Location);
        Assert.Equal("ktt-e18", third.Turns.Take(survey.Number - 1).Last(t => t.Action == "move").Location);
        Assert.Equal("ktt-e18", third.Turns.Skip(survey.Number).First(t => t.Action == "move").Location);
        await PassTo(game, 14);
        Assert.Contains("ktt-ossuary-sweep-cue", Knowledge(game).CueIds);
        Assert.Equal(0, Assert.Single(game.GetView().Library[2].Reports).TreasureSilver);
        Assert.Equal(7, Assert.Single(third.World.Objects, o => o.Id == sack.Id).Claim);
    }

    [Theory]
    [InlineData(60, 2)]
    [InlineData(120, 1)]
    public async Task MappingDoublesLitMovementAndOffsetsTheDarknessPenalty(int pace, int darkTurns)
    {
        var fixture = JsonNode.Parse(File.ReadAllText(Fixture))!;
        fixture["pickups"] = new JsonArray();
        fixture["edges"]![1]!["purpose"] = "treasure";
        fixture["triggers"] = JsonNode.Parse("""
            [{
              "id": "ktt-wait-at-bench", "location": "ktt-red-dog", "activation": "entry",
              "cue": { "id": "ktt-delayed-at-bench", "text": "We stopped to examine the bench." },
              "stage": "ktt-delay", "requires_light": false
            }]
            """);
        fixture["stages"] = JsonNode.Parse("""
            [{
              "id": "ktt-delay", "options": [{
                "id": "delay", "weight": 1, "turns": 6,
                "result": { "effects": [{ "kind": "withdraw", "id": "ktt-retreat" }] }
              }]
            }]
            """);
        string pack = Path.Combine(directory.FullName, "dark-movement.json");
        File.WriteAllText(pack, fixture.ToJsonString());

        var game = GameSession.NewWithContent(pack, seed: 63);
        var crew = pace == 60 ? Roster : ["scholar", "cleric", "archer", "specialist"];
        var draft = new PartyDraft([.. crew], [])
            { SupplyQuantities = pace == 60 ? [new("torch", 1), new("pole", 6)] : [new("torch", 1)] };
        await Commit(game, new GatherRumours(0));
        await Hire(game, 1, crew);
        foreach (int tick in new[] { 2, 6 })
        {
            await Commit(game, new StartExpeditionPreparation(tick));
            var preview = game.PreviewParty(draft, Destination);
            Assert.NotNull(preview.Party);
            Assert.Equal(pace, preview.Party.FeetPerTurn);
            await Commit(game, Send(tick, draft));
            await PassTo(game, tick + 4);
            Assert.Contains(Knowledge(game).Passages, p => p.Id == "ktt-e02");
            var passage = game.GetDeveloperDungeonDelve(tick + 1)!.Turns
                .Where(t => t.Action == "move" && t.Location == "ktt-e02").ToArray();
            var lit = passage.Where(t => t.LightSource != null).ToArray();
            var dark = passage.Where(t => t.LightSource == null).ToArray();
            Assert.Equal(tick == 2 ? darkTurns : 1, lit.Length);
            Assert.Equal(darkTurns, dark.Length);
            Assert.Equal(pace, dark[0].PassageFeet);
            Assert.All(dark, t => Assert.True(t.EncounterCheck));
        }
    }

    [Theory]
    [InlineData("ktt-baths")]
    [InlineData("ktt-laundry")]
    public async Task ACarriedCasualtyCanUseTheWideStepsAndCannotLeaveTheLaundry(string incident)
    {
        var fixture = JsonNode.Parse(File.ReadAllText(Fixture))!;
        fixture["flags"] = new JsonArray();
        fixture["pickups"] = new JsonArray();
        fixture["wandering"] = new JsonArray();
        fixture["rooms"] = JsonNode.Parse("""
            [
              { "id": "ktt-mouth", "name": "Mouth", "cue": { "id": "ktt-mouth-cue", "text": "The quarry opened." } },
              { "id": "ktt-meal-ward", "name": "Meal ward", "cue": { "id": "ktt-meal-ward-cue", "text": "We passed a table." } },
              { "id": "ktt-baths", "name": "Baths", "cue": { "id": "ktt-baths-cue", "text": "We reached the baths." } },
              { "id": "ktt-laundry", "name": "Laundry", "cue": { "id": "ktt-laundry-cue", "text": "We squeezed into the laundry." } }
            ]
            """);
        fixture["edges"] = JsonNode.Parse("""
            [
              { "id": "ktt-e01", "from": "ktt-mouth", "to": "ktt-meal-ward", "feet": 60, "purpose": "treasure",
                "cue": { "id": "ktt-e01-cue", "text": "The stair went down." } },
              { "id": "ktt-e05", "from": "ktt-meal-ward", "to": "ktt-baths", "feet": 60, "purpose": "treasure",
                "cue": { "id": "ktt-e05-cue", "text": "The steps were wide enough to carry a casualty." } },
              { "id": "ktt-e08", "from": "ktt-baths", "to": "ktt-laundry", "feet": 60, "access": "empty-pack", "purpose": "treasure",
                "cue": { "id": "ktt-e08-cue", "text": "The sketch marks two exits for an unassisted walker." } },
              { "id": "ktt-e09", "from": "ktt-laundry", "to": "ktt-meal-ward", "feet": 90, "access": "small-load", "one_way": true,
                "cue": { "id": "ktt-e09-cue", "text": "The steep chute only let someone descend." } }
            ]
            """);
        fixture["triggers"] = JsonNode.Parse("""
            [{
              "id": "ktt-fall", "location": "ktt-baths", "activation": "entry",
              "cue": { "id": "ktt-fall-cue", "text": "A loose stone shifted." }, "stage": "ktt-injury"
            }]
            """);
        fixture["triggers"]![0]!["location"] = incident;
        fixture["stages"] = JsonNode.Parse("""
            [{
              "id": "ktt-injury", "options": [{
                "id": "fall", "weight": 1, "turns": 0, "result": { "effects": [
                  { "kind": "damage", "id": "ktt-lost-footing", "value": "{actor} lost their footing.",
                    "damage": { "dice": 1, "faces": 4, "direct_wounds": true } }
                ] }
              }]
            }]
            """);
        string pack = Path.Combine(directory.FullName, "laundry-pack.json");
        string save = Path.Combine(directory.FullName, "laundry-save.json");
        File.WriteAllText(pack, fixture.ToJsonString());

        var game = GameSession.NewWithContent(pack, save, seed: 63);
        await Commit(game, new GatherRumours(0));
        await Hire(game, 1);
        await Commit(game, new StartExpeditionPreparation(2));
        await Commit(game, Send(2, new([.. Roster], ["lantern", "lamp-oil"])));
        await PassTo(game, 4);
        var boundary = JsonNode.Parse(File.ReadAllText(save))!;
        var fighter = boundary["state"]!["expeditions"]![0]!["main"]!["members"]!.AsArray()
            .Single(m => m!["id"]!.GetValue<string>() == "fighter")!;
        fighter["health"]!["wounds"] = 1;
        fighter["health"]!["stamina"] = 0;
        File.WriteAllText(save, boundary.ToJsonString());

        game = GameSession.Load(save);
        await PassTo(game, 6);
        game = GameSession.Load(save);
        var delve = game.GetDeveloperDungeonDelve(3)!;
        Assert.DoesNotContain(delve.Turns, t => t.Location == "ktt-e09");
        if (incident == "ktt-laundry")
        {
            Assert.Equal(incident, delve.EndRoom);
            Assert.Single(delve.Turns, t => t.Location == "ktt-e08");
            Assert.Empty(game.GetView().Library[0].Reports);
        }
        else
        {
            Assert.Equal("ktt-mouth", delve.EndRoom);
            Assert.DoesNotContain(delve.Turns, t => t.Location == "ktt-e08");
            Assert.Equal(2, delve.Turns.Count(t => t.Location == "ktt-e05"));
            Assert.Contains("ktt-e08-cue", Knowledge(game).CueIds);
            Assert.DoesNotContain(Knowledge(game).Passages, p => p.Id == "ktt-e08");
            Assert.False(Assert.Single(game.GetView().Library[0].Reports).Returned.Single(m => m.Id == "fighter").Health.Mobile);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WanderingSkeletonNeedsAnOpenApproachAndFallsBackWithoutRedrawing(bool open)
    {
        var fixture = JsonNode.Parse(File.ReadAllText(Fixture))!;
        fixture["rooms"]!.AsArray().RemoveAt(2);
        fixture["rooms"]![0]!.AsObject().Remove("wandering");
        fixture["rooms"]![1]!["wandering"] = "deep";
        fixture["edges"]!.AsArray().RemoveAt(1);
        fixture["edges"]![0]!["inward_flag"] = "ktt-wander-open";
        fixture["pickups"] = new JsonArray();
        fixture["flags"] = new JsonArray("ktt-wander-open");
        fixture["opponents"] = JsonNode.Parse("""
            [{
              "id": "ktt-wander-skeleton", "name": "a skeleton", "hit_dice": 1, "stamina": 0,
              "wounds": 1, "defence": 0, "armour": 0, "damage_die": 4, "morale": 12
            }]
            """);
        fixture["wandering"] = JsonNode.Parse("""
            [{ "id": "deep", "results": [
              { "id": "ktt-distant", "weight": 1, "cue": { "id": "ktt-distant-cue", "text": "Distant steps went by." } },
              { "id": "ktt-near", "weight": 10000, "stage": "ktt-fight", "once": true, "needs_approach": true,
                "fallback": "ktt-distant", "cue": { "id": "ktt-near-cue", "text": "A skeleton reached us." } }
            ] }]
            """);
        fixture["triggers"] = JsonNode.Parse("""
            [
              { "id": "ktt-open", "location": "ktt-mouth", "activation": "entry",
                "cue": { "id": "ktt-open-cue", "text": "The door stood ajar." }, "stage": "ktt-open-door" },
              { "id": "ktt-listen", "location": "ktt-dare-stair", "activation": "entry",
                "cue": { "id": "ktt-listen-cue", "text": "We stopped on the landing." }, "stage": "ktt-probe" }
            ]
            """);
        fixture["stages"] = JsonNode.Parse("""
            [
              { "id": "ktt-open-door", "options": [
                { "id": "open", "weight": 1, "turns": 0,
                  "result": { "effects": [{ "kind": "set-flag", "id": "ktt-wander-open" }] } }
              ] },
              { "id": "ktt-probe", "options": [
                { "id": "probe", "weight": 1, "turns": 0, "result": { "effects": [] } }
              ] },
              { "id": "ktt-fight", "options": [
                { "id": "fight", "weight": 1, "turns": 0, "check": { "kind": "combat", "subject": "ktt-wander-skeleton" },
                  "result": { "effects": [] }, "failure": { "effects": [] } }
              ] }
            ]
            """);
        var effects = fixture["stages"]![1]!["options"]![0]!["result"]!["effects"]!.AsArray();
        if (!open) effects.Add(new JsonObject { ["kind"] = "clear-flag", ["id"] = "ktt-wander-open" });
        for (int i = 0; i < 24; i++)
            effects.Add(new JsonObject { ["kind"] = "noise-check", ["id"] = "ktt-listen-check" });
        effects.Add(new JsonObject { ["kind"] = "withdraw", ["id"] = "ktt-home" });
        string pack = Path.Combine(directory.FullName, "wandering.json");
        string save = Path.Combine(directory.FullName, "wandering-save.json");
        File.WriteAllText(pack, fixture.ToJsonString());

        var game = GameSession.NewWithContent(pack, save, seed: 63);
        await Commit(game, new GatherRumours(0));
        await Hire(game, 1);
        await Commit(game, new StartExpeditionPreparation(2));
        await Commit(game, Send(2, new([.. Roster], ["lantern", "lamp-oil"])));
        await PassTo(game, 6);
        game = GameSession.Load(save);
        var delve = game.GetDeveloperDungeonDelve(3)!;
        Assert.Equal(24, delve.NoiseChecks);
        Assert.All(delve.NoiseTrace, check =>
            Assert.Equal(new DungeonNoiseCheck(1, "ktt-dare-stair", "deep"), check));
        Assert.Equal(24, delve.NoiseTrace.Length);
        Assert.Equal(open ? 1 : 0, delve.Fights.Length);
        if (open)
        {
            var fight = Assert.Single(delve.Fights);
            Assert.Equal("ktt-e01", fight.Approach);
            Assert.True(fight.Wandering);
        }
        Assert.Equal(open, Knowledge(game).CueIds.Contains("ktt-near-cue"));
        Assert.Contains("ktt-distant-cue", Knowledge(game).CueIds);
    }

    [Theory]
    [InlineData("leave-bound", "retreat-with-cuff", false, false)]
    [InlineData("open-from-post", "retreat-with-cuff", true, false)]
    [InlineData("open-from-post", "refasten-original", false, false)]
    [InlineData("open-from-post", "fit-blank", true, true)]
    public async Task BindingChangesKeepOriginalAndBlankAsSeparatePhysicalObjects(
        string openingChoice, string followUp, bool tookCuff, bool fittedBlank)
    {
        var fixture = JsonNode.Parse(File.ReadAllText(FixturePath("bindings")))!;
        KeepOnly(fixture["stages"]![0]!["options"]!.AsArray(), openingChoice);
        KeepOnly(fixture["stages"]![1]!["options"]!.AsArray(), followUp);
        fixture["triggers"]![0]!["cue"]!["kind"] = "obstacle";
        fixture["cues"] = JsonNode.Parse("""
            [{
              "id": "ktt-aisle-clear", "text": "The figure could no longer reach across the aisle.",
              "clears": "ktt-demo-cuff-cue"
            }]
            """);
        if (openingChoice == "open-from-post" && followUp is "refasten-original" or "fit-blank")
        {
            var effects = fixture["stages"]![1]!["options"]![0]!["result"]!["effects"]!.AsArray();
            effects.Add(new JsonObject { ["kind"] = "witness", ["id"] = "ktt-aisle-clear" });
        }
        string site = Path.Combine(directory.FullName, "bindings.json");
        File.WriteAllText(site, fixture.ToJsonString());
        string save = Path.Combine(directory.FullName, "town.json");
        var game = GameSession.NewWithContent(site, save, seed: fittedBlank ? 15ul : 4ul);
        await Commit(game, new GatherRumours(0));
        await Hire(game, 1);
        await Commit(game, new StartExpeditionPreparation(2));
        await Commit(game, Send(2, new([.. Roster], ["lantern", "lamp-oil"])));
        await PassTo(game, 5);
        Assert.Empty(Knowledge(game).Facts);
        await PassTo(game, 6);
        game = GameSession.Load(save);
        var delve = game.GetDeveloperDungeonDelve(3)!;
        var cuff = delve.World.Objects.Single(o => o.Id == "ktt-demo-silver-cuff");
        var blank = delve.World.Objects.Single(o => o.Id == "ktt-demo-blank");
        Assert.Equal(tookCuff ? null : "ktt-demo-ward", cuff.Room);
        Assert.Equal(tookCuff ? 3 : null, cuff.Claim);
        if (!tookCuff) Assert.False(cuff.Exposed);
        Assert.Equal("ktt-demo-ward", blank.Room);
        Assert.Equal(fittedBlank, blank.Bound);
        Assert.Null(blank.Claim);
        Assert.Equal(fittedBlank, delve.World.Flags.Contains("ktt-demo-blank-in-place"));
        var knownObstacle = Assert.Single(Knowledge(game).Facts, f => f.Id == "ktt-demo-cuff-cue");
        Assert.Equal(DungeonFactKind.Obstacle, knownObstacle.Kind);
        Assert.Equal(openingChoice == "open-from-post" && followUp is "refasten-original" or "fit-blank", knownObstacle.Cleared);
        Assert.Equal(new ReportReference(3, 0), knownObstacle.Report);
        if (openingChoice == "open-from-post")
            Assert.Equal(tookCuff, Assert.Single(Knowledge(game).Finds, p => p.Id == cuff.Id).Collected);
        var report = Assert.Single(game.GetView().Library[0].Reports);
        Assert.Equal(tookCuff ? 84 : 0, report.TreasureSilver);
        Assert.Equal(tookCuff ? 1 : 0, report.Returned.SelectMany(m => m.Loot).Count(i => i.Id == cuff.Id));
        if (tookCuff)
        {
            await Commit(game, new StartExpeditionPreparation(6));
            await Commit(game, Send(6, new([.. Roster], ["lantern"]) { SupplyQuantities = [new("lamp-oil", 1)] }));
            await PassTo(game, 10);
            Assert.DoesNotContain(game.GetView().Library[1].Reports.SelectMany(r => r.Returned).SelectMany(m => m.Loot),
                i => i.Id == cuff.Id);
        }

        static void KeepOnly(JsonArray options, string id)
        {
            for (int i = options.Count - 1; i >= 0; i--)
                if (options[i]!["id"]!.GetValue<string>() != id) options.RemoveAt(i);
        }
    }

    [Theory]
    [InlineData(0, 1, true)]
    [InlineData(0, 2, false)]
    [InlineData(-1, 1, false)]
    public async Task FinalZeroSkillChanceNeedsTwoOnesAndNegativeCannotSucceed(int modifier, int second, bool success)
    {
        var fixture = JsonNode.Parse(File.ReadAllText(Fixture))!;
        fixture["triggers"] = JsonNode.Parse("""
            [{"id":"zero-skill","activation":"entry","location":"ktt-mouth","stage":"zero-stage",
              "cue":{"id":"zero-skill-cue","text":"A narrow latch."}}]
            """);
        fixture["stages"] = JsonNode.Parse("""
            [{"id":"zero-stage","options":[{"id":"try-latch","weight":1,"turns":0,
              "check":{"kind":"skill","chance":0,"modifier":0},
              "result":{"effects":[{"kind":"set-flag","id":"ktt-cache-open"},{"kind":"withdraw","id":"home"}]},
              "failure":{"effects":[{"kind":"withdraw","id":"home"}]}}]}]
            """);
        fixture["stages"]![0]!["options"]![0]!["check"]!["modifier"] = modifier;
        string pack = Path.Combine(directory.FullName, "skill.json");
        string save = Path.Combine(directory.FullName, "skill-save.json");
        File.WriteAllText(pack, fixture.ToJsonString());
        var game = GameSession.NewWithContent(pack, save, seed: 63);
        await Commit(game, new GatherRumours(0));
        await Hire(game, 1, ["fighter"]);
        await Commit(game, new StartExpeditionPreparation(2));
        await Commit(game, Send(2, new(["fighter"], ["lantern", "lamp-oil"])));
        await PassTo(game, 4);
        ulong randomState = 0;
        while (true)
        {
            var dice = new Tavern.Core.Simulation.Dice(randomState);
            dice.Roll(1); // the single authored option
            if (dice.Roll(6) == 1 && dice.Roll(6) == second) break;
            randomState++;
        }
        var checkpoint = JsonNode.Parse(File.ReadAllText(save))!;
        checkpoint["state"]!["expeditions"]![0]!["random_state"] = randomState;
        File.WriteAllText(save, checkpoint.ToJsonString());
        game = GameSession.Load(save);
        await PassTo(game, 5);
        Assert.Equal(success, game.GetDeveloperDungeonDelve(3)!.World.Flags.Contains("ktt-cache-open"));
        await PassTo(game, 6);
        Assert.Equal(success, GameSession.Load(save).GetDeveloperDungeonDelve(3)!.World.Flags.Contains("ktt-cache-open"));
    }

    [Theory]
    [InlineData("fighter", 0, false, false)]
    [InlineData("fighter", -4, true, false)]
    [InlineData("archer", -4, false, false)]
    [InlineData("fighter", -5, false, false)]
    [InlineData("fighter", -1, false, false)]
    [InlineData("fighter", -2, false, false)]
    [InlineData("fighter", -1, false, true)]
    [InlineData("fighter", -2, false, true)]
    public async Task PointcrawlDamageDistinguishesCrawlingMortalRescueAndDeath(string victim, int wounds, bool retired, bool restAtEntrance)
    {
        var fixture = JsonNode.Parse(File.ReadAllText(Fixture))!;
        fixture["rooms"]!.AsArray().RemoveAt(2);
        fixture["edges"]!.AsArray().RemoveAt(1);
        foreach (string field in new[] { "pickups", "flags", "wandering" }) fixture[field] = new JsonArray();
        foreach (var room in fixture["rooms"]!.AsArray()) room!.AsObject().Remove("wandering");
        fixture["triggers"] = JsonNode.Parse("""
            [{"id":"damage-test","activation":"entry","location":"ktt-dare-stair","stage":"damage-stage",
              "cue":{"id":"damage-test-cue","text":"A hidden spike."}}]
            """);
        fixture["stages"] = JsonNode.Parse("""
            [{"id":"damage-stage","options":[{"id":"spike","weight":1,"turns":0,"result":{"effects":[
              {"kind":"damage","id":"spike-hit","value":"{actor} was struck by a spike.","damage":{"dice":1,"faces":6,"direct_wounds":true}},
              {"kind":"withdraw","id":"home"}]}}]}]
            """);
        if (wounds == -5)
        {
            fixture["pickups"] = JsonNode.Parse("""
                [{"id":"test-pendant","name":"a silver pendant","room":"ktt-dare-stair","kind":"valuable","silver":216}]
                """);
            fixture["stages"]![0]!["options"]![0]!["result"]!["effects"]!.AsArray().Insert(0,
                new JsonObject { ["kind"] = "take", ["id"] = "test-pendant" });
        }
        string pack = Path.Combine(directory.FullName, "damage.json");
        string save = Path.Combine(directory.FullName, "damage-save.json");
        File.WriteAllText(pack, fixture.ToJsonString());
        var game = GameSession.NewWithContent(pack, save, seed: 63);
        string[] party = wounds == 0 ? [victim] : [victim, "specialist"];
        await Commit(game, new GatherRumours(0));
        await Hire(game, 1, party);
        await Commit(game, new StartExpeditionPreparation(2));
        await Commit(game, Send(2, new([.. party], ["lantern", "lamp-oil"])));
        await PassTo(game, 4);
        ulong randomState = 0;
        while (true)
        {
            var dice = new Tavern.Core.Simulation.Dice(randomState);
            dice.Roll(3); // the single visible route
            dice.Roll(1); // the spike option
            if (dice.Roll(6) == 6 && (wounds is not (-1 or -2) || (dice.Roll(5) == 5) == restAtEntrance)) break;
            randomState++;
        }
        var checkpoint = JsonNode.Parse(File.ReadAllText(save))!;
        var trip = checkpoint["state"]!["expeditions"]![0]!;
        trip["random_state"] = randomState;
        var member = trip["main"]!["members"]!.AsArray().Single(m => m!["id"]!.GetValue<string>() == victim)!;
        member["health"]!["wounds"] = 6 + wounds;
        File.WriteAllText(save, checkpoint.ToJsonString());
        game = GameSession.Load(save);
        if (restAtEntrance)
        {
            await PassTo(game, 5);
            Assert.Equal("rest", Assert.Single(game.GetDeveloperDecisions(3), d => d.Context == "DungeonEntranceRest").Selection.Action);
            string copy = Path.Combine(directory.FullName, "entrance-rest-copy.json");
            await game.SaveCopyAsync(copy);
            foreach (var branch in new[] { game, GameSession.Load(copy) })
            {
                await PassTo(branch, 6);
                Assert.Empty(branch.GetView().Library[0].Reports);
                await PassTo(branch, 7);
                var arrival = Assert.Single(branch.GetView().Library[0].Reports);
                Assert.Contains(arrival.Log, o => o.Action == "RegainedMobility" && o.Actor == victim && o.Tick == 6);
                Assert.Contains(arrival.Log, o => o.Action == "Rested" && o.Tick == 6);
                var health = Assert.Single(arrival.Returned, m => m.Id == victim).Health;
                Assert.Equal(wounds, health.Wounds);
                Assert.True(health.Mobile);
                Assert.False(health.CanFight);
                Assert.Null(branch.PreviewParty(new([victim], []), Destination).Error);
            }
            Assert.Equal(File.ReadAllText(save), File.ReadAllText(copy));
            return;
        }
        await PassTo(game, 6);
        game = GameSession.Load(save);
        var report = Assert.Single(game.GetView().Library[0].Reports);
        Assert.Contains(report.Log, o => o.Subject == "spike-hit" && o.Actor == victim && o.Value == 6);
        if (wounds >= -2 || retired)
        {
            var health = Assert.Single(report.Returned, m => m.Id == victim).Health;
            Assert.Equal(wounds, health.Wounds);
            Assert.False(health.Mobile);
            Assert.Equal(retired, health.Retired);
            Assert.Equal(wounds == 0, health.CanCrawl);
            Assert.DoesNotContain(report.Log, o => o.Action == "Died" && o.Actor == victim);
            if (wounds == 0) Assert.Contains(game.GetDeveloperDungeonDelve(3)!.Turns, t => t.Pace == 30);
            if (wounds is -1 or -2)
            {
                var draft = new PartyDraft([victim], []);
                Assert.NotNull(game.PreviewParty(draft, Destination).Error);
                Assert.False(game.GetView().Roster.Single(m => m.Person.Id == victim).Condition!.Mobile);
                string copy = Path.Combine(directory.FullName, "town-rest-copy.json");
                await game.SaveCopyAsync(copy);
                foreach (var branch in new[] { game, GameSession.Load(copy) })
                {
                    await PassTo(branch, 7);
                    var resting = branch.GetView().Roster.Single(m => m.Person.Id == victim).Condition!;
                    Assert.Equal(wounds, resting.Wounds);
                    Assert.True(resting.Mobile);
                    Assert.False(resting.CanFight);
                    Assert.Null(branch.PreviewParty(draft, Destination).Error);
                    Assert.False(branch.GetView().Library[0].Reports[0].Returned.Single(m => m.Id == victim).Health.Mobile);
                    await PassTo(branch, 6 + 4 * (1 - wounds));
                    Assert.True(branch.GetView().Roster.Single(m => m.Person.Id == victim).Condition!.CanFight);
                }
                Assert.Equal(File.ReadAllText(save), File.ReadAllText(copy));
            }
            if (retired)
            {
                await PassTo(game, 26);
                Assert.NotNull(game.PreviewParty(new([victim], []), Destination).Error);
            }
        }
        else
        {
            Assert.DoesNotContain(report.Returned, m => m.Id == victim);
            Assert.Contains(report.Log, o => o.Action == "Died" && o.Actor == victim);
            if (wounds == -5)
            {
                var memorial = Assert.Single(game.GetView().Memorial, m => m.AdventurerId == victim);
                var pendant = Assert.Single(memorial.Equipment.Carried, i => i.Id == "test-pendant");
                Assert.Equal(("treasure", "Treasure · 21 Gulden 6 Sechser"), (pendant.ArtKey, pendant.Name));
                Assert.Empty(TreasureLoad.From(report));
            }
        }
    }

    [Theory]
    [InlineData(859, false, 3, 6, 7)]
    [InlineData(47, true, 1, 2, -1)]
    public async Task ThirdWrestleAndSharedRescueDamageResolveBeforeTheReliefSets(
        int seed, bool injured, int held, int reliefWounds, int captiveWounds)
    {
        string save = Path.Combine(directory.FullName, "embrace.json");
        var game = GameSession.NewWithContent(FixturePath("embrace"), save, seed: (ulong)seed);
        await Commit(game, new GatherRumours(0));
        await Hire(game, 1);
        await Commit(game, new StartExpeditionPreparation(2));
        await Commit(game, new Dispatch(2, new([.. Roster], ["lantern", "lamp-oil"]), Destination, ExpeditionOrder.Explore));
        await PassTo(game, 4);
        if (injured)
        {
            // The keyed rescue blow starts with a mobile but exhausted, wounded lead.
            var boundary = JsonNode.Parse(File.ReadAllText(save))!;
            var fighter = boundary["state"]!["expeditions"]![0]!["main"]!["members"]!.AsArray()
                .Single(m => m!["id"]!.GetValue<string>() == "fighter")!;
            fighter["health"]!["wounds"] = 3;
            fighter["health"]!["stamina"] = 0;
            File.WriteAllText(save, boundary.ToJsonString());
            game = GameSession.Load(save);
        }
        await PassTo(game, 6);
        game = GameSession.Load(save);
        var delve = game.GetDeveloperDungeonDelve(3)!;
        var embrace = Assert.Single(delve.Embraces);
        Assert.Equal(("fighter", held, reliefWounds, captiveWounds, false),
            (embrace.Captive, embrace.HeldTurns, embrace.ReliefWounds, embrace.CaptiveWounds, embrace.Set));
        Assert.Equal(injured ? 4 : null, embrace.SharedDamage);
        var returned = Assert.Single(game.GetView().Library[0].Reports).Returned.Single(m => m.Id == "fighter");
        Assert.Equal(captiveWounds, returned.Health.Wounds);
        Assert.Equal(!injured, returned.Health.Mobile);
        Assert.Equal(injured, delve.World.BrokenReliefs.Contains("ktt-embrace"));
        Assert.Empty(game.GetView().Memorial);
    }

    [Fact]
    public async Task FinishedReliefCanBeRecognizedAndItsSeparateJournalDelivered()
    {
        string save = Path.Combine(directory.FullName, "relief.json");
        var game = GameSession.NewWithContent(FixturePath("embrace"), save, seed: 453);
        await Commit(game, new GatherRumours(0));
        await Hire(game, 1);
        await Commit(game, new StartExpeditionPreparation(2));
        await Commit(game, new Dispatch(2, new([.. Roster], ["lantern", "lamp-oil"]), Destination, ExpeditionOrder.Explore));
        await PassTo(game, 6);
        var embrace = Assert.Single(game.GetDeveloperDungeonDelve(3)!.Embraces);
        Assert.Equal(("fighter", 3, true), (embrace.Captive, embrace.HeldTurns, embrace.Set));
        Assert.Equal(Whereabouts.ReportedMissing, game.GetView().Roster.Single(a => a.Person.Id == embrace.Captive).Status);
        Assert.Empty(game.GetView().Memorial);

        Assert.NotNull(game.Validate(new StartExpeditionPreparation(6, 99)));
        var beforeSearch = File.ReadAllBytes(save);
        await Commit(game, new StartExpeditionPreparation(6, 3));
        game = GameSession.Load(save);
        var searchDraft = new PartyDraft(["cleric", "archer", "specialist"], [])
            { SupplyQuantities = [new("lantern", 1), new("lamp-oil", 1)] };
        Assert.Equal(3, game.GetView().PreparingSearchFor);
        Assert.NotNull(game.Validate(new Dispatch(6, searchDraft, Destination, ExpeditionOrder.Explore)));
        Assert.NotNull(game.Validate(new SetSearchTarget(6, 99)));
        await Commit(game, new SetSearchTarget(6, null));
        Assert.Null(GameSession.Load(save).GetView().PreparingSearchFor);
        await Commit(game, new SetSearchTarget(6, 3));
        var missing = searchDraft with { StockOnly = true, SupplyQuantities = [new("lamp-oil", 1)] };
        var invalid = new SearchExpedition(6, 3, missing);
        Assert.NotNull(game.Validate(invalid));
        Assert.False((await game.CommitAsync(invalid)).Committed);
        await Commit(game, new FinishExpeditionPreparation(6));
        Assert.Equal(beforeSearch, File.ReadAllBytes(save));
        game = GameSession.Load(save);
        Assert.Null(game.GetView().PreparingSearchFor);
        Assert.Contains(3, game.GetView().SearchableDepartures);
        await Commit(game, new StartExpeditionPreparation(6, 3));
        await Commit(game, new SearchExpedition(6, 3, searchDraft));
        Assert.Equal(7, game.GetView().Time.Tick);
        Assert.Null(GameSession.Load(save).GetView().PreparingSearchFor);
        await PassTo(game, 9);
        game = GameSession.Load(save);
        Assert.Empty(game.GetView().Memorial);
        Assert.Single(game.GetView().Library[0].Reports);
        await PassTo(game, 10);
        game = GameSession.Load(save);
        Assert.Equal("fighter", Assert.Single(game.GetView().Memorial).AdventurerId);
        Assert.DoesNotContain(3, game.GetView().SearchableDepartures);
        var recovered = Assert.Single(game.GetView().Library[0].Reports.Where(r => r.JournalDelivery != null));
        Assert.Equal("fighter", recovered.JournalDelivery!.BearerId);
        Assert.Equal(7, recovered.JournalDelivery.FinderDepartureTick);
        var finder = Assert.Single(game.GetView().Library[1].Reports);
        var observation = Assert.Single(finder.Log, o => o.Action == "DungeonDeathIdentified" && o.Subject == "fighter");
        var memorial = Assert.Single(game.GetView().Memorial);
        Assert.True(memorial.IdentifiedLater);
        Assert.Equal((observation.Tick, observation.Location, 7),
            (memorial.EvidenceTick, memorial.EvidenceLocation, memorial.Report.DepartureTick));
        Assert.Equal("expedition-journal-3", Assert.Single(finder.Returned.SelectMany(m => m.Loot)).Id);

        await Commit(game, new StartExpeditionPreparation(10));
        await Commit(game, new Dispatch(10, searchDraft, Destination, ExpeditionOrder.Explore));
        await PassTo(game, 14);
        game = GameSession.Load(save);
        var revisit = Assert.Single(game.GetView().Library[2].Reports);
        Assert.Contains(revisit.Log, o => o.Subject == "dungeon-remains-3-fighter");
        Assert.DoesNotContain(revisit.Log, o => o.Action == "DungeonDeathIdentified" && o.Subject == "fighter");
        Assert.DoesNotContain(game.GetDeveloperDecisions(11).SelectMany(d => d.Selection.EligibleActions),
            option => option.Id == "identify:dungeon-remains-3-fighter");
    }

    [Fact]
    public async Task DeadlineRescueAndLateSkeletonUseTheSameSavedOrigin()
    {
        string save = Path.Combine(directory.FullName, "capture.json");
        var game = GameSession.NewWithContent(FixturePath("supper"), save, seed: 15);
        await Commit(game, new GatherRumours(0));
        await Hire(game, 1);
        await Commit(game, new StartExpeditionPreparation(2));
        await Commit(game, new Dispatch(2, new([.. Roster], ["lantern", "lamp-oil"]), Destination, ExpeditionOrder.Explore));
        await PassTo(game, 5);
        Assert.Empty(Knowledge(game).Rescues);
        Assert.Empty(game.GetView().Library[0].Reports);
        game = GameSession.Load(save);
        await PassTo(game, 6);
        var lead = Assert.Single(Knowledge(game).Rescues);
        Assert.Equal(new DungeonKnownRescue(3, "fighter", "ktt-supper-hall"), lead);
        Assert.Contains("ktt-service-reply-cue", Knowledge(game).CueIds);
        Assert.Contains("ktt-cup-leak-cue", Knowledge(game).CueIds);
        Assert.Equal(Whereabouts.ReportedMissing, game.GetView().Roster.Single(a => a.Person.Id == lead.PersonId).Status);

        var searchDraft = new PartyDraft(["cleric", "archer", "specialist"], [])
            { SupplyQuantities = [new("lantern", 1), new("lamp-oil", 1)] };
        string late = Path.Combine(directory.FullName, "late.json");
        await game.SaveCopyAsync(late);

        await PassTo(game, 10);
        await Commit(game, new StartExpeditionPreparation(10));
        await Commit(game, new SearchExpedition(10, 3, searchDraft));
        await PassTo(game, 12);
        string copy = Path.Combine(directory.FullName, "rescue-copy.json");
        await game.SaveCopyAsync(copy);
        var replay = GameSession.Load(copy);
        foreach (var run in new[] { game, replay })
        {
            await PassTo(run, 13);
            var trip = run.GetDeveloperDungeonDelve(11)!;
            Assert.Equal(13, trip.Tick);
            Assert.Equal(new[] { "move", "show-cover", "move", "repair", "divert", "fill", "rest", "move" },
                trip.Turns.Select(t => t.Action));
            Assert.Equal("ktt-service-sill", trip.Turns[6].Location);
            Assert.DoesNotContain(trip.Turns.Skip(6), t => t.Location == "ktt-e21");
            Assert.Single(Knowledge(run).Rescues);
            await PassTo(run, 14);
            var original = run.GetView().Library[0];
            Assert.Contains(original.Reports.SelectMany(r => r.Returned), m => m.Id == lead.PersonId);
            Assert.Contains(original.Reports.SelectMany(r => r.Log), o => o.Action == "Rescued" && o.Actor == lead.PersonId);
            Assert.Contains(run.GetView().Library[1].Reports.SelectMany(r => r.Log),
                o => o.Action == "FreedCaptive" && o.Subject == lead.PersonId);
            Assert.Empty(Knowledge(run).Rescues);
        }
        Assert.Equal(File.ReadAllBytes(save), File.ReadAllBytes(copy));

        game = GameSession.Load(late);
        await PassTo(game, 11);
        await Commit(game, new StartExpeditionPreparation(11));
        await Commit(game, new SearchExpedition(11, 3, searchDraft));
        await PassTo(game, 13);
        game = GameSession.Load(late);
        Assert.Empty(game.GetView().Memorial);
        Assert.Single(game.GetView().Library[0].Reports);
        await PassTo(game, 14);
        var lateTrip = game.GetDeveloperDungeonDelve(12)!;
        var skeleton = Assert.Single(lateTrip.Fights);
        Assert.True(skeleton.Won);
        Assert.Contains("3-fighter", skeleton.Id);
        Assert.Empty(game.GetView().Library[0].Reports.Where(r => r.JournalDelivery != null));
        await PassTo(game, 15);
        game = GameSession.Load(late);
        var journal = Assert.Single(game.GetView().Library[0].Reports.Where(r => r.JournalDelivery != null));
        Assert.Equal(lead.PersonId, journal.JournalDelivery!.BearerId);
        Assert.Equal(12, journal.JournalDelivery.FinderDepartureTick);
        var returned = Assert.Single(game.GetView().Library[1].Reports);
        Assert.Equal(0, returned.TreasureSilver);
        Assert.Equal(0, returned.Settlement.Awards.Sum(a => a.TreasureXp));
        Assert.True(returned.Settlement.Awards.Sum(a => a.CombatXp) > 0);
        Assert.Equal("expedition-journal-3", Assert.Single(returned.Returned.SelectMany(m => m.Loot)).Id);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnObserverReportsTheReplyAndOnlyReportsALeakInView(bool seesStation)
    {
        var fixture = JsonNode.Parse(File.ReadAllText(FixturePath("supper")))!;
        var admission = fixture["stages"]![0]!["options"]![0]!["result"]!["effects"]!.AsArray();
        admission.Add(new JsonObject
        {
            ["kind"] = "leave-observer",
            ["id"] = "ktt-service-sill",
            ["value"] = seesStation ? "station-in-view" : null
        });
        string pack = Path.Combine(directory.FullName, "observer-pack.json");
        string save = Path.Combine(directory.FullName, "observer.json");
        File.WriteAllText(pack, fixture.ToJsonString());

        var game = GameSession.NewWithContent(pack, save, seed: 15);
        await Commit(game, new GatherRumours(0));
        await Hire(game, 1);
        await Commit(game, new StartExpeditionPreparation(2));
        await Commit(game, new Dispatch(2, new([.. Roster], ["lantern", "lamp-oil"]), Destination, ExpeditionOrder.Explore));
        await PassTo(game, 5);
        var branch = Assert.Single(game.GetDeveloperDungeonDelve(3)!.Branches);
        Assert.Equal("ktt-mouth", branch.EndRoom);
        Assert.DoesNotContain(branch.Turns, t => t.Location == "ktt-e21");
        Assert.Empty(Knowledge(game).CueIds);

        game = GameSession.Load(save);
        await PassTo(game, 6);
        var entry = Assert.Single(game.GetView().Library);
        Assert.Equal(2, entry.Reports.Length);
        var account = Assert.Single(entry.Reports, r => r.Returned.Any(m => m.Id == branch.PersonId));
        Assert.Contains(account.Log, o => o.Action == "DungeonCue" && o.Subject == "ktt-service-reply-cue");
        Assert.Equal(seesStation, account.Log.Any(o => o.Action == "DungeonCue" && o.Subject == "ktt-cup-leak-cue"));
        Assert.Equal(seesStation, account.Log.Any(o => o.Action == "DungeonMissingWitness" && o.Subject == "fighter"));
        Assert.DoesNotContain(account.Log, o => o.Action == "DungeonPassageMapped" && o.Subject == "ktt-e21");
    }

    [Theory]
    [InlineData(true, 22, 2, false)]
    [InlineData(false, 26, 4, false)]
    [InlineData(true, 0, 0, true)]
    public async Task SupperRescueTimingAndPreActionForecasts(bool mapped, int turns, int lightLeft, bool forecastOnly)
    {
        string save = Path.Combine(directory.FullName, "supper-route.json");
        string pack = FixturePath("supper-route");
        if (forecastOnly)
        {
            var fixture = JsonNode.Parse(File.ReadAllText(pack))!;
            var cup = fixture["triggers"]!.AsArray().Single(t => t!["id"]!.GetValue<string>() == "ktt-cup-shelf")!;
            cup["activation"] = "optional";
            pack = Path.Combine(directory.FullName, "forecast-route.json");
            File.WriteAllText(pack, fixture.ToJsonString());
        }
        var game = GameSession.NewWithContent(pack, save, seed: 212);
        await Commit(game, new GatherRumours(0));
        await Hire(game, 1);
        await Commit(game, new StartExpeditionPreparation(2));
        await Commit(game, new Dispatch(2, new([.. Roster], ["lantern", "lamp-oil"]), Destination, ExpeditionOrder.Explore));
        await PassTo(game, 6);
        Assert.Equal("fighter", Assert.Single(Knowledge(game).Rescues).PersonId);
        Assert.Contains("ktt-service-reply-cue", Knowledge(game).CueIds);

        var boundary = JsonNode.Parse(File.ReadAllText(save))!;
        var origin = boundary["state"]!["expeditions"]![0]!;
        var captive = origin["dungeon_captivity"]!["group"]!["members"]![0]!["health"]!;
        // Begin the comparison with the same casualty and the same witness account.
        captive["wounds"] = -1;
        captive["stamina"] = 0;
        captive["mobile"] = false;
        if (!mapped)
        {
            foreach (var report in origin["entry"]!["reports"]!.AsArray())
            {
                var log = report!["log"]!.AsArray();
                for (int i = log.Count - 1; i >= 0; i--)
                    if (log[i]!["action"]!.GetValue<string>() is "DungeonPassageMapped" or "DungeonRoomMapped")
                        log.RemoveAt(i);
            }
        }
        File.WriteAllText(save, boundary.ToJsonString());

        game = GameSession.Load(save);
        Assert.Equal(mapped, Knowledge(game).Passages.Any(p => p.Id == "ktt-e16"));
        var draft = new PartyDraft(["cleric", "archer", "specialist"], [])
        {
            SupplyQuantities = [new("lantern", 1), new("lamp-oil", 1), new("torch", 1), new("pole", 6)]
        };
        await PassTo(game, 10);
        await Commit(game, new StartExpeditionPreparation(10));
        Assert.Equal(60, game.PreviewParty(draft, Destination).Party!.FeetPerTurn);
        await Commit(game, new SearchExpedition(10, 3, draft));
        await PassTo(game, 13);
        Assert.Single(Knowledge(game).Rescues);
        var forecast = game.GetDeveloperDecisions(11).Select(d => d.DungeonLight)
            .First(f => f?.Room == "ktt-scullery")!;
        Assert.Equal(5, forecast.ReturnNow);
        Assert.Equal(mapped && !forecastOnly ? 8 : 7, forecast.ReturnCasualty);
        if (forecastOnly)
        {
            var advance = Assert.Single(forecast.Advance, p => p.Choice == "ktt-e20");
            Assert.Equal(7, advance.Current);
            Assert.Equal(11, advance.Casualty);
            Assert.Contains(forecast.Advance, p => p.Choice == "action:ktt-cup-shelf");
            Assert.Equal(0, forecast.Band);
            return;
        }
        var trace = game.GetDeveloperDungeonDelve(11)!;
        Assert.Equal(turns, trace.Turns.Length);
        Assert.Equal(lightLeft, trace.Turns[^1].LightRemaining);
        Assert.Equal(mapped ? 0 : 2, trace.Turns.Count(t => t.LightSource?.StartsWith("torch", StringComparison.Ordinal) == true));
        Assert.Contains(trace.Turns, t => t.Action == "give-reply" && t.Location == "ktt-service-sill");
        var fill = trace.Turns.Single(t => t.Action == "fill");
        Assert.Equal(new[] { "repair", "divert", "fill" }, trace.Turns.Skip(fill.Number - 3).Take(3).Select(t => t.Action));
        Assert.All(trace.Turns.Take(fill.Number).Where(t => t.Action == "move"), t => Assert.Equal(60, t.Pace));
        Assert.All(trace.Turns.Skip(fill.Number).Where(t => t.Action == "move"), t => Assert.Equal(30, t.Pace));
        Assert.DoesNotContain(trace.Turns.Skip(fill.Number), t => t.Location == "ktt-e21");
        Assert.DoesNotContain(trace.Turns, t => t.Action == "rest" && t.Location == "ktt-supper-hall");
        Assert.Contains(trace.World.Objects, o => o.Id == "ktt-scullery-cup-a" && o.Room == "ktt-supper-hall" && o.Bound);

        await PassTo(game, 14);
        game = GameSession.Load(save);
        var returned = Assert.Single(game.GetView().Library[0].Reports.SelectMany(r => r.Returned), m => m.Id == "fighter");
        Assert.Equal(-1, returned.Health.Wounds);
        Assert.False(returned.Health.Mobile);
        Assert.Empty(Knowledge(game).Rescues);
    }

    [Theory]
    [InlineData("\"to\": \"ktt-dare-stair\"", "\"to\": \"missing-room\"")]
    [InlineData("\"id\": \"ktt-e02\"", "\"id\": \"ktt-e01\"")]
    [InlineData("\"stage\": \"ktt-search-seam\"", "\"stage\": \"absent-stage\"")]
    [InlineData("\"failure\": { \"effects\"", "\"failure\": { \"next\": \"ktt-search-seam\", \"effects\"")]
    public void RejectsInconsistentGraphsBeforeMakingASave(string original, string invalid)
    {
        string pack = Path.Combine(directory.FullName, "bad.json");
        string save = Path.Combine(directory.FullName, "game.json");
        File.WriteAllText(pack, File.ReadAllText(Fixture).Replace(original, invalid));
        Assert.Throws<InvalidDataException>(() => GameSession.NewWithContent(pack, save));
        Assert.False(File.Exists(save));
    }

    private static DungeonKnowledgeView Knowledge(GameSession game) =>
        game.GetView().Destinations.Single(d => d.Id == Destination).DungeonKnowledge!;

    // Short, staged collection trips need a party willing to leave with a small find.
    private static Dispatch CautiousGold(int tick, PartyDraft draft) => Send(tick, draft) with
        { Briefing = new(ExpeditionGoal.GetTheGold, Caution: ExpeditionCaution.Cautious) };

    private static Dispatch Send(int tick, PartyDraft draft) => new(tick, draft, Destination, ExpeditionOrder.Explore)
        { Briefing = new(ExpeditionGoal.GetTheGold) };

    private static async Task Hire(GameSession game, int tick, string[]? roster = null)
    {
        await Commit(game, new StartRecruitment(tick));
        foreach (string member in roster ?? Roster)
            Assert.Equal(TownOutcome.Hired, (await Commit(game, new Offer(tick, member, OfferTerms.Improved))).Outcome);
        await Commit(game, new FinishRecruitment(tick));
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
