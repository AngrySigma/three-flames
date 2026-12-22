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

public sealed class ExpeditionSessionTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("three-flames-expedition-");
    public void Dispose() => directory.Delete(true);

    private async Task<GameSession> Depart(ulong seed, string[]? party = null)
    {
        party ??= ["fighter", "archer"];
        var g = GameSession.New(Path.Combine(directory.FullName, "live.json"), seed);
        Assert.Equal(TownOutcome.SearchStarted, (await g.CommitAsync(new StartRecruitment(0))).Outcome);
        foreach (var member in party)
            Assert.Equal(TownOutcome.Hired, (await g.CommitAsync(new Offer(0, member, OfferTerms.Improved))).Outcome);
        await g.CommitAsync(new FinishRecruitment(0));
        var draft = new PartyDraft([.. party], ["rope", "torch", "rations"]);
        var dispatch = new Dispatch(1, draft);
        Assert.Null(g.Validate(dispatch));
        var result = await g.CommitAsync(dispatch);
        Assert.Equal(TownOutcome.Dispatched, result.Outcome);
        Assert.All(result.View.Roster, m => Assert.Equal(Whereabouts.Away, m.Status));
        Assert.False((await g.CommitAsync(dispatch with { ExpectedTick = 2 })).Committed);
        Assert.Null(g.PreviewParty(draft).Party);
        Assert.Empty(result.View.Library.Single().Reports);
        Assert.DoesNotContain(result.View.Stock, s => s.Id == "rope");
        return g;
    }

    private static async Task PassTo(GameSession g, int end)
    {
        while (g.GetView().Time.Tick < end)
            Assert.Equal(TownOutcome.Passed, (await g.CommitAsync(new Pass(g.GetView().Time.Tick))).Outcome);
    }

    [Fact]
    public async Task SurfaceCheckpointReplaysTheSevenWatchReturn()
    {
        var live = await Depart(121);
        await PassTo(live, 5);
        Assert.Empty(live.GetView().Library.Single().Reports);
        Assert.Empty(live.GetView().KnownLocations);
        Assert.All(live.GetView().Roster, m => Assert.Null(m.Condition));

        var copy = Path.Combine(directory.FullName, "surface.json");
        await live.SaveCopyAsync(copy);
        var replay = GameSession.Load(copy);
        foreach (var g in new[] { live, replay })
        {
            await PassTo(g, 7);
            Assert.Empty(g.GetView().Library.Single().Reports);
            await PassTo(g, 8);
            var view = g.GetView();
            var entry = Assert.Single(view.Library);
            Assert.Equal(2, entry.DepartureTick);
            var report = Assert.Single(entry.Reports);
            Assert.Equal(8, report.ReturnTick);
            Assert.Equal(2, report.Returned.Length);
            Assert.Empty(report.Missing);
            Assert.False(report.SideReport);
            Assert.Contains(report.Log, o => o.Tick == 5 && o.Action == "WolfBite" && o.Value == -1);
            Assert.Contains(report.Log, o => o.Tick == 5 && o.Action == "PickedUpCasualty" && o.Actor == "archer" && o.Subject == "fighter");
            Assert.Contains(report.Log, o => o.Tick == 5 && o.Action == "DungeonChaseEnded" && o.Location == "quarry-entrance");
            Assert.Contains(report.Log, o => o.Tick == 6 && o.Action == "RegainedMobility" && o.Actor == "fighter");
            Assert.Equal(new[] { 3, 4 }, report.Log.Where(o => o.Action == "TravelOut").Select(o => o.Tick));
            Assert.Equal(new[] { 7, 8 }, report.Log.Where(o => o.Action == "TravelHome").Select(o => o.Tick));
            var fighter = Assert.Single(view.Roster, m => m.Person.Id == "fighter");
            Assert.Equal(-1, fighter.Condition!.Wounds);
            Assert.True(fighter.Condition.Mobile && fighter.Condition.NeedsTreatment);
            Assert.Contains(view.Stock, s => s.Id == "rope");
            Assert.DoesNotContain(view.Stock, s => s.Id is "torch" or "rations");
        }
        Assert.Equal(JsonSerializer.Serialize(live.GetView()), JsonSerializer.Serialize(replay.GetView()));
        Assert.Equal(File.ReadAllText(Path.Combine(directory.FullName, "live.json")), File.ReadAllText(copy));
    }

    [Fact]
    public async Task MissingFighterBringsASeparateDatedAccountToTheSameEntry()
    {
        var g = await Depart(586);
        await PassTo(g, 7);
        var view = g.GetView();
        var main = Assert.Single(Assert.Single(view.Library).Reports);
        Assert.Equal(7, main.ReturnTick);
        Assert.Equal("archer", Assert.Single(main.Returned).Id);
        Assert.Equal("fighter", Assert.Single(main.Missing));
        Assert.Contains(main.Log, o => o.Action == "FledAtRoundStart" && o.Actor == "fighter");
        var trace = g.GetDeveloperDecisions(2);
        var decisions = trace.Where(d => d.Retreat != null).ToArray();
        Assert.Equal(new[] { "Hold", "Retreat" }, decisions.Select(d => d.Selection.Action));
        Assert.All(decisions, d =>
        {
            Assert.True(d.Retreat!.CompanionFled);
            Assert.Equal(new FighterStrength("archer", 2, false), Assert.Single(d.Retreat.Fighters));
            Assert.Equal(4, d.Selection.EligibleActions.Single(a => a.Id == "Retreat").AdjustedWeight);
        });
        Assert.Contains(main.Log.SkipWhile(o => o.Action != "FledAtRoundStart"),
            o => o.Action == "WolfBite" && o.Actor == "archer");
        Assert.Contains(main.Log, o => o.Action == "CoordinatedBreakaway");
        Assert.Contains(main.Log, o => o is { Action: "DungeonChaseEnded", Location: "quarry-entrance" });
        var escape = Assert.Single(trace, d => d.Context == "EscapeRoute");
        Assert.Equal(("fighter", "Gallery"), (escape.Actor, escape.Selection.Action));
        Assert.Equal(new long[] { 1, 1 }, escape.Selection.EligibleActions.Select(a => a.AdjustedWeight));
        Assert.DoesNotContain("old-kiln", JsonSerializer.Serialize(view));
        Assert.Equal(Whereabouts.ReportedMissing, view.Roster.Single(m => m.Person.Id == "fighter").Status);
        string copy = Path.Combine(directory.FullName, "missing.json");
        await g.SaveCopyAsync(copy);
        g = GameSession.Load(copy);

        await PassTo(g, 8);
        Assert.DoesNotContain("old-kiln", JsonSerializer.Serialize(g.GetView()));
        // Start another expedition as the independent witness reaches town:
        // the earlier worker must preserve the new dispatch and correct stock.
        var second = await g.CommitAsync(new Dispatch(8, new PartyDraft(["archer"], [])));
        Assert.True(second.Committed);
        var notice = Assert.Single(second.Arrivals);
        Assert.True(notice.SideReport);
        Assert.Equal(9, notice.ReturnedAt.Tick);
        Assert.Equal("fighter", Assert.Single(notice.MemberIds));
        view = second.View;
        Assert.Equal(2, view.Library.Length);
        var reports = view.Library[0].Reports;
        Assert.Equal(2, reports.Length);
        Assert.Equal(JsonSerializer.Serialize(main), JsonSerializer.Serialize(reports[0]));
        Assert.True(reports[1].SideReport);
        Assert.Equal(9, reports[1].ReturnTick);
        Assert.Empty(reports[1].Missing);
        Assert.Contains(reports[1].Log, o => o.Action == "FledAtRoundStart");
        Assert.Contains(reports[1].Log, o => o is { Action: "DungeonChaseEnded", Location: "spillway" });
        Assert.DoesNotContain(reports[1].Log, o => o.Action == "CoordinatedBreakaway");
        Assert.Contains("old-kiln", view.KnownLocations);
        Assert.Empty(view.Library[1].Reports);
    }

    [Theory]
    [InlineData(17, "quarry-combat-1")]
    [InlineData(18, "quarry-withdrawal-1")]
    public async Task UneventfulRoundPromptsAnotherDrawAndSelectedFlightPrecedesActions(int version, string rules)
    {
        var live = await Depart(68);
        await PassTo(live, 4);
        string copy = Path.Combine(directory.FullName, "before-combat.json");
        await live.SaveCopyAsync(copy);
        var old = JsonNode.Parse(File.ReadAllText(copy))!;
        old["save_version"] = version;
        old["rules_version"] = rules;
        old["state"]!["expeditions"]![0]!.AsObject().Remove("pursuit");
        File.WriteAllText(copy, old.ToJsonString());

        foreach (var game in new[] { live, GameSession.Load(copy) })
        {
            await PassTo(game, 7);
            var decisions = game.GetDeveloperDecisions(2);
            var combat = decisions.Where(d => d.Retreat != null).ToArray();
            Assert.Equal(new[] { (1, "Hold"), (2, "Retreat") }, combat.Select(d => (d.Retreat!.Round, d.Selection.Action)));
            Assert.All(combat, d =>
            {
                Assert.Equal(4, d.Retreat!.PartyHitDice);
                Assert.Equal(new long[] { 1, 9 }, d.Selection.EligibleActions.Select(a => a.AdjustedWeight));
                Assert.True(d.Selection.IsValidReplay());
            });
            Assert.DoesNotContain(decisions, d => d.Context == "EscapeRoute");
            var report = game.GetView().Library.Single().Reports.Single();
            Assert.Equal(new[] { "BiteAvoided", "HeldGround", "CoordinatedBreakaway", "RunningPace",
                    "CrossedEntrance", "DungeonChaseEnded" },
                report.Log.Where(o => o.Tick == 5).SkipWhile(o => o.Action != "BiteAvoided").Select(o => o.Action));
        }
        Assert.Equal(File.ReadAllBytes(Path.Combine(directory.FullName, "live.json")), File.ReadAllBytes(copy));
        var tampered = JsonNode.Parse(File.ReadAllText(copy))!;
        tampered["state"]!["expeditions"]![0]!["decisions"]![0]!["retreat"]!["round"] = 0;
        File.WriteAllText(copy, tampered.ToJsonString());
        Assert.Throws<InvalidDataException>(() => GameSession.Load(copy));
    }

    [Fact]
    public async Task LastOpponentFallingEndsTheFightWithoutAnotherChoice()
    {
        var game = await Depart(2);
        await PassTo(game, 7);
        var report = game.GetView().Library.Single().Reports.Single();
        Assert.Contains(report.Log, o => o.Action == "WolfSlain" && o.Actor == "fighter");
        Assert.Contains(report.Log, o => o.Action == "RecoveredHoard");
        Assert.Equal(25, report.Settlement.Awards.Sum(a => a.CombatXp));
        var combat = Assert.Single(game.GetDeveloperDecisions(2), d => d.Retreat != null);
        Assert.Equal((1, "Hold"), (combat.Retreat!.Round, combat.Selection.Action));
    }

    [Theory]
    [InlineData(4, 6, 2, false, 1, 3)]
    [InlineData(0, 7, 2, false, 1, 3)]
    [InlineData(0, 6, 1, false, 2, 4)]
    [InlineData(0, 6, 1, true, 2, 6)]
    public async Task WoundsAndExhaustionGiveOneContributionPerFighter(int stamina, int wounds, int effectiveHd,
        bool archerExhausted, int baseWeight, int retreatWeight)
    {
        var game = await Depart(68);
        await PassTo(game, 4);
        string path = Path.Combine(directory.FullName, "live.json");
        var save = JsonNode.Parse(File.ReadAllText(path))!;
        var members = save["state"]!["expeditions"]![0]!["main"]!["members"]!.AsArray();
        var fighter = members[0]!["health"]!;
        fighter["max_stamina"] = 5;
        fighter["stamina"] = stamina;
        fighter["wounds"] = wounds;
        if (archerExhausted)
        {
            members[1]!["health"]!["max_stamina"] = 5;
            members[1]!["health"]!["stamina"] = 0;
        }
        File.WriteAllText(path, save.ToJsonString());

        game = GameSession.Load(path);
        await PassTo(game, 5);
        var opening = game.GetDeveloperDecisions(2).First(d => d.Retreat != null);
        Assert.Equal(effectiveHd + 2, opening.Retreat!.PartyHitDice);
        var retreat = opening.Selection.EligibleActions.Single(a => a.Id == "Retreat");
        Assert.Equal(baseWeight, retreat.BaseWeight);
        Assert.Equal(retreatWeight, retreat.AdjustedWeight);
        Assert.Equal(archerExhausted ? new[] { "fighter", "archer" } : ["fighter"],
            retreat.Contributions.Select(c => c.Source));
    }

    [Theory]
    [InlineData(4, 1, 9)]
    [InlineData(2, 3, 6)]
    [InlineData(1, 6, 3)]
    public void TheWolfMatchupUsesTheThreeReferenceOdds(int partyHd, int retreat, int hold)
    {
        var fighters = partyHd == 4 ? new[] { new FighterStrength("fighter", 2, false), new("archer", 2, false) }
            : [new FighterStrength("fighter", partyHd, false)];
        var assessment = new RetreatAssessment(1, 2, [.. fighters], false);
        Assert.Equal(new[] { retreat, hold }, assessment.Actions().Select(a => a.BaseWeight));
    }

    [Fact]
    public async Task LaterPanicFlightCanTakeAnotherPassageAndBringItsOwnReport()
    {
        var game = await Depart(4562, ["fighter", "cleric", "archer"]);
        await PassTo(game, 5);
        Assert.Empty(game.GetView().Library.Single().Reports);
        string copy = Path.Combine(directory.FullName, "after-combat.json");
        await game.SaveCopyAsync(copy);
        foreach (var branch in new[] { game, GameSession.Load(copy) })
        {
            var routes = branch.GetDeveloperDecisions(2).Where(d => d.Context == "EscapeRoute").ToArray();
            Assert.Equal(new (string? Actor, string Action)[] { ("fighter", "Gallery"), ("cleric", "Entrance") },
                routes.Select(d => (d.Actor, d.Selection.Action)));

            await PassTo(branch, 9);
            var reports = branch.GetView().Library.Single().Reports;
            Assert.Equal(new[] { (7, false, "archer"), (7, true, "cleric"), (9, true, "fighter") },
                reports.Select(r => (r.ReturnTick, r.SideReport, Assert.Single(r.Returned).Id)));
            Assert.Contains(reports[1].Log, o => o is { Action: "DungeonChaseEnded", Location: "quarry-entrance" });
            Assert.Contains(reports[2].Log, o => o is { Action: "DungeonChaseEnded", Location: "spillway" });
        }
        Assert.Equal(File.ReadAllBytes(Path.Combine(directory.FullName, "live.json")), File.ReadAllBytes(copy));
    }

    [Fact]
    public async Task ExpiredApplicantsCannotBargainInTheNextSearch()
    {
        var g = GameSession.New(seed: 1555);
        await g.CommitAsync(new StartRecruitment(0));
        await g.CommitAsync(new Offer(0, "fighter", OfferTerms.Standard));
        await g.CommitAsync(new FinishRecruitment(0));
        await g.CommitAsync(new StartRecruitment(1));
        Assert.False((await g.CommitAsync(new Offer(1, "fighter", OfferTerms.Improved))).Committed);
        Assert.Contains(g.GetView().Applicants, a => a.Person.Id == "fighter@2");
        Assert.True((await g.CommitAsync(new Offer(1, "fighter@2", OfferTerms.Improved))).Committed);
        await g.CommitAsync(new FinishRecruitment(1));
        Assert.Equal(2, g.GetView().Time.Tick);
    }

    [Fact]
    public async Task ExistingTownSavePreservesHiresAndTheClock()
    {
        string path = Path.Combine(directory.FullName, "legacy.json");
        File.WriteAllText(path, """
            {"save_version":1,"rules_version":"town-1","content_version":"town-fixtures-1",
             "state":{"tick":3,"campaign_seed":1555,"town_random":13064056694810537617,
                      "negotiations":{"fighter":{"acceptance_roll":10,"morale_roll":13,"terms":1}}}}
            """);
        var g = GameSession.Load(path);
        Assert.Equal("fighter", Assert.Single(g.GetView().Roster).Person.Id);
        Assert.True((await g.CommitAsync(new StartRecruitment(3))).Committed);
        Assert.DoesNotContain(g.GetView().Applicants, a => a.Person.Id == "fighter");
        Assert.True((await g.CommitAsync(new Offer(3, "archer", OfferTerms.Standard))).Committed);
        await g.CommitAsync(new FinishRecruitment(3));
        Assert.Equal(2, GameSession.Load(path).GetView().Roster.Length);
    }
}
