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

public sealed class SterzingMarketTests : IDisposable
{
    private static readonly string Catalogue = Path.Combine(AppContext.BaseDirectory, "vogelfrei.json");
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("sterzing-market-");
    private string Save => Path.Combine(directory.FullName, "town.json");

    [Fact]
    public async Task EveryAuthoredOfferCanBePurchasedOwnedAndReloaded()
    {
        using var source = JsonDocument.Parse(File.ReadAllText(Catalogue));
        var offers = source.RootElement.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(225, offers.Length);
        Assert.DoesNotContain(offers, row => row.GetProperty("category").GetString() == "animal");
        Assert.DoesNotContain(offers, row => row.GetProperty("id").GetString() is
            "book-reading" or "map-local" or "gem" or "meal-standard" or "river-galley");
        foreach (var row in offers)
        {
            string itemId = row.GetProperty("id").GetString()!;
            var game = GameSession.NewWithMarket(Catalogue, seed: 4, funded: true);
            Assert.Equal(240_000, game.GetView().TreasuryKreuzer);
            var (seller, item) = game.GetView().EquipmentSellers.SelectMany(s => s.Offers.Select(o => (s.SiteId, o.Equipment)))
                .Single(x => x.Equipment.Id == itemId);
            int amount = row.GetProperty("city_price_kreuzer").GetInt32();
            Assert.Equal(amount, item.CityPriceKreuzer);
            Assert.Equal(row.GetProperty("rural_price_kreuzer").Deserialize<int?>(), item.RuralPriceKreuzer);
            Assert.Equal(row.GetProperty("unit").GetString(), item.Unit);
            Assert.Equal(row.GetProperty("city_price_is_minimum").GetBoolean(), item.CityPriceIsMinimum);
            Assert.Equal(row.GetProperty("rural_price_is_minimum").GetBoolean(), item.RuralPriceIsMinimum);
            bool commissioned = row.GetProperty("purchase_kind").GetString() == "commission";
            Assert.Equal(commissioned, item.PurchaseKind == MarketPurchaseKind.Commission);
            if (commissioned && item.Category == "armour") await HireFighter(game);
            long original = game.GetView().TreasuryKreuzer;
            var purchased = await Buy(game, seller, new(itemId, 1, amount,
                commissioned && item.Category == "armour" ? "fighter" : null));
            Assert.Equal(original - amount, purchased.View.TreasuryKreuzer);
            var receipt = Assert.IsType<MarketPurchaseReceipt>(purchased.MarketReceipt);
            Assert.Equal((itemId, 1, amount), (receipt.ItemId, receipt.Quantity, receipt.UnitPriceKreuzer));
            if (commissioned)
            {
                Assert.Empty(purchased.View.MarketInventory);
                Assert.Equal(receipt.PurchaseTick + 4, receipt.ReadyTick);
                await PassTo(game, receipt.ReadyTick);
                Assert.Empty(game.GetView().MarketInventory);
                await Commit(game, new StartTownVisit(receipt.ReadyTick, seller));
                await Commit(game, new FinishTownVisit(receipt.ReadyTick) { MarketCollection = new(receipt.PurchaseTick) });
            }
            await game.SaveCopyAsync(Save);
            var restored = GameSession.Load(Save).GetView();
            var owned = Assert.Single(restored.MarketInventory);
            Assert.Equal((itemId, Assert.Single(receipt.InstanceIds)), (owned.ItemId, owned.Item.Id));
            Assert.Equal(original - amount, restored.TreasuryKreuzer);
            Assert.Equal(restored.Time.Tick, Assert.Single(restored.MarketReceipts).CollectionTick);
            Assert.Equal(item.CanPack, restored.Stock.Any(stock => stock.Id == owned.Item.Id));
        }
    }

    [Fact]
    public async Task RoutineReceiptsAndDispatchSharePhysicalSerialsAlongsidePortableGear()
    {
        var game = GameSession.NewWithMarket(Catalogue, Save, seed: 4);
        await HireFighter(game);
        long balance = game.GetView().TreasuryKreuzer;
        var ropes = await Buy(game, "market", new("rope", 2));
        Assert.Equal(balance - 360, ropes.View.TreasuryKreuzer);
        Assert.Equal(new[] { "rope", "rope@2" }, ropes.MarketReceipt!.InstanceIds);
        await Buy(game, "market", new("ladder-10", 1));
        game = GameSession.Load(Save);
        int tick = game.GetView().Time.Tick;
        var ladder = Assert.Single(game.GetView().MarketInventory.Where(item => item.ItemId == "ladder-10"));
        var draft = new PartyDraft(["fighter"], [ladder.Item.Id]) { SupplyQuantities = [new("rope", 3)] };
        var preview = game.PreviewParty(draft, "small-site");
        Assert.Null(preview.Error);
        Assert.Equal(180, preview.CostKreuzer);
        Assert.Equal("rope@3", Assert.Single(preview.Purchases).Item.Id);
        Assert.Equal(LoadKind.Oversized, ladder.Item.Load);
        await Commit(game, new StartExpeditionPreparation(tick));
        var departure = await Commit(game, new Dispatch(tick, draft, "small-site", ExpeditionOrder.Explore));
        game = GameSession.Load(Save);
        Assert.False(game.GetView().MarketInventory.Single(item => item.ItemId == "ladder-10").AvailableInTown);
        Assert.Equal(departure.View.Library.Single().DispatchPacking.Single().SupplyIds.ToArray(),
            game.GetView().Library.Single().DispatchPacking.Single().SupplyIds.ToArray());
    }

    [Fact]
    public async Task RejectsWrongSellerMissingQuoteUnaffordableAndEarlyCollectionWithoutSpendingAWatch()
    {
        var game = GameSession.NewWithMarket(Catalogue, Save);
        await Commit(game, new StartTownVisit(0, "market"));
        await Reject(game, new FinishTownVisit(0) { MarketPurchase = new("handcart", 1) });
        await Reject(game, new FinishTownVisit(0) { MarketPurchase = new("instrument", 1) });
        await Reject(game, new FinishTownVisit(0) { MarketPurchase = new("instrument", 1, 59) });
        await Commit(game, new FinishTownVisit(0) { MarketPurchase = new("instrument", 1, 60) });
        await Commit(game, new StartTownVisit(1, "builders-yard"));
        await Reject(game, new FinishTownVisit(1) { MarketPurchase = new("river-galley", 1) });
        await Reject(game, new FinishTownVisit(1) { MarketPurchase = new("handcart", 34) });

        game = GameSession.NewWithMarket(Catalogue, Save, funded: true);
        var cart = (await Buy(game, "builders-yard", new("handcart", 1))).MarketReceipt!;
        game = GameSession.Load(Save);
        await Commit(game, new StartTownVisit(1, "builders-yard"));
        await Reject(game, new FinishTownVisit(1) { MarketCollection = new(cart.PurchaseTick) });
        await Commit(game, new FinishTownVisit(1));
        await PassTo(game, cart.ReadyTick);
        game = GameSession.Load(Save);
        Assert.Empty(game.GetView().MarketInventory);
        await Commit(game, new StartTownVisit(cart.ReadyTick, "builders-yard"));
        var collected = await Commit(game, new FinishTownVisit(cart.ReadyTick) { MarketCollection = new(cart.PurchaseTick) });
        Assert.Equal(cart.ReadyTick + 1, collected.MarketReceipt!.CollectionTick);
        Assert.Equal(239_100, collected.View.TreasuryKreuzer);
        Assert.False(Assert.Single(collected.View.MarketInventory).CanPack);
        await Commit(game, new StartTownVisit(cart.ReadyTick + 1, "builders-yard"));
        await Reject(game, new FinishTownVisit(cart.ReadyTick + 1) { MarketCollection = new(cart.PurchaseTick) });
    }

    private async Task Reject(GameSession game, TownCommand command)
    {
        var before = File.ReadAllBytes(Save);
        var result = await game.CommitAsync(command);
        Assert.False(result.Committed);
        Assert.Equal(command.ExpectedTick, result.View.Time.Tick);
        Assert.Equal(before, File.ReadAllBytes(Save));
    }

    private static async Task HireFighter(GameSession game)
    {
        int tick = game.GetView().Time.Tick;
        await Commit(game, new StartRecruitment(tick));
        Assert.Equal(TownOutcome.Hired, (await Commit(game, new Offer(tick, "fighter", OfferTerms.Improved))).Outcome);
        await Commit(game, new FinishRecruitment(tick));
    }

    private static async Task<CommandResult> Buy(GameSession game, string seller, MarketPurchaseRequest order)
    {
        int tick = game.GetView().Time.Tick;
        await Commit(game, new StartTownVisit(tick, seller));
        return await Commit(game, new FinishTownVisit(tick) { MarketPurchase = order });
    }

    private static async Task PassTo(GameSession game, int tick)
    {
        while (game.GetView().Time.Tick < tick) await Commit(game, new Pass(game.GetView().Time.Tick));
    }

    private static async Task<CommandResult> Commit(GameSession game, TownCommand command)
    {
        var result = await game.CommitAsync(command);
        Assert.True(result.Committed, $"{command}: {result.Error}");
        return result;
    }

    public void Dispose() => directory.Delete(recursive: true);
}
