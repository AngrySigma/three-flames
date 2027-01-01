using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Tavern.Application;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class LightReturnTests
{
    private static LightForecast AtEightTurns(int light) =>
        LightForecast.Estimate(light, 480, 0, null, 60, [new("Casualty", 30)]);

    [Fact]
    public void RemainingLightOnlyRerollsAtWorseningBreakpoints()
    {
        var dice = new Dice(6);
        long Home(WeightedDecision? choice) => Assert.IsType<WeightedDecision>(choice).EligibleActions.Single(a => a.Id == "GoHome").AdjustedWeight;
        var sixteen = AtEightTurns(16);
        Assert.Equal(0L, sixteen.Returns[1].ProjectedMargin);
        long safe = Home(sixteen.Decide(null, false, false, ref dice));
        var fifteen = AtEightTurns(15);
        long heavyShort = Home(fifteen.Decide(sixteen.Band, false, false, ref dice));
        var fourteen = AtEightTurns(14);
        ulong before = dice.State;
        Assert.Null(fourteen.Decide(fifteen.Band, false, false, ref dice));
        Assert.Equal(before, dice.State);
        Assert.Equal(heavyShort, Home(fourteen.Decide(fifteen.Band, true, false, ref dice)));
        var eight = AtEightTurns(8);
        Assert.Equal(0L, eight.Returns[0].ProjectedMargin);
        long immediate = Home(eight.Decide(fourteen.Band, false, false, ref dice));
        Assert.True(safe < heavyShort && heavyShort < immediate);
        Assert.Null(eight.Decide(eight.Band, false, false, ref dice));
    }

    [Theory]
    [InlineData(8, 2, 0)]
    [InlineData(7, 2, -1)]
    [InlineData(13, 2, 5)]
    [InlineData(13, 4, -1)]
    public void KnownGoalCapsTheOutwardEstimate(int light, int goalTurns, long carryMargin)
    {
        var f = LightForecast.Estimate(light, 60, 4, goalTurns, 60, [new("Casualty", 30)]);
        Assert.Equal(goalTurns, f.AdvanceTurns);
        Assert.Equal(carryMargin, f.Returns[1].ProjectedMargin);
        Assert.True(f.IsValidReplay());
    }

    [Fact]
    public void MappedTravelDarknessAndImmobileLoadsAffectTheEstimate()
    {
        var f = LightForecast.Estimate(1, 120, 2, null, 60, [new("TooHeavy", 0)], mapped: true);
        Assert.Equal(300, f.ProjectedExitFeet);
        Assert.Equal(3L, f.Returns[0].TurnsAfterAdvance);
        Assert.Null(f.Returns[1].TurnsAfterAdvance);
        Assert.Equal(0, f.ProjectedLight);
    }

    [Theory]
    [InlineData(false, 4, 30, 1, 90, 2, 4, -1)]
    [InlineData(true, 20, 240, 4, 60, 8, 16, 0)]
    public async Task SessionForecastUsesTheActualPartyAndItsHypotheticalCarrier(bool far, int light,
        int distance, byte advance, int expectedPace, long normal, long loaded, long margin)
    {
        var route = new QuarryLightRoute(light, distance, advance, GoalTurns: advance);
        var report = await Replay(route, far ? "linkboy" : "archer", far ? ["lantern", "lamp-oil", "pole"] : ["lantern", "lamp-oil"]);
        var f = report.Decisions.First(d => d.Context == "LightReturn").Light!;
        Assert.Equal(expectedPace, f.Returns[0].Pace.FeetPerTurn);
        Assert.Equal(normal, f.Returns[0].TurnsAfterAdvance);
        var carry = f.Returns.Single(r => r.Pace.Load == "Carry:fighter");
        Assert.Equal(loaded, carry.TurnsAfterAdvance);
        Assert.Equal(margin, carry.ProjectedMargin);
        Assert.Equal(light - advance, f.ProjectedLight);
        Assert.Equal(7, report.Return.ReturnTick);
    }

    [Fact]
    public async Task AdvancingInTheSameBandWaitsUntilTheCurrentReturnUsesTheLastLight()
    {
        var report = await Replay(new(8, 240, 4, GoalTurns: 4), "linkboy", ["pole", "lantern", "lamp-oil"], seed: 1557);
        var choices = report.Decisions.Where(d => d.Context == "LightReturn").ToArray();
        Assert.Equal(new int?[] { 0, 2 }, choices.Select(d => d.ExplorationTurn));
        Assert.Equal(new[] { "Advance", "GoHome" }, choices.Select(d => d.Selection.Action));
        var last = choices[1].Light!;
        Assert.Equal(6, last.LightTurns);
        Assert.Equal(6L, last.Returns[0].TurnsFromHere);
        Assert.True(last.Band.LastLightHome);
        Assert.False(last.Band.ShortNow);
        Assert.Equal(2, report.Return.Log.Count(o => o.Action == "AdvancedInGallery"));
    }

    [Fact]
    public async Task AGroupHeadingHomeCanSeekItsMapWithoutLight()
    {
        var report = await Replay(new(10, null, 1, HeadingHome: true), "archer", []);
        var lost = report.Decisions.First(d => d.Context == "LostRoute").Selection;
        Assert.Equal(new long[] {17, 1}, lost.EligibleActions.Select(a => a.AdjustedWeight));
        Assert.Contains(report.Return.Log, e => e.Action == "SeekingMap" && e.Subject == "GoHome");
        Assert.Contains(report.Return.Log, e => e.Action == "ReconnectedWithMap" && !e.Mapped);
        var home = report.Decisions.First(d => d.Context == "LightReturn");
        Assert.Equal(0, home.Light!.LightTurns);
        Assert.Contains(home.Selection.EligibleActions[0].Contributions, c => c.Source == "HomewardGoal");
        Assert.DoesNotContain(report.Return.Log, e => e.Tick == 5 && e.Mapped);
    }

    private static async Task<(ExpeditionDecision[] Decisions, ReturnReport Return)> Replay(
        QuarryLightRoute route, string second, string[] supplies, ulong seed = 1555)
    {
        var dir = Directory.CreateTempSubdirectory("light-route-");
        try
        {
            string path = Path.Combine(dir.FullName, "town.json"), copy = Path.Combine(dir.FullName, "fork.json");
            var game = GameSession.New(path, seed, quarryLightRoute: route, firstPlayable: true);
            await game.CommitAsync(new StartRecruitment(0));
            foreach (string id in new[] {"fighter", second})
                Assert.Equal(TownOutcome.Hired, (await game.CommitAsync(new Offer(0, id, OfferTerms.Improved))).Outcome);
            await game.CommitAsync(new FinishRecruitment(0));
            Assert.True((await game.CommitAsync(new StartExpeditionPreparation(1))).Committed);
            Assert.True((await game.CommitAsync(new Dispatch(1, new PartyDraft(["fighter", second], [..supplies])))).Committed);
            await game.CommitAsync(new Pass(2));
            await game.CommitAsync(new Pass(3));
            await game.SaveCopyAsync(copy);
            foreach (var branch in new[] { game, GameSession.Load(copy) })
            {
                await branch.CommitAsync(new Pass(4));
                Assert.Empty(branch.GetView().Library.Single().Reports);
                await branch.CommitAsync(new Pass(5));
                await branch.CommitAsync(new Pass(6));
            }
            Assert.Equal(File.ReadAllBytes(path), File.ReadAllBytes(copy));
            var final = GameSession.Load(copy);
            return (final.GetDeveloperDecisions(2).ToArray(), final.GetView().Library.Single().Reports.Single());
        }
        finally { dir.Delete(true); }
    }
}
