using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Tavern.Application;
using Tavern.Core.Expeditions;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class ExpeditionPreparationTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("expedition-preparation-");
    private string Save => Path.Combine(folder.FullName, "town.json");
    private string Copy => Path.Combine(folder.FullName, "copy.json");

    public void Dispose() => folder.Delete(true);

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public async Task BuyAndPackEachRopeAndPreserveUnusedUnits(int quantity)
    {
        var game = GameSession.New(Save, seed: 107, firstPlayable: true);
        await Hire(game, 0, "fighter", "cleric");
        await Commit(game, new StartExpeditionPreparation(1));
        var before = game.GetView();
        var market = before.MarketSupplies.Single(offer => offer.SupplyId == "rope");
        Assert.Equal(180, market.PriceKreuzer);
        Assert.True(market.AffordableQuantity >= quantity);
        var draft = new PartyDraft(["fighter", "cleric"], [])
        {
            SupplyQuantities = [new("rope", quantity), new("torch", 2)]
        };
        var duplicate = draft with { SupplyIds = ["rope"] };
        Assert.False((await game.CommitAsync(new Dispatch(1, duplicate, SmallSite.Id, ExpeditionOrder.Explore))).Committed);
        Assert.Null(game.PreviewParty(draft with { SupplyQuantities = [new("rope", int.MaxValue)] }, SmallSite.Id).Party);
        var preview = game.PreviewParty(draft, SmallSite.Id);
        Assert.Null(preview.Error);
        Assert.Equal(new SupplyPurchase("rope", quantity, 180), preview.SupplyPurchases.Single(i => i.SupplyId == "rope"));
        Assert.Equal(quantity * 180 + 10, preview.CostKreuzer);
        var ropes = preview.Party!.Formation.SelectMany(c => c.Supplies)
            .Where(s => PlaytestEconomy.SupplyKind(s.Id) == "rope").ToArray();
        Assert.Equal(quantity, ropes.Select(s => s.Id).Distinct().Count());
        Assert.Contains(new SupplyQuantity("rope", quantity), preview.Party.PackedSupplies);
        Assert.Equal(before.TreasuryKreuzer, game.GetView().TreasuryKreuzer);
        await game.SaveCopyAsync(Copy);

        foreach (var replay in new[] { game, GameSession.Load(Copy) })
        {
            var dispatch = await Commit(replay, new Dispatch(1, draft, SmallSite.Id, ExpeditionOrder.Explore));
            var entry = Assert.Single(dispatch.View.Library);
            Assert.Equal(before.TreasuryKreuzer - preview.CostKreuzer, dispatch.View.TreasuryKreuzer);
            Assert.Equal(preview.SupplyPurchases, entry.SupplyPurchases.ToArray());
            Assert.Contains(new SupplyQuantity("rope", quantity), entry.PackedSupplies);
            Assert.DoesNotContain(dispatch.View.Stock, s => PlaytestEconomy.SupplyKind(s.Id) == "rope");
            await PassTo(replay, 5);
        }
        Assert.Equal(File.ReadAllBytes(Save), File.ReadAllBytes(Copy));
        game = GameSession.Load(Save);
        Assert.Equal(quantity, game.GetView().Stock.Count(s => PlaytestEconomy.SupplyKind(s.Id) == "rope"));
        Assert.Contains(new SupplyQuantity("rope", quantity), game.GetView().StockQuantities);
        Assert.Equal("torch@2", Assert.Single(game.GetView().Stock,
            s => PlaytestEconomy.SupplyKind(s.Id) == "torch").Id);
        var restock = game.PreviewParty(draft with { SupplyQuantities = [new("rope", quantity + 1), new("torch", 1)] }, SmallSite.Id);
        Assert.Equal(new SupplyPurchase("rope", 1, 180), Assert.Single(restock.SupplyPurchases));
        await Commit(game, new StartExpeditionPreparation(5));
        await Commit(game, new Dispatch(5, draft with { SupplyQuantities = [new("torch", 1)] }, SmallSite.Id, ExpeditionOrder.Explore));
        await PassTo(game, 9);
        Assert.Contains(GameSession.Load(Save).GetView().Library[1].Reports.SelectMany(r => r.Log),
            o => o is { Action: "Used", Subject: "torch@2" });
    }

    [Fact]
    public async Task PackMixedCopiesAtTheFastestPaceAndRespectRetainerLoads()
    {
        var game = GameSession.New(Save, seed: 37, firstPlayable: true);
        string[] members = ["fighter", "cleric", "archer", "specialist", "linkboy"];
        await Hire(game, 0, members);
        var draft = new PartyDraft([.. members], [])
        {
            SupplyQuantities = [new("rope", 5), new("pole", 5), new("torch", 20)]
        };
        var quote = game.PreviewParty(draft, SmallSite.Id);
        Assert.Null(quote.Error);
        var party = quote.Party!;
        Assert.Equal(90, party.FeetPerTurn);
        Assert.Equal(30, party.Formation.Sum(c => c.Supplies.Length));
        Assert.All(party.Formation.Single(c => c.Member.Id == "linkboy").Supplies, item => Assert.Equal("torch", item.SupplyId));
        var overloaded = draft with { MemberIds = ["fighter"], SupplyQuantities = [new("pole", 3)] };
        Assert.Null(game.PreviewParty(overloaded, SmallSite.Id).Party);
    }

    [Fact]
    public async Task PublishedStashUnlocksARecoveryGoalAndSeparateConditionalReturn()
    {
        const string site = "thuins-old-quarry", target = "thuins-tally-stash";
        var draft = new PartyDraft(["fighter", "cleric", "archer", "specialist"], ["lantern"]) { SupplyQuantities = [new("lamp-oil", 1)] };
        var game = GameSession.NewWithContent(Path.Combine(AppContext.BaseDirectory, "thuins-old-quarry.json"), Save, seed: 4);
        await Commit(game, new GatherRumours(0));
        await Hire(game, 1, "fighter", "cleric", "archer", "specialist");
        await Commit(game, new StartExpeditionPreparation(2));
        var named = new ExpeditionBriefing(ExpeditionGoal.RecoverKnownTarget, GoalVariation.FocusOnTarget, ExpeditionCaution.Cautious, target)
        {
            IndividualInstructions = [new(target, BriefingInstructionChoice.RecoverIfUseful)]
        };
        Assert.False((await game.CommitAsync(new Dispatch(2, draft, site, ExpeditionOrder.Explore) { Briefing = named })).Committed);
        Assert.Empty(game.GetView().Destinations.Single(d => d.Id == site).Briefings.ConditionalReturns);
        await Commit(game, new Dispatch(2, draft, site, ExpeditionOrder.Explore));
        await PassTo(game, 5);
        Assert.DoesNotContain(game.GetView().Destinations.Single(d => d.Id == site).Briefings.Goals, g => g.TargetId == target);
        await PassTo(game, 6);
        var options = game.GetView().Destinations.Single(d => d.Id == site).Briefings;
        Assert.Contains(options.Goals, g => g.Goal == ExpeditionGoal.GetTheGold && g.Variations.Contains(GoalVariation.MaximumHaul));
        Assert.Equal(3, options.Caution.Length);
        Assert.True(options.Supports(named));
        Assert.True(options.Supports(new(ExpeditionGoal.Explore, ReturnWhenSeenId: target)));
        Assert.False(options.Supports(named with { Variation = GoalVariation.MaximumHaul }));
        Assert.False(options.Supports(named with { IndividualInstructions =
            named.IndividualInstructions.Add(new(target, BriefingInstructionChoice.LeaveInPlace)) }));
        await Commit(game, new StartExpeditionPreparation(6));
        Assert.Null(game.PreviewParty(draft, site, named).Error);
        string conditionalPath = Path.Combine(folder.FullName, "conditional.json");
        await game.SaveCopyAsync(conditionalPath);
        await game.SaveCopyAsync(Copy);
        foreach (var replay in new[] { game, GameSession.Load(Copy) })
        {
            await Commit(replay, new Dispatch(6, draft, site, ExpeditionOrder.Explore) { Briefing = named });
            await PassTo(replay, 10);
            var entry = replay.GetView().Library[1];
            Assert.Equal(named, entry.Briefing);
            var decisions = replay.GetDeveloperDecisions(7);
            Assert.Contains(decisions, d => d.Context == "AuthoredQuarryFork");
            var pickup = Assert.Single(decisions, d => d.Context == "AuthoredQuarryPickup");
            Assert.Contains(pickup.Selection.EligibleActions.Single(a => a.Id == "Take").Contributions,
                contribution => contribution.Source == "RecoverIfUseful" && contribution.Weight == 10);
            var report = Assert.Single(entry.Reports);
            Assert.Contains(report.Log, o => o is { Action: "ExpeditionGoalCompleted", Subject: target });
            Assert.Equal(35, report.TreasureSilver);
        }
        Assert.Equal(File.ReadAllBytes(Save), File.ReadAllBytes(Copy));
        var reopened = GameSession.Load(Save);
        var destination = reopened.GetView().Destinations.Single(d => d.Id == site);
        Assert.False(destination.Briefings.Supports(named));
        Assert.Empty(destination.Briefings.ConditionalReturns);
        Assert.Empty(destination.Briefings.IndividualInstructions);
        Assert.True(destination.RecordedBriefings.Supports(named));
        Assert.NotNull(reopened.PreviewParty(draft, site, named).Error);
        var saved = reopened.GetView().Library[1].Briefing!;
        Assert.Equal(named.IndividualInstructions, saved.IndividualInstructions.ToArray());
        Assert.Equal(named with { IndividualInstructions = [] }, saved with { IndividualInstructions = [] });

        var conditional = GameSession.Load(conditionalPath);
        var goHome = named with { ReturnWhenSeenId = target };
        await Commit(conditional, new Dispatch(6, draft, site, ExpeditionOrder.Explore) { Briefing = goHome });
        await PassTo(conditional, 10);
        var homeEntry = Assert.Single(conditional.GetView().Library, entry => entry.DepartureTick == 7);
        Assert.Equal(goHome, homeEntry.Briefing);
        var decision = Assert.Single(conditional.GetDeveloperDecisions(7), d => d.Context == "AuthoredQuarryConditionalReturn");
        Assert.Equal("Home", decision.Selection.Action);
        Assert.Contains(decision.Selection.EligibleActions.Single(a => a.Id == "Home").Contributions,
            contribution => contribution.Source == "ConditionalReturn" && contribution.Weight == 12);
        var home = Assert.Single(homeEntry.Reports);
        Assert.Contains(home.Log, o => o is { Action: "TurnedBack", Subject: target });
        Assert.DoesNotContain(home.Log, o => o is { Action: "ExpeditionGoalCompleted" });
    }

    private static async Task Hire(GameSession game, int tick, params string[] people)
    {
        await Commit(game, new StartRecruitment(tick));
        foreach (string id in people)
            Assert.Equal(TownOutcome.Hired, (await Commit(game, new Offer(tick, id, OfferTerms.Improved))).Outcome);
        await Commit(game, new FinishRecruitment(tick));
    }

    private static async Task PassTo(GameSession game, int end)
    {
        for (int tick = game.GetView().Time.Tick; tick < end; tick++)
            await Commit(game, new Pass(tick));
    }

    private static async Task<CommandResult> Commit(GameSession game, TownCommand command)
    {
        var result = await game.CommitAsync(command);
        Assert.True(result.Committed, result.Error);
        return result;
    }
}
