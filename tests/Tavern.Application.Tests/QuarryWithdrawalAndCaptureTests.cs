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

public sealed class QuarryWithdrawalAndCaptureTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("quarry-withdrawal-");
    private string Save => Path.Combine(directory.FullName, "town.json");
    private string Copy => Path.Combine(directory.FullName, "replay.json");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CoverDeterminesWhichGroupIsChasedAndPreservesTheLead(bool coverFails)
    {
        var game = GameSession.New(Save, seed: 1272, quarryWithdrawal: new(coverFails));
        await Hire(game, "fighter", "cleric", "archer");
        await Commit(game, new Dispatch(1, new PartyDraft(["fighter", "cleric", "archer"], ["torch"])));
        await PassTo(game, 4);
        await game.SaveCopyAsync(Copy);
        foreach (var branch in new[] { game, GameSession.Load(Copy) })
        {
            await PassTo(branch, 5);
            var steps = branch.GetDeveloperPursuit(2);
            Assert.Empty(branch.GetView().Library.Single().Reports);
            Assert.Equal(new PursuitStep(5, 1, "archer", 120, 6, 0, null, 90), steps[0]);
            Assert.Equal(18, steps[0].LeadAfter);
            if (coverFails)
            {
                Assert.Equal(2, steps.Length);
                Assert.Equal(new PursuitStep(5, 2, "archer", 120, 1, 18, 17, 90), steps[1]);
                Assert.Equal(5, steps[1].LeadAfter);
            }
            else
            {
                Assert.Equal(3, steps.Length);
                Assert.Equal(new PursuitStep(5, 2, "archer", 120, 1, 18, null, 90), steps[1]);
                Assert.Equal(31, steps[1].LeadAfter);
                Assert.Equal(new PursuitStep(5, 3, "fighter", 90, 17, 0, 12, 90), steps[2]);
            }

            await PassTo(branch, 7);
            var runners = Assert.Single(branch.GetView().Library.Single().Reports);
            Assert.Equal("archer", Assert.Single(runners.Returned).Id);
            Assert.Contains(runners.Log, o => o.Action == "WithdrewUnderCover");
            Assert.Contains(runners.Log, o => o.Action == (coverFails ? "CoverFailed" : "RunnersCleared"));
            Assert.Equal(coverFails, runners.Log.Any(o => o.Action == "DungeonChaseEnded"));
            Assert.DoesNotContain(runners.Log, o => o.Action is "HeldRearGuard" or "RearGuardBreakaway");

            await PassTo(branch, 9);
            var guard = branch.GetView().Library.Single().Reports.Single(r => r.SideReport);
            Assert.Equal(new[] { "fighter", "cleric" }, guard.Returned.Select(m => m.Id));
            Assert.Contains(guard.Log, o => o.Action == "HeldRearGuard");
            Assert.Contains(guard.Log, o => o.Action == (coverFails ? "CoverFailed" : "RearGuardBreakaway"));
            Assert.Equal(!coverFails, guard.Log.Any(o => o.Action == "DungeonChaseEnded"));
            Assert.DoesNotContain(guard.Log, o => o.Action is "RunnersCleared" or "WithdrewUnderCover");
        }
        Assert.Equal(File.ReadAllBytes(Save), File.ReadAllBytes(Copy));
    }

    [Theory]
    [InlineData("Lay down arms")]
    [InlineData("Hand over your weapons")]
    public async Task TheSameEnemySetsTheSurrenderWeightIndependentlyOfItsDemands(string terms)
    {
        var game = await AtCapture(terms);
        var decision = Assert.Single(game.GetDeveloperDecisions(2));
        Assert.Equal("CaptorResponse", decision.Context);
        Assert.Equal("Surrender", decision.Selection.Action);
        var surrender = Assert.Single(decision.Selection.EligibleActions, a => a.Id == "Surrender");
        Assert.Equal(6, surrender.BaseWeight);
        Assert.Empty(surrender.Contributions);
        Assert.Empty(game.GetView().Library.Single().Reports);
        await PassTo(game, 7);
        await Commit(game, new SearchExpedition(7, 2, new PartyDraft(["archer"], [])));
        await PassTo(game, 13);
        Assert.Contains(game.GetView().Library[0].Reports.Single().Log, o => o.Action == "SurrenderTerms" && o.Subject == terms);
    }

    [Theory]
    [InlineData(7, true)]
    [InlineData(8, false)]
    [InlineData(13, false)]
    [InlineData(29, false)]
    public async Task SearchReturnsSeparateAccountsAndOnlyRecoversCaptivesBeforeTheDeadline(int start, bool rescue)
    {
        var game = await AtCapture();
        Assert.Empty(game.GetView().SearchableDepartures);
        var rejected = await game.CommitAsync(new SearchExpedition(5, 2, new PartyDraft(["archer"], [])));
        Assert.False(rejected.Committed);
        Assert.Equal(5, rejected.View.Time.Tick);
        await PassTo(game, 7);
        Assert.Equal(2, Assert.Single(game.GetView().SearchableDepartures));
        Assert.False((await game.CommitAsync(new SearchExpedition(7, 2, new PartyDraft(["fighter"], [])))).Committed);
        Assert.False((await game.CommitAsync(new SearchExpedition(7, 3, new PartyDraft(["archer"], [])))).Committed);
        await game.SaveCopyAsync(Copy);
        foreach (var branch in new[] { game, GameSession.Load(Copy) })
        {
            await PassTo(branch, start);
            Assert.Equal(2, Assert.Single(branch.GetView().SearchableDepartures));
            Assert.Equal(TownOutcome.Dispatched,
                (await Commit(branch, new SearchExpedition(start, 2, new PartyDraft(["archer"], [])))).Outcome);
            await PassTo(branch, start + 3);
            var siteVisit = await Commit(branch, new Pass(start + 3));
            Assert.Empty(siteVisit.Arrivals);
            Assert.Equal(start == 29 ? Whereabouts.Disappeared : Whereabouts.Away,
                siteVisit.View.Roster.Single(h => h.Person.Id == "fighter").Status);
            Assert.All(siteVisit.View.Library, e => Assert.Empty(e.Reports));
            Assert.DoesNotContain(QuarrySurrender.Site, siteVisit.View.KnownLocations);

            await PassTo(branch, start + 5);
            var arrival = await Commit(branch, new Pass(start + 5));
            var original = Assert.Single(arrival.View.Library[0].Reports);
            var search = Assert.Single(arrival.View.Library[1].Reports);
            Assert.Equal(start + 6, original.ReturnTick);
            Assert.Equal(original.ReturnTick, search.ReturnTick);
            Assert.Equal("archer", Assert.Single(search.Returned).Id);
            Assert.Contains(original.Log, o => o.Action == "Captured" && o.Tick == 5 && o.Actor == "fighter");
            Assert.Contains(search.Log, o => o.Action == "SearchedHoldingRoom" && o.Tick == start + 4);
            Assert.DoesNotContain(search.Log, o => o.Action is "Surrendered" or "Captured" or "Rescued");
            Assert.DoesNotContain(original.Log, o => o.Action is "FreedCaptive" or "SearchedHoldingRoom" or "Died");
            Assert.All(search.Settlement.Awards, award => Assert.Equal((0, 0), (award.CombatXp, award.TreasureXp)));
            if (rescue)
            {
                Assert.Contains(original.Log, o => o.Action == "Rescued" && o.Subject == "archer");
                Assert.Contains(search.Log, o => o.Action == "FreedCaptive" && o.Subject == "fighter");
                Assert.Equal("fighter", Assert.Single(original.Returned).Id);
                Assert.Null(original.JournalDelivery);
                Assert.Empty(arrival.View.SearchableDepartures);
                Assert.Equal(new[] { 2, start + 1 }, arrival.Arrivals.Select(a => a.DepartureTick));
            }
            else
            {
                Assert.Equal(new JournalDelivery(start + 1, "archer", "fighter"), original.JournalDelivery);
                Assert.Empty(original.Returned);
                Assert.Empty(original.Settlement.Awards);
                Assert.Equal("Captured", original.Log[^1].Action);
                Assert.Contains(search.Log, o => o.Action == "FoundHoldingRoomEmpty");
                Assert.Contains(search.Log, o => o.Action == "RecoveredJournal" && o.Value == 2);
                Assert.DoesNotContain(search.Log, o => o.Action == "FreedCaptive");
                Assert.Equal(start + 1, Assert.Single(arrival.Arrivals).DepartureTick);
                Assert.Single(arrival.View.CommonProperty, i => i.Kind == LootKind.Journal);
                var journal = JournalProse.Render(arrival.View, new(2, 0))!;
                Assert.Equal((JournalAccountKind.Recovered, start + 6), (journal.Kind, journal.Arrival.Tick));
                Assert.Equal(start + 1, journal.Recovery!.FinderDeparture.Tick);
                var lastWatch = journal.Days[^1].Watches[^1];
                Assert.Equal(5, lastWatch.Time.Tick);
                Assert.Contains("Lay down arms", string.Join(" ", lastWatch.Lines));
                Assert.Contains("captive", lastWatch.Lines[^1]);
                Assert.DoesNotContain(lastWatch.Lines, line => line.Contains("picked up the journal"));
            }
        }
        Assert.Equal(File.ReadAllBytes(Save), File.ReadAllBytes(Copy));
        Assert.Equal(2, GameSession.Load(Copy).GetView().Library.Length);
    }

    [Fact]
    public async Task RescueWarnsBeforeInterruptingStudyWithoutRevealingCaptivity()
    {
        var game = GameSession.New(Save, seed: 1555, research: new(1000, new("Shield", 100)),
            quarrySurrender: new(6, "Lay down arms"));
        await Hire(game, "fighter", "scholar");
        await Commit(game, new Dispatch(1, new PartyDraft(["fighter"], ["torch", "lantern"])));
        await PassTo(game, 5);
        var doc = JsonNode.Parse(File.ReadAllText(Save))!;
        doc["state"]!["wages_paid"]!["scholar"] = 100;
        File.WriteAllText(Save, doc.ToJsonString());
        game = GameSession.Load(Save);
        await PassTo(game, 7);
        var before = File.ReadAllBytes(Save);
        var rescue = new SearchExpedition(7, 2, new PartyDraft(["scholar"], []));
        var warning = await game.CommitAsync(rescue);
        Assert.Contains("Shield", warning.Confirmation);
        Assert.Contains(warning.View.Notices, n => n.Title == "Party overdue");
        Assert.DoesNotContain(warning.View.Notices, n => n.Text.Contains("capt", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(before, File.ReadAllBytes(Save));
        var sent = await Commit(GameSession.Load(Save), rescue with { Confirmed = true });
        Assert.Equal(ResearchStatus.Interrupted, sent.View.Roster.Single(h => h.Person.Id == "scholar").Research.Single().Status);
        Assert.DoesNotContain(sent.View.Notices, n => n.Text.Contains("stopped studying"));
        Assert.Equal(warning.View.BlockingNotice, sent.View.BlockingNotice);
    }

    private async Task<GameSession> AtCapture(string terms = "Lay down arms")
    {
        var game = GameSession.New(Save, seed: 1555, quarrySurrender: new(6, terms));
        await Hire(game, "fighter", "archer");
        await Commit(game, new Dispatch(1, new PartyDraft(["fighter"], ["torch", "lantern"])));
        await PassTo(game, 5);
        return game;
    }

    private static async Task Hire(GameSession game, params string[] people)
    {
        await Commit(game, new StartRecruitment(0));
        foreach (string id in people)
            Assert.Equal(TownOutcome.Hired, (await Commit(game, new Offer(0, id, OfferTerms.Improved))).Outcome);
        await Commit(game, new FinishRecruitment(0));
    }

    private static async Task PassTo(GameSession game, int tick)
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

    public void Dispose() => directory.Delete(true);
}
