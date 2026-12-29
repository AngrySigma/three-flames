using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Tavern.Application;
using Tavern.Core.Expeditions;
using Tavern.Core.Town;

namespace Tavern.Game;

public partial class TownScreen
{
    private string? selectedMarketItem;
    private string? marketWearer;
    private int marketQuantity = 1;
    private bool marketOrdersOpen;

    private EquipmentSellerView? MarketSeller(CitySite site) =>
        view.EquipmentSellers.FirstOrDefault(seller => seller.SiteId == site.Id);

    private IEnumerable<MarketPurchaseReceipt> MarketOrders(EquipmentSellerView seller) =>
        view.MarketReceipts.Where(receipt => receipt.SellerId == seller.SiteId && receipt.CollectionTick == null);

    private void ResetMarket()
    {
        smithyType = null;
        marketSearch = "";
        selectedMarketItem = null;
        marketWearer = null;
        marketQuantity = 1;
        marketOrdersOpen = false;
    }

    private void DrawSellerCatalogue(Control details, EquipmentSellerView seller, bool visiting)
    {
        bool smithy = seller.SiteId == "smithy";
        if (smithyType != null)
            ButtonFor(details, "‹  Back to weapon types", () => Change(ResetMarket));
        Gap(details);
        Note(details, FundsLabel);
        var assets = view.MarketInventory.Where(unit => !unit.CanPack).ToLookup(unit => unit.ItemId);
        var inStorage = view.StockQuantities.ToDictionary(supply => supply.SupplyId, supply => supply.Quantity);
        var latestReceipt = view.MarketReceipts.Where(receipt => receipt.SellerId == seller.SiteId)
            .MaxBy(receipt => receipt.CollectionTick ?? receipt.PurchaseTick);
        if (latestReceipt != null)
            Note(details, $"Latest receipt · {MarketReceiptNotice(latestReceipt)}");

        DrawSupplySearch(details, marketSearch, text => marketSearch = text, (rows, query) =>
        {
            var matches = seller.Offers.Where(quote =>
            {
                var item = quote.Equipment;
                if (!smithy) return MatchesEquipment(item, query);
                var type = SmithyType(item.Id);
                return (smithyType == null || smithyType == type) &&
                    (MatchesEquipment(item, query) || TypeName(type).Contains(query, StringComparison.OrdinalIgnoreCase));
            })
                .OrderBy(quote => quote.Equipment.Name).ToArray();
            if (matches.Length == 0) Note(rows, "No matching items.");
            if (smithy && smithyType == null) matches = DrawWeaponGroups(rows, seller, matches);
            if (selectedMarketItem != null && !matches.Any(q => q.Equipment.Id == selectedMarketItem)
                && view.ActiveTownVisit is { } site)
            {
                // Search updates only the rows. Close a now-hidden quote without
                // rebuilding the search field and losing its keyboard focus.
                selectedMarketItem = null;
                Clear(center);
                DrawVisitBackdrop(site);
            }
            foreach (var quote in matches)
            {
                var item = quote.Equipment;
                string title = $"{item.Name} · {EquipmentPrice(item, compact: true)}";
                string stock = item.CanPack ? TavernStock(inStorage.GetValueOrDefault(item.Id))
                    : assets[item.Id].Count() switch
                    {
                        0 => "No town assets owned",
                        1 => "1 town asset owned",
                        int count => $"{count} town assets owned"
                    };
                if (!visiting)
                {
                    var panel = new PanelContainer();
                    panel.AddThemeStyleboxOverride("panel", Frame(new("#301e16ee"), Brass, 1, 4));
                    rows.AddChild(panel);
                    var card = Column(3);
                    panel.AddChild(card);
                    RowTitle(card, title);
                    Note(card, stock);
                    continue;
                }
                var button = ButtonFor(rows, $"{title}\n{stock}", () => Change(() =>
                {
                    selectedMarketItem = item.Id;
                    marketQuantity = 1;
                    marketWearer = null;
                }), item.Id == selectedMarketItem);
                button.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            }
        }, placeholder: smithy ? "Find a weapon or type" : "Find supplies");

        if (visiting && seller.Offers.FirstOrDefault(quote => quote.Equipment.Id == selectedMarketItem) is { } selected)
            DrawMarketPurchase(selected);
    }

    private static string TavernStock(int count) =>
        count == 0 ? "None in tavern stores" : $"{count} in tavern stores";

    private static bool MatchesEquipment(MarketEquipment item, string query) =>
        item.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        item.Id.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        item.Category.Contains(query, StringComparison.OrdinalIgnoreCase);

    private static string EquipmentPrice(MarketEquipment item, bool compact = false) =>
        $"{(item.CityPriceIsMinimum ? "From " : "")}{MoneyText.FromKreuzer(item.CityPriceKreuzer, compact)}";

    private void DrawMarketPurchase(EquipmentQuote quote)
    {
        var item = quote.Equipment;
        bool commission = item.PurchaseKind == MarketPurchaseKind.Commission;
        var sheet = Sheet(item.Name, $"{Words(item.Category)} · {(commission ? "Commission" : "In stock")}", close: false,
            icon: ItemIcon(item.Id, 150));
        ButtonFor(sheet, "‹  Back to list", () => Change(() => selectedMarketItem = null), paper: true);
        Note(sheet, $"{EquipmentPrice(item)} · {item.Unit}", true);
        Note(sheet, item.CanPack ? $"Packable · {Words(item.Load)} load" : "Town asset", true);
        if (commission) Note(sheet, $"Ready {SterzingMarketState.CommissionWatches} watches after placing the order.", true);
        string credit = view.SpendableKreuzer > view.TreasuryKreuzer ? " including remaining credit" : "";
        Note(sheet, $"Can afford up to {quote.AffordableQuantity}{credit}.", true);

        var quantity = new HBoxContainer();
        sheet.AddChild(quantity);
        QuantityButton(quantity, "−", () => Change(() => marketQuantity--), marketQuantity <= 1).TooltipText = "Buy one less";
        var count = Text($"Quantity {marketQuantity}", 19, Ink, align: HorizontalAlignment.Center);
        count.CustomMinimumSize = new Vector2(130, 0);
        quantity.AddChild(count);
        QuantityButton(quantity, "+", () => Change(() => marketQuantity++),
            marketQuantity >= quote.AffordableQuantity).TooltipText = "Buy one more";
        Note(sheet, $"Total · {MoneyText.FromKreuzer((long)marketQuantity * item.CityPriceKreuzer)}", true);

        if (commission && item.Category == "armour")
        {
            RowTitle(sheet, "Fit for", true);
            foreach (var hire in view.Roster.Where(hire => hire.Status == Whereabouts.InTown &&
                hire.Condition is { Mobile: true }))
                ButtonFor(sheet, DisplayName(hire.Person), () => Change(() => marketWearer = hire.Person.Id),
                    marketWearer == hire.Person.Id, paper: true);
        }

        var purchase = new FinishTownVisit(view.Time.Tick)
        {
            Conversation = conversationHeld,
            MarketPurchase = new(item.Id, marketQuantity, item.CityPriceKreuzer, marketWearer)
        };
        string? error = session.Validate(purchase);
        if (error != null) Note(sheet, error, true);
        var site = view.ActiveTownVisit;
        ButtonFor(sheet, commission ? "Order and finish visit" : "Buy and finish visit",
            async () => await Submit(purchase, () => Navigate(Place.City, inspectSite: site)), paper: true,
            emphasized: true, disabled: error != null);
    }

    private void DrawMarketOrders(Control details, EquipmentSellerView seller)
    {
        RowTitle(details, "Outstanding orders");
        foreach (var receipt in MarketOrders(seller))
        {
            var quote = seller.Offers.Single(quote => quote.Equipment.Id == receipt.ItemId);
            RowTitle(details, $"{receipt.Quantity} × {quote.Equipment.Name}");
            if (receipt.AdventurerId is { } wearer) Note(details, $"Fitted for {NameOf(wearer)}");
            if (view.Time.Tick < receipt.ReadyTick)
            {
                Note(details, $"Paid · Ready {Date(receipt.ReadyTick)}");
                continue;
            }
            var site = view.ActiveTownVisit;
            ButtonFor(details, "Collect and finish visit", async () =>
                await Submit(new FinishTownVisit(view.Time.Tick) { MarketCollection = new(receipt.PurchaseTick), Conversation = conversationHeld },
                    () => Navigate(Place.City, inspectSite: site)), emphasized: true);
        }
    }

    private string MarketReceiptNotice(MarketPurchaseReceipt receipt)
    {
        string name = view.EquipmentSellers.SelectMany(seller => seller.Offers)
            .FirstOrDefault(quote => quote.Equipment.Id == receipt.ItemId)?.Equipment.Name ?? Words(receipt.ItemId);
        if (receipt.CollectionTick == null)
            return $"Ordered {receipt.Quantity} × {name} for {MoneyText.FromKreuzer(receipt.CostKreuzer)} · Ready {Date(receipt.ReadyTick)}";
        if (receipt.CollectionTick != receipt.PurchaseTick) return $"Collected {receipt.Quantity} × {name}.";
        return $"Bought {receipt.Quantity} × {name} for {MoneyText.FromKreuzer(receipt.CostKreuzer)}.";
    }
}
