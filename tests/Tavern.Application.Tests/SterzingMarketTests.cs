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

    [Fact]
    public async Task AutomaticPurchasesUseTheCurrentDiscountAndKeepTheHistoricalPrice()
    {
        var game = GameSession.NewWithMarket(Catalogue, Save);
        await HireFighter(game);
        for (int tick = 1; tick <= 2; tick++)
        {
            await Commit(game, new StartTownVisit(tick, "market"));
            await Commit(game, new FinishTownVisit(tick) { Conversation = true });
        }
        var quote = game.GetView().EquipmentSellers.SelectMany(s => s.Offers).Single(o => o.Equipment.Id == "rope");
        Assert.Equal(171, quote.Equipment.CityPriceKreuzer);
        var party = new PartyDraft(["fighter"], []) { SupplyQuantities = [new("rope", 2)] };
        var balance = game.GetView().TreasuryKreuzer;
        Assert.Equal(342, game.PreviewParty(party, "small-site").CostKreuzer);
        await Commit(game, new StartExpeditionPreparation(3));
        await Commit(game, new Dispatch(3, party, "small-site", ExpeditionOrder.Explore));
        Assert.Equal(balance - 342, game.GetView().TreasuryKreuzer);
        await Commit(game, new StartTownVisit(4, "market"));
        await Commit(game, new FinishTownVisit(4) { Conversation = true });
        var loaded = GameSession.Load(Save).GetView();
        Assert.Equal(162, loaded.MarketSupplies.Single(o => o.SupplyId == "rope").PriceKreuzer);
        Assert.Equal(171, Assert.Single(loaded.Library.Single().SupplyPurchases).UnitPriceKreuzer);
    }

    [Fact]
    public async Task FittedArmourStaysWithItsWearerAndStopsAnActualBite()
    {
        var game = GameSession.NewBundledCampaign(Save, seed: 10);
        await Commit(game, new StartRecruitment(0));
        foreach (var cleric in game.GetView().Applicants.Where(a => a.Person.Class == "Cleric"))
            await Commit(game, new Offer(0, cleric.Person.Id, OfferTerms.Improved));
        await Commit(game, new FinishRecruitment(0));
        const string wearer = "recruit-4";
        await Buy(game, "armory", new("jack-chains", 1, 1200, wearer));
        await PassTo(game, 6);
        await Commit(game, new StartTownVisit(6, "armory"));
        await Commit(game, new FinishTownVisit(6) { MarketCollection = new(2) });
        string id = Assert.Single(game.GetView().Stock).Id;
        var comparison = Path.Combine(directory.FullName, "comparison.json");
        File.Copy(Save, comparison);
        var loaded = GameSession.Load(comparison);
        const string site = "thuins-old-quarry";
        async Task<ReturnReport> Trip(GameSession session, bool wear)
        {
            var draft = new PartyDraft([wearer], wear ? [id, "lantern", "lamp-oil"] : ["lantern", "lamp-oil"]);
            var carrier = Assert.Single(session.PreviewParty(draft, site).Party!.Formation);
            Assert.Equal(wear ? 3 : 0, carrier.Armour.Save);
            Assert.Equal(wear ? id : null, carrier.Armour.Worn?.Id);
            Assert.DoesNotContain(carrier.PackedOnly, i => i.Id == id);
            await Commit(session, new StartExpeditionPreparation(7));
            await Commit(session, new Dispatch(7, draft, site, ExpeditionOrder.Explore));
            Assert.Equal(!wear, Assert.Single(session.GetView().MarketInventory).AvailableInTown);
            await PassTo(session, 11);
            Assert.Single(session.GetView().Stock, i => i.Id == id);
            return Assert.Single(Assert.Single(session.GetView().Library).Reports);
        }
        var unprotected = await Trip(game, false);
        var protectedReport = await Trip(loaded, true);
        Assert.Contains(unprotected.Log, o => o.Action == "DogBite");
        Assert.Contains(protectedReport.Log, o => o.Action == "DogSlain");
        Assert.DoesNotContain(protectedReport.Log, o => o.Action == "DogBite");
        Assert.Single(GameSession.Load(comparison).GetView().Stock, item => item.Id == id);
    }

    [Fact]
    public async Task OnlyTheFittedAdventurerCanWearTheCommissionWhenPackingQuantities()
    {
        var game = GameSession.NewWithMarket(Catalogue, Save, seed: 4, funded: true);
        await Commit(game, new StartRecruitment(0));
        foreach (var id in new[] { "fighter", "cleric" })
            Assert.Equal(TownOutcome.Hired, (await Commit(game, new Offer(0, id, OfferTerms.Improved))).Outcome);
        await Commit(game, new FinishRecruitment(0));
        await Buy(game, "armory", new("brigandine", 1, 7500, "fighter"));
        await PassTo(game, 6);
        await Commit(game, new StartTownVisit(6, "armory"));
        await Commit(game, new FinishTownVisit(6) { MarketCollection = new(2) });
        game = GameSession.Load(Save);
        var piece = Assert.Single(game.GetView().MarketInventory);
        Assert.Equal("fighter", piece.FittedFor);
        var transport = new PartyDraft(["cleric"], [piece.Item.Id]) { SupplyQuantities = [new("rope", 2)] };
        var courier = Assert.Single(game.PreviewParty(transport, "small-site").Party!.Formation);
        Assert.Null(courier.Armour.Worn);
        Assert.Equal(0, courier.Armour.Save);
        Assert.Contains(piece.Item, courier.PackedOnly);
        var both = transport with { MemberIds = ["cleric", "fighter"] };
        var party = game.PreviewParty(both, "small-site").Party!;
        var wearer = party.Formation.Single(c => c.Member.Id == "fighter");
        Assert.Equal(piece.Item, wearer.Armour.Worn);
        Assert.Equal(4, wearer.Armour.Save);
        Assert.DoesNotContain(wearer.EquippedKit, i => i.Load == LoadKind.HeavyArmour);
        Assert.Contains(wearer.PackedOnly, i => i.Load == LoadKind.HeavyArmour);
        Assert.Single(party.Formation.SelectMany(c => c.Supplies), i => i.Id == piece.Item.Id);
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
