using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Tavern.Core.Expeditions;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class OilPreparationTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("oil-preparation-");
    private string Save => Path.Combine(folder.FullName, "town.json");
    public void Dispose() => folder.Delete(true);

    private static async Task<CommandResult> Commit(GameSession game, TownCommand command)
    {
        var result = await game.CommitAsync(command);
        Assert.True(result.Committed, $"{command}: {result.Error}");
        return result;
    }

    private async Task<GameSession> HireFighter()
    {
        var game = GameSession.NewWithMarket(Path.Combine(AppContext.BaseDirectory, "vogelfrei.json"), Save, seed: 4);
        await Commit(game, new StartRecruitment(0));
        Assert.Equal(TownOutcome.Hired, (await Commit(game, new Offer(0, "fighter", OfferTerms.Improved))).Outcome);
        await Commit(game, new FinishRecruitment(0));
        return game;
    }

    [Fact]
    public async Task OnlyFlasksAndTorchesAddLightAndNothingIsBoughtOnPreview()
    {
        Assert.DoesNotContain(GameSession.New().GetView().Stock, item => item.SupplyId == "lamp-oil");
        var game = await HireFighter();
        var view = game.GetView();
        Assert.Empty(view.Stock);
        var oil = Assert.Single(view.MarketSupplies, item => item.SupplyId == "lamp-oil");
        Assert.Equal((25, LoadKind.Ordinary), (oil.PriceKreuzer, oil.Item.Load));
        var merchant = Assert.Single(view.EquipmentSellers.SelectMany(s => s.Offers), o => o.Equipment.Id == "lamp-oil");
        Assert.Equal(merchant.AffordableQuantity, oil.AffordableQuantity);
        var before = File.ReadAllBytes(Save);

        Check(0, 0, 0);
        Check(180, 0, 0, new SupplyQuantity("lantern", 1));
        Check(50, 0, 0, new SupplyQuantity("lamp-oil", 2));
        Check(190, 12, 2, new("lantern", 1), new("torch", 2));
        Check(205, 24, 2, new("lantern", 1), new("lamp-oil", 1));
        Check(415, 54, 5, new("lantern", 2), new("lamp-oil", 2), new("torch", 1));
        Assert.Equal(before, File.ReadAllBytes(Save));

        void Check(long cost, int turns, int watches, params SupplyQuantity[] supplies)
        {
            var draft = new PartyDraft(["fighter"], []) { SupplyQuantities = [.. supplies] };
            var preview = game.PreviewParty(draft, SmallSite.Id);
            Assert.Null(preview.Error);
            Assert.Equal(cost, preview.CostKreuzer);
            Assert.Equal((turns, watches), (preview.Party!.LightTurns, preview.Party.LightWatches));
            var packed = preview.Party.Formation.SelectMany(c => c.Supplies).ToArray();
            Assert.Equal(supplies.Sum(s => s.Quantity), packed.Select(i => i.Id).Distinct().Count());
            Assert.All(packed, i => Assert.Equal(LoadKind.Ordinary, i.Load));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MarketFlasksAndDeparturePurchasesShareOneStockAcrossReload(bool legacyReceipt)
    {
        var game = await HireFighter();
        long balance = game.GetView().TreasuryKreuzer;
        await Commit(game, new StartTownVisit(1, "market"));
        var buy = await Commit(game, new FinishTownVisit(1) { MarketPurchase = new("lamp-oil", 2) });
        Assert.Equal(new[] { "lamp-oil", "lamp-oil@2" }, buy.MarketReceipt!.InstanceIds);
        Assert.Equal(balance - 50, buy.View.TreasuryKreuzer);
        if (legacyReceipt)
        {
            // Original market-only saves stored these paid flasks exclusively on the receipt.
            var file = JsonNode.Parse(File.ReadAllText(Save))!;
            var state = file["state"]!;
            state["purchased_supplies"] = new JsonArray();
            var receipt = state["market"]!["receipts"]![0]!;
            receipt["instance_ids"] = new JsonArray("market-lamp-oil@1", "market-lamp-oil@2");
            File.WriteAllText(Save, file.ToJsonString());
        }
        game = GameSession.Load(Save);
        await Commit(game, new StartTownVisit(2, "market"));
        await Commit(game, new FinishTownVisit(2) { MarketPurchase = new("lamp-oil", 1) });
        game = GameSession.Load(Save);
        var stock = game.GetView().Stock;
        Assert.Equal(new SupplyQuantity("lamp-oil", 3), Assert.Single(game.GetView().StockQuantities));
        Assert.Equal(3, stock.Select(i => i.Id).Distinct().Count());
        Assert.All(stock, i => Assert.Equal("lamp-oil", i.SupplyId));
        var kit = new PartyDraft(["fighter"], ["lantern"]) { SupplyQuantities = [new("lamp-oil", 4)] };
        Assert.Null(game.PreviewParty(kit with { SupplyIds = [stock[0].Id] }, SmallSite.Id).Party);
        var quote = game.PreviewParty(kit, SmallSite.Id);
        Assert.Null(quote.Error);
        Assert.Equal(205, quote.CostKreuzer);
        var extra = Assert.Single(quote.Purchases, p => p.SupplyId == "lamp-oil");
        Assert.Equal(legacyReceipt ? "lamp-oil@2" : "lamp-oil@4", extra.Item.Id);
        Assert.Equal((96, 8), (quote.Party!.LightTurns, quote.Party.LightWatches));
        await Commit(game, new StartExpeditionPreparation(3));
        await Commit(game, new Dispatch(3, kit, SmallSite.Id, ExpeditionOrder.Explore));
        var away = GameSession.Load(Save).GetView();
        Assert.Equal(balance - 75 - 205, away.TreasuryKreuzer);
        Assert.DoesNotContain(away.Stock, item => item.SupplyId == "lamp-oil");
        Assert.All(away.MarketInventory, item => Assert.False(item.AvailableInTown));
        var entry = Assert.Single(away.Library);
        Assert.Contains(new SupplyPurchase("lamp-oil", 1, 25), entry.SupplyPurchases);
        Assert.Contains(new SupplyQuantity("lamp-oil", 4), entry.PackedSupplies);
        Assert.Equal(5, entry.DispatchPacking.SelectMany(p => p.SupplyIds).Distinct().Count());
    }

    [Fact]
    public async Task PackingFromStockCannotBuyByIdOrQuantityEvenOnConfirmedDispatch()
    {
        var game = await HireFighter();
        await Commit(game, new StartExpeditionPreparation(1));
        var draft = new PartyDraft(["fighter"], []) { StockOnly = true };
        Assert.Equal(0, game.PreviewParty(draft, SmallSite.Id).Party!.LightTurns);
        var before = File.ReadAllBytes(Save);
        foreach (var missing in new[]
        {
            draft with { SupplyIds = ["lantern"] },
            draft with { SupplyIds = ["lamp-oil@99"] },
            draft with { SupplyQuantities = [new("lamp-oil", 1)] }
        })
        {
            var preview = game.PreviewParty(missing, SmallSite.Id);
            Assert.Contains("Market", preview.Error);
            Assert.Empty(preview.Purchases);
            var send = new Dispatch(1, missing, SmallSite.Id, ExpeditionOrder.Explore) { Confirmed = true };
            Assert.Equal(preview.Error, game.Validate(send));
            Assert.False((await game.CommitAsync(send)).Committed);
            Assert.Equal(before, File.ReadAllBytes(Save));
        }
        await Commit(game, new FinishExpeditionPreparation(1));
        Assert.Empty(GameSession.Load(Save).GetView().Stock);
    }

    [Theory]
    [InlineData("rope")]
    [InlineData("pole")]
    [InlineData("torch")]
    [InlineData("rations")]
    [InlineData("lantern")]
    [InlineData("lamp-oil")]
    public async Task MarketPurchaseSurvivesCancellationAndDispatchChargesOnlyOnce(string kind)
    {
        var game = await HireFighter();
        var balance = game.GetView().TreasuryKreuzer;
        await Commit(game, new StartTownVisit(1, "market"));
        var purchase = await Commit(game, new FinishTownVisit(1) { MarketPurchase = new(kind, 2) });
        var receipt = purchase.MarketReceipt!;
        Assert.Equal(balance - receipt.CostKreuzer, purchase.View.TreasuryKreuzer);
        var before = File.ReadAllBytes(Save);
        await Commit(game, new StartExpeditionPreparation(2));
        var packing = new PartyDraft(["fighter"], []) { StockOnly = true, SupplyQuantities = [new(kind, 2)] };
        var extra = packing with { SupplyQuantities = [new(kind, 3)] };
        var preview = game.PreviewParty(packing, SmallSite.Id);
        Assert.Null(preview.Error);
        Assert.Empty(preview.Purchases);
        Assert.Equal(0, preview.CostKreuzer);
        Assert.NotNull(game.PreviewParty(extra, SmallSite.Id).Error);
        Assert.False((await game.CommitAsync(new Dispatch(2, extra, SmallSite.Id))).Committed);
        var cancelled = await Commit(GameSession.Load(Save), new FinishExpeditionPreparation(2));
        Assert.Equal(TownOutcome.PreparationFinished, cancelled.Outcome);
        Assert.Equal(before, File.ReadAllBytes(Save));

        game = GameSession.Load(Save);
        Assert.Equal(receipt.InstanceIds.ToArray(), game.GetView().Stock.Select(s => s.Id));
        await Commit(game, new StartExpeditionPreparation(2));
        var byId = packing with { SupplyIds = receipt.InstanceIds, SupplyQuantities = [] };
        var dispatched = await Commit(game, new Dispatch(2, byId, SmallSite.Id, ExpeditionOrder.Explore));
        Assert.Null(dispatched.MarketReceipt);
        var sent = GameSession.Load(Save).GetView();
        Assert.Equal(3, sent.Time.Tick);
        Assert.Single(sent.MarketReceipts);
        Assert.Equal(purchase.View.TreasuryKreuzer, sent.TreasuryKreuzer);
        Assert.Empty(sent.Stock);
        var departure = Assert.Single(sent.Library);
        Assert.Empty(departure.SupplyPurchases);
        Assert.Equal(new SupplyQuantity(kind, 2), Assert.Single(departure.PackedSupplies));
    }

    [Fact]
    public async Task CombinedCostCannotExceedTheTreasuryEvenWhenBothOffersAreAffordable()
    {
        var game = await HireFighter();
        await Commit(game, new StartExpeditionPreparation(1));
        var file = JsonNode.Parse(File.ReadAllText(Save))!;
        var state = file["state"]!;
        state["town_costs_kreuzer"] = state["town_costs_kreuzer"]!.GetValue<long>() + game.GetView().TreasuryKreuzer - 204;
        File.WriteAllText(Save, file.ToJsonString());
        game = GameSession.Load(Save);
        Assert.Equal(204, game.GetView().SpendableKreuzer);
        var kit = new PartyDraft(["fighter"], ["lantern", "lamp-oil"]);
        var preview = game.PreviewParty(kit, SmallSite.Id);
        Assert.NotNull(preview.Error);
        Assert.Equal(205, preview.CostKreuzer);
        var before = File.ReadAllBytes(Save);
        Assert.False((await game.CommitAsync(new Dispatch(1, kit, SmallSite.Id, ExpeditionOrder.Explore))).Committed);
        Assert.Equal(before, File.ReadAllBytes(Save));
    }
}
