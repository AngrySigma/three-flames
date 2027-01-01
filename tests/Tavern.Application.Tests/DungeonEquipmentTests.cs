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

public sealed class DungeonEquipmentTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("dungeon-equipment-");
    private const string Destination = "keep-them-at-table";
    private static readonly string[] Roster = ["fighter", "cleric", "archer", "specialist"];

    [Fact]
    public void PublishedActionsHaveAReviewAndUseKnownItems()
    {
        var review = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "encounter-equipment.md"));
        JsonNode Read(string name) => JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, name)))!;
        var catalogue = Read("vogelfrei.json")["items"]!.AsArray().Select(i => i!["id"]!.ToString()).ToHashSet();
        var sites = new[] { Read("content/dungeons/keep-them-at-table.json"), Read("content/dungeons/wiesen.json") };
        var contacts = sites.SelectMany(site => site["triggers"]!.AsArray().Concat(site["wandering"]!.AsArray()
                .SelectMany(table => table!["results"]!.AsArray())))
            .Concat(Read("thuins-old-quarry-wandering.json")["results"]!.AsArray())
            .Concat(Read("basin-road-encounters.json")["tables"]!.AsObject().SelectMany(table => table.Value!.AsArray()));
        foreach (var contact in contacts)
        {
            string key = contact!["id"]!.ToString();
            string line = Assert.Single(review.Split('\n'), l => l.StartsWith($"`{key}` |", StringComparison.Ordinal));
            foreach (var choice in (contact["choices"] ?? contact["responses"])?.AsArray() ?? new JsonArray())
                Assert.Contains(choice!["id"]!.ToString(), line);
        }
        foreach (var stage in sites.SelectMany(site => site["stages"]!.AsArray()))
        foreach (var option in stage!["options"]!.AsArray())
        {
            string key = stage["id"] + "/" + option!["id"];
            string line = Assert.Single(review.Split('\n'), l => l.StartsWith($"`{key}` |", StringComparison.Ordinal));
            foreach (var kits in new[] { option["requires"]?["equipment"], option["quick_with"] })
            foreach (var kit in kits?.AsArray() ?? new JsonArray())
            foreach (var need in kit!["all_of"]!.AsArray())
            foreach (var item in need!["any_of"]!.AsArray())
            {
                string kind = item!.ToString();
                Assert.True(catalogue.Contains(kind) || kind == "stuffed-coat", kind);
                Assert.Contains(kind, line);
            }
        }
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public async Task UsefulToolSavesATurnWithoutAddingAnotherTicket(bool packed, int turns)
    {
        var game = New("""
            {"id":"work","weight":3,"turns":1,"quick_with":[{"all_of":[{"any_of":["pole","rope"]}]}],
             "result":{"effects":[{"kind":"withdraw","id":"home"}]}}
            """, withFallback: false);
        await Start(game, new([.. Roster], packed ? ["lantern", "lamp-oil", "rope", "pole"] : ["lantern", "lamp-oil"]));
        var selection = game.GetDeveloperDecisions(3).First(d => d.Context == "DungeonStage:equipment-stage");
        Assert.Equal(3, Assert.Single(selection.Selection.EligibleActions).BaseWeight);
        Assert.Equal(turns, game.GetDeveloperDungeonDelve(3)!.Turns.Count(t => t.Action == "work"));
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public async Task CountsActualDistinctToolsAndKeepsAlternativesUnderOneWeight(int count, bool eligible)
    {
        var game = New("""
            {"id":"two-poles","weight":7,"turns":2,"requires_light":true,
             "requires":{"set":[],"clear":[],"equipment":[
               {"all_of":[{"any_of":["pole"],"count":2},{"any_of":["bow"]}]},
               {"all_of":[{"any_of":["pole","rope"]},{"any_of":["pole"]},{"any_of":["bow"]}]}
             ]},
             "result":{"effects":[{"kind":"report","id":"used-kit","value":"We used the kit."},{"kind":"withdraw","id":"home"}]}}
            """, count == 2 ? 63UL : 4UL);
        await Start(game, new PartyDraft([.. Roster], ["lantern", "lamp-oil"]) { SupplyQuantities = [new("pole", count)] });
        var decision = game.GetDeveloperDecisions(3).First(d => d.Context == "DungeonStage:equipment-stage");
        Assert.Equal(eligible, decision.Selection.EligibleActions.Any(a => a.Id == "two-poles"));
        if (eligible)
            Assert.Equal(7, Assert.Single(decision.Selection.EligibleActions, a => a.Id == "two-poles").BaseWeight);
        Assert.True(decision.Selection.IsValidReplay());
    }

    [Fact]
    public async Task OverlappingClausesUseDifferentItemsAndConsumeOnlyTheRequiredInstanceOnFailure()
    {
        var game = New("""
            {"id":"use-kit","weight":1,"turns":2,"requires_light":true,
             "requires":{"set":[],"clear":[],"equipment":[{"all_of":[
               {"any_of":["rope","pole"]},{"any_of":["rope"],"consume":true},{"any_of":["sword"]}
             ]}]},
             "check":{"kind":"tinkering","modifier":-6},
             "result":{"effects":[{"kind":"report","id":"success","value":"Unexpected success."},{"kind":"withdraw","id":"home"}]},
             "failure":{"effects":[{"kind":"report","id":"failed","value":"The attempt failed."},{"kind":"withdraw","id":"home"}]}}
            """, withFallback: false);
        await Start(game, new([.. Roster], ["lantern", "lamp-oil", "rope", "pole"]));
        game = GameSession.Load(PathFor("save.json"));
        var turns = game.GetDeveloperDungeonDelve(3)!.Turns.Where(t => t.Action == "use-kit").ToArray();
        Assert.Equal(2, turns.Length);
        Assert.All(turns, t => Assert.True(t.EncounterCheck && t.LightSource != null));
        var report = Assert.Single(Assert.Single(game.GetView().Library).Reports);
        Assert.Contains(report.Log, o => o.Subject == "failed");
        Assert.Single(report.Log, o => o.Action == "Used" && o.Subject == "rope");
        Assert.DoesNotContain(report.Returned.SelectMany(m => m.Supplies), id => id == "rope");
        Assert.Contains(report.Returned.SelectMany(m => m.Supplies), id => id == "pole");
    }

    [Theory]
    [InlineData("climb")]
    [InlineData("architecture")]
    [InlineData("tinkering")]
    public async Task SupportedChecksCostTurnsAndUseNormalSuccessOutcome(string skill)
    {
        var game = New($$$"""
            {"id":"test-skill","weight":1,"turns":1,
             "requires":{"set":[],"clear":[],"character_class":"Specialist"},
             "check":{"kind":"{{{skill}}}","modifier":6},
             "result":{"effects":[{"kind":"report","id":"passed","value":"We succeeded."},{"kind":"withdraw","id":"home"}]},
             "on_natural_six":{"effects":[{"kind":"report","id":"six","value":"We rolled six."},{"kind":"withdraw","id":"home"}]},
             "failure":{"effects":[{"kind":"report","id":"failed","value":"We failed."},{"kind":"withdraw","id":"home"}]}}
            """, withFallback: false);
        await Start(game, new([.. Roster], ["lantern", "lamp-oil"]));
        var report = Assert.Single(Assert.Single(game.GetView().Library).Reports);
        // Skill 6+ succeeds except on the second six; natural six is authored separately.
        Assert.Contains(report.Log, o => o.Subject is "passed" or "six");
        Assert.Single(game.GetDeveloperDungeonDelve(3)!.Turns, t => t.Action == "test-skill");
    }

    [Fact]
    public async Task NoLightMakesSightDependentMethodUnavailable()
    {
        var game = New("""
            {"id":"sight","weight":7,"turns":1,"requires_light":true,
             "result":{"effects":[{"kind":"withdraw","id":"home"}]}}
            """);
        await Start(game, new([.. Roster], []));
        var decision = game.GetDeveloperDecisions(3).First(d => d.Context == "DungeonStage:equipment-stage");
        Assert.Equal("fallback", Assert.Single(decision.Selection.EligibleActions).Id);
        Assert.Empty(game.GetDeveloperDungeonDelve(3)!.Turns);
    }

    [Theory]
    [InlineData(1, "fallback")]
    [InlineData(2, "ease-lock")]
    public async Task APrelitLanternAndTheLockConsumeDistinctFlasks(int flasks, string selected)
    {
        var game = New("""
            {"id":"ease-lock","weight":1,"turns":0,"requires_light":true,
             "requires":{"set":[],"clear":[],"equipment":[{"all_of":[{"any_of":["lamp-oil"],"consume":true}]}]},
             "result":{"effects":[{"kind":"withdraw","id":"home"}]}}
            """, withFallback: flasks == 1);
        await Start(game, new PartyDraft([.. Roster], ["lantern"]) { SupplyQuantities = [new("lamp-oil", flasks)] });
        game = GameSession.Load(PathFor("save.json"));
        var choice = game.GetDeveloperDecisions(3).First(d => d.Context == "DungeonStage:equipment-stage");
        Assert.Equal(selected, Assert.Single(choice.Selection.EligibleActions).Id);
        var report = Assert.Single(Assert.Single(game.GetView().Library).Reports);
        var lit = Assert.Single(report.Log, o => o.Action == "LitLantern");
        var used = report.Log.Where(o => o.Action == "Used" && o.Subject is { } id &&
            PlaytestEconomy.SupplyKind(id) == "lamp-oil").ToArray();
        if (flasks == 1) Assert.Empty(used);
        else Assert.NotEqual(lit.Subject, Assert.Single(used).Subject);
        Assert.DoesNotContain(game.GetView().Stock, item => item.SupplyId == "lamp-oil");
    }

    [Fact]
    public async Task InterruptionThatConsumesARequiredToolStopsThePendingAction()
    {
        var game = New("""
            {"id":"work","weight":1,"turns":6,"requires":{"set":[],"clear":[],"equipment":[
                {"all_of":[{"any_of":["rope"],"consume":true}]}]},
             "result":{"effects":[{"kind":"report","id":"finished","value":"We finished."},{"kind":"withdraw","id":"home"}]}}
            """, withFallback: false, wander: """
            {"id":"wander-remove","weight":1,"cue":{"id":"wander-remove-cue","text":"Trouble found our rope."},"stage":"wander-stage"}
            """);
        await Start(game, new([.. Roster], ["lantern", "lamp-oil", "rope"]));
        var report = Assert.Single(Assert.Single(game.GetView().Library).Reports);
        var delve = game.GetDeveloperDungeonDelve(3)!;
        Assert.Contains(report.Log, o => o.Subject == "rope" && o.Action == "Used");
        Assert.DoesNotContain(report.Log, o => o.Subject == "finished");
        Assert.InRange(delve.Turns.Count(t => t.Action == "work"), 1, 6);
        Assert.Single(report.Log, o => o.Subject == "rope" && o.Action == "Used");
    }

    [Fact]
    public async Task GearLeftAtSqueezeDoesNotCountUntilRetrieved()
    {
        var game = New("""
            {"id":"bow-or-pole","weight":7,"turns":1,"requires_light":true,
             "requires":{"set":[],"clear":[],"equipment":[
               {"all_of":[{"any_of":["bow"]}]},{"all_of":[{"any_of":["pole"]}]}
             ]},"result":{"effects":[{"kind":"withdraw","id":"home"}]}}
            """, afterSqueeze: true);
        await Start(game, new([.. Roster], ["lantern", "lamp-oil", "pole"]));
        var selection = game.GetDeveloperDecisions(3).First(d => d.Context == "DungeonStage:equipment-stage");
        Assert.Equal("fallback", Assert.Single(selection.Selection.EligibleActions).Id);
        var report = Assert.Single(Assert.Single(game.GetView().Library).Reports);
        Assert.Contains(report.Log, o => o.Subject == "bow" && o.DungeonText!.Contains("left"));
        Assert.Contains(report.Log, o => o.Subject == "pole" && o.DungeonText!.Contains("left"));
        Assert.Contains(report.Returned.SelectMany(m => m.Supplies), id => id == "pole");
    }

    [Fact]
    public async Task MarketItemConsumptionAndPersistentFlagSurviveSeparateVisitsAndReload()
    {
        var game = New("""
            {"id":"use-lard","weight":7,"turns":1,"requires":{"set":[],"clear":["opened"],
             "equipment":[{"all_of":[{"any_of":["lard"],"consume":true},{"any_of":["sword"]}]}]},
             "result":{"effects":[{"kind":"set-flag","id":"opened"},{"kind":"withdraw","id":"home"}]}}
            """, withFallback: false, market: true);
        await Hire(game);
        await Commit(game, new StartTownVisit(2, "market"));
        await Commit(game, new FinishTownVisit(2) { MarketPurchase = new("lard", 2) });
        string[] lard = game.GetView().MarketInventory.Where(i => i.ItemId == "lard").Select(i => i.Item.Id).ToArray();
        Assert.Equal(2, lard.Length);
        await DispatchAndReturn(game, new([.. Roster], ["lantern", "lamp-oil", .. lard]));
        game = GameSession.Load(PathFor("save.json"));
        var first = Assert.Single(Assert.Single(game.GetView().Library).Reports);
        string spent = Assert.Single(first.Log, o => o.Action == "Used" && lard.Contains(o.Subject)).Subject!;
        string remaining = Assert.Single(lard, id => id != spent);
        Assert.DoesNotContain(game.GetView().Stock, item => item.Id == spent);
        Assert.Contains(game.GetView().Stock, item => item.Id == remaining);
        Assert.Contains("opened", game.GetDeveloperDungeonDelve(4)!.World.Flags);
        await DispatchAndReturn(game, new([.. Roster], ["lantern", remaining]) { SupplyQuantities = [new("lamp-oil", 1)] });
        game = GameSession.Load(PathFor("save.json"));
        int departure = game.GetView().Library.Last().DepartureTick;
        Assert.DoesNotContain(game.GetDeveloperDecisions(departure), d => d.Context == "DungeonStage:equipment-stage");
        Assert.Contains("opened", game.GetDeveloperDungeonDelve(departure)!.World.Flags);
        Assert.Contains(game.GetView().Stock, item => item.Id == remaining);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RequiredLightIsCheckedAfterTheRestBeforeTheSixthTurn(bool additionalTorch)
    {
        var game = New("""
            {"id":"six-turns","weight":1,"turns":6,"requires_light":true,
             "result":{"effects":[{"kind":"report","id":"finished","value":"We finished."},{"kind":"withdraw","id":"home"}]}}
            """, withFallback: false);
        var draft = new PartyDraft([.. Roster], [])
            { SupplyQuantities = [new("torch", additionalTorch ? 2 : 1)] };
        await Start(game, draft);
        var delve = game.GetDeveloperDungeonDelve(3)!;
        Assert.Equal(additionalTorch ? 6 : 5, delve.Turns.Count(t => t.Action == "six-turns"));
        Assert.Equal(1, delve.Turns.Take(6).Count(t => t.Action == "rest"));
        var report = Assert.Single(Assert.Single(game.GetView().Library).Reports);
        Assert.Equal(additionalTorch, report.Log.Any(o => o.Subject == "finished"));
    }

    [Fact]
    public async Task VisitFlagsDoNotPreventTheSameMethodOnAnotherExpedition()
    {
        var game = New("""
            {"id":"visit-method","weight":1,"turns":1,
             "requires":{"set":[],"clear":["visit-open"],"equipment":[{"all_of":[{"any_of":["rope"]}]}]},
             "result":{"effects":[{"kind":"set-flag","id":"visit-open"},{"kind":"withdraw","id":"home"}]}}
            """, withFallback: false);
        await Start(game, new([.. Roster], ["lantern", "lamp-oil", "rope"]));
        game = GameSession.Load(PathFor("save.json"));
        Assert.Empty(game.GetDeveloperDungeonDelve(3)!.World.Flags);
        await DispatchAndReturn(game, new([.. Roster], ["lantern", "rope"]) { SupplyQuantities = [new("lamp-oil", 1)] });
        game = GameSession.Load(PathFor("save.json"));
        int departure = game.GetView().Library.Last().DepartureTick;
        Assert.Contains(game.GetDeveloperDecisions(departure), d => d.Context == "DungeonStage:equipment-stage");
        Assert.Empty(game.GetDeveloperDungeonDelve(departure)!.World.Flags);
    }

    [Theory]
    [InlineData("""{"set":[],"clear":[],"equipment":[]}""")]
    [InlineData("""{"set":[],"clear":[],"item":"rope","equipment":[{"all_of":[{"any_of":["rope"]}]}]}""")]
    [InlineData("""{"set":[],"clear":[],"equipment":[{"all_of":[{"any_of":["rope"],"count":0}]}]}""")]
    [InlineData("""{"set":[],"clear":[],"equipment":[{"all_of":[{"any_of":[]}]}]}""")]
    public void InvalidEquipmentRequirementsAreRejectedAtContentLoad(string requirement)
    {
        Assert.Throws<InvalidDataException>(() => New($$$"""
            {"id":"invalid","weight":1,"turns":1,"requires":{{{requirement}}},
             "result":{"effects":[{"kind":"withdraw","id":"home"}]}}
            """));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HighestActualClimbSkillAttemptsOnce(bool trainedMember)
    {
        var game = New("""
            {"id":"climb","weight":1,"turns":1,"check":{"kind":"climb"},
             "result":{"effects":[{"kind":"report","id":"climbed","value":"We climbed."},{"kind":"withdraw","id":"home"}]},
             "failure":{"effects":[{"kind":"report","id":"failed-climb","value":"We failed."},{"kind":"withdraw","id":"home"}]}}
            """, withFallback: false);
        await Hire(game);
        Assert.Equal(1, game.GetView().Roster.Single(a => a.Person.Id == "specialist").Person.SkillIncreases[SpecialistSkill.Climb]);
        string[] party = trainedMember ? Roster : Roster.Where(id => id != "specialist").ToArray();
        game = await DispatchAtPrivateState(game, new([.. party], ["lantern", "lamp-oil"]), 1);
        var report = Assert.Single(Assert.Single(game.GetView().Library).Reports);
        // Stream 1 rolls the one-option weighted draw, then rolls 2 on d6.
        Assert.Contains(report.Log, o => o.Subject == (trainedMember ? "climbed" : "failed-climb"));
    }

    [Fact]
    public async Task StaleApproachMethodDoesNotFinishItsPendingCrossing()
    {
        var game = New("""
            {"id":"work","weight":1,"turns":6,"requires":{"set":[],"clear":[],"equipment":[
                {"all_of":[{"any_of":["rope"],"consume":true}]}]},
             "result":{"effects":[{"kind":"report","id":"finished","value":"We finished."}]}}
            """, withFallback: false, wander: """
            {"id":"wander-remove","weight":1,"cue":{"id":"wander-remove-cue","text":"Trouble found our rope."},"stage":"wander-stage"}
            """, onApproach: true);
        await Hire(game);
        game = await DispatchAtPrivateState(game, new([.. Roster], ["lantern", "lamp-oil", "rope"]), 1);
        var delve = game.GetDeveloperDungeonDelve(3)!;
        Assert.Single(delve.Turns, t => t.Action == "work");
        Assert.DoesNotContain(delve.Turns, t => t.Action == "move" && t.Location == "ktt-e01");
        var report = Assert.Single(Assert.Single(game.GetView().Library).Reports);
        Assert.Single(report.Log, o => o.Action == "Used" && o.Subject == "rope");
        Assert.DoesNotContain(report.Log, o => o.Subject == "finished");
    }

    private async Task<GameSession> DispatchAtPrivateState(GameSession game, PartyDraft draft, ulong state)
    {
        await Commit(game, new StartExpeditionPreparation(2));
        await Commit(game, new Dispatch(2, draft, Destination, ExpeditionOrder.Explore));
        await Commit(game, new Pass(3));
        string path = PathFor("save.json");
        var snapshot = JsonNode.Parse(File.ReadAllText(path))!;
        snapshot["state"]!["expeditions"]![0]!["random_state"] = state;
        File.WriteAllText(path, snapshot.ToJsonString());
        game = GameSession.Load(path);
        await Commit(game, new Pass(4));
        await Commit(game, new Pass(5));
        return GameSession.Load(path);
    }

    [Fact]
    public async Task LightForecastIncludesTheTimeOfALocalEquipmentOption()
    {
        var game = New("""
            {"id":"long-action","weight":7,"turns":4,"requires_light":true,
             "requires":{"set":[],"clear":[],"equipment":[{"all_of":[{"any_of":["rope"]}]}]},
             "result":{"effects":[{"kind":"withdraw","id":"home"}]}}
            """, optionalAfterEntrance: true);
        await Start(game, new([.. Roster], ["lantern", "lamp-oil", "rope"]));
        var forecast = game.GetDeveloperDecisions(3).First(d => d.DungeonLight?.Advance
            .Any(p => p.Choice == "action:equipment-trigger") == true).DungeonLight!;
        var plan = Assert.Single(forecast.Advance, p => p.Choice == "action:equipment-trigger");
        Assert.True(plan.Current >= forecast.ReturnNow + 4);
    }

    private string PathFor(string name) => Path.Combine(directory.FullName, name);

    private GameSession New(string option, ulong seed = 63, bool withFallback = true, string? wander = null, bool afterSqueeze = false, bool market = false, bool onApproach = false, bool optionalAfterEntrance = false)
    {
        var fixture = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "pointcrawl-shallow.json")))!;
        foreach (string field in new[] { "pickups", "flags", "triggers", "stages", "wandering" }) fixture[field] = new JsonArray();
        foreach (var room in fixture["rooms"]!.AsArray()) room!.AsObject().Remove("wandering");
        fixture["triggers"]!.AsArray().Add(JsonNode.Parse("""
            {"id":"equipment-trigger","location":"ktt-mouth","activation":"entry","requires_light":false,
             "cue":{"id":"equipment-trigger-cue","text":"Something at the entrance."},"stage":"equipment-stage"}
            """));
        fixture["flags"]!.AsArray().Add("opened");
        fixture["visit_flags"] = new JsonArray("visit-open");
        if (optionalAfterEntrance)
        {
            fixture["triggers"]![0]!["activation"] = "optional";
            fixture["triggers"]![0]!["location"] = "ktt-dare-stair";
        }
        if (onApproach)
        {
            fixture["triggers"]![0]!["activation"] = "approach";
            fixture["triggers"]![0]!["location"] = "ktt-e01";
        }
        if (afterSqueeze)
        {
            fixture["triggers"]![0]!["location"] = "ktt-dare-stair";
            fixture["edges"]![0]!["access"] = "empty-pack";
        }
        var options = new JsonArray(JsonNode.Parse(option));
        if (withFallback)
            options.Add(JsonNode.Parse("""
                {"id":"fallback","weight":1,"turns":0,"result":{"effects":[{"kind":"withdraw","id":"home"}]}}
                """));
        fixture["stages"]!.AsArray().Add(new JsonObject { ["id"] = "equipment-stage", ["options"] = options });
        if (wander != null)
        {
            fixture["rooms"]![0]!["wandering"] = "shallow";
            fixture["wandering"]!.AsArray().Add(new JsonObject { ["id"] = "shallow", ["results"] = new JsonArray(JsonNode.Parse(wander)) });
            fixture["stages"]!.AsArray().Add(JsonNode.Parse("""
                {"id":"wander-stage","options":[{"id":"lose-rope","weight":1,"turns":0,
                 "requires":{"set":[],"clear":[],"item":"rope"},
                 "result":{"effects":[{"kind":"consume-supply","id":"rope"}]}}]}
                """));
        }
        File.WriteAllText(PathFor("pack.json"), fixture.ToJsonString());
        return GameSession.NewWithContent(PathFor("pack.json"), PathFor("save.json"), seed,
            marketCataloguePath: market ? Path.Combine(AppContext.BaseDirectory, "vogelfrei.json") : null,
            fundedMarket: market);
    }

    private static async Task Start(GameSession game, PartyDraft draft)
    {
        await Hire(game);
        await DispatchAndReturn(game, draft);
    }

    private static async Task Hire(GameSession game)
    {
        await Commit(game, new GatherRumours(0));
        await Commit(game, new StartRecruitment(1));
        foreach (string member in Roster)
            Assert.Equal(TownOutcome.Hired, (await Commit(game, new Offer(1, member, OfferTerms.Improved))).Outcome);
        await Commit(game, new FinishRecruitment(1));
    }

    private static async Task DispatchAndReturn(GameSession game, PartyDraft draft)
    {
        int tick = game.GetView().Time.Tick;
        await Commit(game, new StartExpeditionPreparation(tick));
        await Commit(game, new Dispatch(tick, draft, Destination, ExpeditionOrder.Explore));
        while (game.GetView().Time.Tick < tick + 4) await Commit(game, new Pass(game.GetView().Time.Tick));
    }

    private static async Task<CommandResult> Commit(GameSession game, TownCommand command)
    {
        var result = await game.CommitAsync(command);
        Assert.True(result.Committed, result.Error);
        return result;
    }

    public void Dispose() => directory.Delete(true);
}
