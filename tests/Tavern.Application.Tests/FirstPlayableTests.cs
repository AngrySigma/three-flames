using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Tavern.Application;
using Tavern.Core.Expeditions;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class FirstPlayableTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("first-playable-");
    private string Save => Path.Combine(directory.FullName, "town.json");
    private string Copy => Path.Combine(directory.FullName, "replay.json");
    private static readonly PartyDraft ExpeditionDraft = new(["fighter", "cleric"], ["torch", "rope"]);

    [Theory]
    [InlineData(false, 210, 126, 42, 0)]
    [InlineData(true, 140, 84, 28, 70)]
    public async Task PreparationAndOrdinaryReturnSurviveReload(bool book, int cash, int tavern, int share, int librarySilver)
    {
        var game = await Hire(107, new(BookInsteadOfCup: book));
        var town = game.GetView();
        byte[] before = File.ReadAllBytes(Save);
        Assert.Equal(TownActivity.Town, town.Activity);
        Assert.Empty(town.Stock);
        Assert.Equal(400 * 60, town.TreasuryKreuzer);
        Assert.Equal(SmallSite.Entrance, Assert.Single(town.Destinations[0].KnownTags));
        Assert.False((await game.CommitAsync(Send(1))).Committed);
        Assert.Equal(before, File.ReadAllBytes(Save));

        var preparation = await Commit(game, new StartExpeditionPreparation(1));
        Assert.Equal(TownActivity.ExpeditionPreparation, preparation.View.Activity);
        Assert.Equal(1, preparation.View.Time.Tick);
        Assert.False((await game.CommitAsync(new Pass(1))).Committed);
        Assert.False((await game.CommitAsync(new Dispatch(1, new([], []), SmallSite.Id))).Committed);
        before = File.ReadAllBytes(Save);
        var preview = game.PreviewParty(ExpeditionDraft, SmallSite.Id);
        Assert.Equal(185, preview.CostKreuzer);
        Assert.Empty(preview.ResearchInterruptions);
        Assert.Equal(5, preview.ExpectedReturnTick);
        Assert.Equal(before, File.ReadAllBytes(Save));
        game = GameSession.Load(Save);
        Assert.Equal(TownActivity.ExpeditionPreparation, game.GetView().Activity);
        Assert.Equal(1, game.GetView().Time.Tick);
        Assert.Equal(town.TreasuryKreuzer, game.GetView().TreasuryKreuzer);
        Assert.Empty(game.GetView().Library);
        Assert.Equal(before, File.ReadAllBytes(Save));

        var departure = await Commit(game, Send(1));
        Assert.Equal(TownActivity.Town, departure.View.Activity);
        Assert.Equal(2, departure.View.Time.Tick);
        Assert.Equal(town.TreasuryKreuzer - 185, departure.View.TreasuryKreuzer);
        var entry = Assert.Single(departure.View.Library);
        Assert.Equal((2, 5L, SmallSite.Id, ExpeditionOrder.Explore),
            (entry.DepartureTick, entry.ExpectedReturnTick, entry.Destination, entry.Order));
        Assert.Equal(ExpeditionDraft.SupplyIds.Order(), entry.DispatchPacking.SelectMany(p => p.SupplyIds).Order());
        Assert.Empty(entry.Reports);
        Assert.Empty(game.GetDeveloperDecisions(2));

        await game.SaveCopyAsync(Copy);
        foreach (var branch in new[] { game, GameSession.Load(Copy) })
        {
            await PassTo(branch, 4);
            Assert.Empty(branch.GetView().Library.Single().Reports);
            Assert.DoesNotContain(SmallSite.Chamber, branch.GetView().Destinations[0].KnownTags);
            var bash = Assert.Single(branch.GetDeveloperDecisions(2)).Door!;
            Assert.Equal(new BashCheck(3, 5), bash.Bash);
            Assert.Equal(5, bash.NoiseRoll);
            Assert.Equal(BashOutcome.Opened, bash.Outcome);
            var returned = await Commit(branch, new Pass(4));
            Assert.Equal(5, Assert.Single(returned.Arrivals).ReturnedAt.Tick);
            var report = Assert.Single(returned.View.Library.Single().Reports);
            Assert.Equal((cash, tavern), (report.TreasureSilver, report.Settlement.TavernSilver));
            Assert.All(report.Settlement.Awards, a => Assert.Equal((share, 105, 0), (a.Silver, a.TreasureXp, a.CombatXp)));
            Assert.Equal(new[] { new Condition(7, 7, 5, 5, true), new Condition(6, 6, 2, 2, true) },
                report.Returned.Select(m => m.Health));
            Assert.Equal(librarySilver, returned.View.ResearchLibrarySilver);
            Assert.Equal(departure.View.TreasuryKreuzer + 60L * tavern, returned.View.TreasuryKreuzer);
            Assert.Equal(new[] { "rope" }, returned.View.Stock.Select(i => i.Id));
            Assert.Contains(SmallSite.Chamber, returned.View.Destinations[0].KnownTags);
            Assert.DoesNotContain(returned.View.CommonProperty, i => i.Kind == LootKind.Valuable);
        }
        Assert.Equal(File.ReadAllBytes(Save), File.ReadAllBytes(Copy));

        await Commit(game, new StartExpeditionPreparation(5));
        await Commit(game, new Dispatch(5, new(["fighter"], ["lantern", "lamp-oil"]), SmallSite.Id));
        await PassTo(game, 9);
        var second = game.GetView().Library[1].Reports.Single();
        Assert.Contains(second.Log, o => o.Action == "FoundDoorOpen");
        Assert.Empty(game.GetDeveloperDecisions(6));
        Assert.Equal(0, second.TreasureSilver);
        Assert.Equal(0, Assert.Single(second.Settlement.Awards).TreasureXp);
    }

    [Theory]
    [InlineData(90, 2, BashOutcome.OpenedWithSurprise)]
    [InlineData(107, 5, BashOutcome.Opened)]
    [InlineData(479, 6, BashOutcome.StayedClosed)]
    public async Task DoorResolvesBeforeNoiseAndTheNoiseBeforeRetry(int seed, int firstRoll, BashOutcome expected)
    {
        var game = await Hire((ulong)seed, new());
        await Commit(game, new StartExpeditionPreparation(1));
        await Commit(game, SendWithLubricant(1));
        await PassTo(game, 5);
        var trace = GameSession.Load(Save).GetDeveloperDecisions(2);
        var hinges = trace[0].Selection.EligibleActions.Single(a => a.Id == "Hinges");
        Assert.Equal("Trait:cleric:Strongarm", Assert.Single(hinges.Contributions).Source);
        Assert.Equal(expected, trace[0].Door!.Outcome);
        Assert.Equal(firstRoll, trace[0].Door!.Bash!.Roll);
        Assert.InRange(trace[0].Door!.NoiseRoll!.Value, 1, 6);
        Assert.All(trace, d => Assert.DoesNotContain(d.Selection.EligibleActions, a => a.Id == "PickLock"));
        var actions = game.GetView().Library[0].Reports[0].Log.Select(o => o.Action).ToList();
        if (firstRoll == 6)
        {
            Assert.True(trace[0].Door!.EncounterTriggered);
            Assert.Equal(2, trace.Length);
            int closed = actions.IndexOf("DoorStayedShut"), scout = actions.IndexOf("WanderingScoutsPassed");
            Assert.True(closed >= 0 && closed < scout && scout < actions.IndexOf("OpenedDoor"));
        }
        else
            Assert.Single(trace);
    }

    [Fact]
    public async Task FugitivePublishesOnlyTheirOwnLandmarkBeforeTheOtherWitnessArrives()
    {
        var game = await Hire(61, new(SplitOnWanderingEncounter: true));
        await Commit(game, new StartExpeditionPreparation(1));
        await Commit(game, SendWithLubricant(1));
        await PassTo(game, 4);
        await game.SaveCopyAsync(Copy);
        foreach (var branch in new[] { game, GameSession.Load(Copy) })
        {
            Assert.DoesNotContain(SmallSite.Landmark, branch.GetView().Destinations[0].KnownTags);
            Assert.DoesNotContain(SmallSite.Chamber, branch.GetView().Destinations[0].KnownTags);
            var firstArrival = await Commit(branch, new Pass(4));
            Assert.True(Assert.Single(firstArrival.Arrivals).SideReport);
            var first = Assert.Single(firstArrival.View.Library[0].Reports);
            Assert.Equal("fighter", Assert.Single(first.Returned).Id);
            Assert.Equal("cleric", Assert.Single(first.Missing));
            Assert.Equal(0, Assert.Single(first.Settlement.Awards).TreasureXp);
            Assert.Contains(SmallSite.Landmark, firstArrival.View.Destinations[0].KnownTags);
            Assert.DoesNotContain(SmallSite.Chamber, firstArrival.View.Destinations[0].KnownTags);
            var side = JournalProse.Render(firstArrival.View, new(2, 0))!;
            var sideLines = side.Days.SelectMany(d => d.Watches).SelectMany(w => w.Lines).ToArray();
            Assert.Equal(JournalAccountKind.Side, side.Kind);
            Assert.Contains(sideLines, ReportsMarker);
            Assert.DoesNotContain(sideLines, l => l.Contains("chamber"));
            string originalReport = JsonSerializer.Serialize(first);
            Assert.Equal(originalReport, JsonSerializer.Serialize(branch.GetView().Library[0].Reports[0]));
            Assert.Equal(5, branch.GetView().Time.Tick);
            var secondArrival = await Commit(branch, new Pass(5));
            Assert.False(Assert.Single(secondArrival.Arrivals).SideReport);
            Assert.Equal(originalReport, JsonSerializer.Serialize(secondArrival.View.Library[0].Reports[0]));
            var second = secondArrival.View.Library[0].Reports[1];
            Assert.Equal((6, "cleric", 210), (second.ReturnTick, Assert.Single(second.Returned).Id,
                Assert.Single(second.Settlement.Awards).TreasureXp));
            Assert.Contains(SmallSite.Chamber, secondArrival.View.Destinations[0].KnownTags);
            Assert.DoesNotContain(second.Log, o => o.Location == SmallSite.Landmark);
            Assert.Equal(JsonSerializer.Serialize(side), JsonSerializer.Serialize(JournalProse.Render(secondArrival.View, new(2, 0))));
            var main = JournalProse.Render(secondArrival.View, new(2, 1))!;
            var mainLines = main.Days.SelectMany(d => d.Watches).SelectMany(w => w.Lines).ToArray();
            Assert.Equal(JournalAccountKind.Main, main.Kind);
            Assert.Equal(sideLines[0], mainLines[0]);
            Assert.Contains(mainLines, l => l.Contains("chamber"));
            Assert.DoesNotContain(mainLines, ReportsMarker);
        }
        Assert.Equal(File.ReadAllBytes(Save), File.ReadAllBytes(Copy));

        static bool ReportsMarker(string line) =>
            line.Contains("wayside marker") || line.Contains("marker beside the way");
    }

    [Fact]
    public async Task AnEmptyOrFilledDraftCanFinishWithoutChargingOrDispatching()
    {
        var game = await Hire(107, new());
        var before = game.GetView();
        await Commit(game, new StartExpeditionPreparation(1));
        await game.SaveCopyAsync(Copy);
        Assert.Equal(185, game.PreviewParty(ExpeditionDraft, SmallSite.Id).CostKreuzer);
        foreach (var branch in new[] { game, GameSession.Load(Copy) })
        {
            var canceled = await Commit(branch, new FinishExpeditionPreparation(1));
            Assert.Equal((1, TownActivity.Town), (canceled.View.Time.Tick, canceled.View.Activity));
            Assert.Equal(before.TreasuryKreuzer, canceled.View.TreasuryKreuzer);
            Assert.Equal(before.MarketSupplies, canceled.View.MarketSupplies.ToArray());
            Assert.Empty(canceled.View.Library);
            Assert.Empty(canceled.View.Stock);
        }
        Assert.Equal(File.ReadAllBytes(Save), File.ReadAllBytes(Copy));
        Assert.Equal(TownActivity.Town, GameSession.Load(Copy).GetView().Activity);
    }

    private async Task<GameSession> Hire(ulong seed, SmallSiteConditions conditions)
    {
        var game = GameSession.New(Save, seed, firstPlayable: true, smallSite: conditions);
        Assert.Equal(500L, game.GetView().TreasurySilver);
        await Commit(game, new StartRecruitment(0));
        Assert.Equal(TownOutcome.Hired, (await Commit(game, new Offer(0, "fighter", OfferTerms.Improved))).Outcome);
        Assert.Equal(TownOutcome.Hired, (await Commit(game, new Offer(0, "cleric", OfferTerms.Improved))).Outcome);
        await Commit(game, new FinishRecruitment(0));
        // These replay seeds need one vote for bashing. Give it to the cleric explicitly.
        return ScriptedCrew.WithQuirks(Save, ("cleric", Personality.Strongarm), ("fighter", Personality.Loyal));
    }

    private static Dispatch Send(int tick) => new(tick, ExpeditionDraft, SmallSite.Id, ExpeditionOrder.Explore);

    // Keep the torch for lighting and a sealed flask for the door decision.
    private static Dispatch SendWithLubricant(int tick) => Send(tick) with
        { Draft = ExpeditionDraft with { SupplyQuantities = [new("lamp-oil", 1)] } };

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
