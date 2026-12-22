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
        marketSearch = "";
        selectedMarketItem = null;
        marketWearer = null;
        marketQuantity = 1;
        marketOrdersOpen = false;
    }

    private void DrawSellerCatalogue(Control details, EquipmentSellerView seller, bool visiting)
    {
        Gap(details);
        Note(details, $"Available funds · {view.TreasuryKreuzer} kr");
        var owned = view.MarketInventory.ToLookup(unit => unit.ItemId);
        var inStorage = view.StockQuantities.ToDictionary(supply => supply.SupplyId, supply => supply.Quantity);
        var latestReceipt = view.MarketReceipts.LastOrDefault(receipt => receipt.SellerId == seller.SiteId);
        if (latestReceipt != null)
            Note(details, $"Latest receipt · {MarketReceiptNotice(latestReceipt)}");

        DrawSupplySearch(details, marketSearch, text => marketSearch = text, (rows, query) =>
        {
            var matches = seller.Offers.Where(quote => MatchesEquipment(quote.Equipment, query))
                .OrderBy(quote => quote.Equipment.Name).ToArray();
            if (matches.Length == 0) Note(rows, "No supplies match your search.");
            foreach (var quote in matches)
            {
                var item = quote.Equipment;
                string price = EquipmentPrice(item);
                if (visiting)
                    ButtonFor(rows, $"{item.Name} · {price}", () => Change(() =>
                    {
                        selectedMarketItem = item.Id;
                        marketQuantity = 1;
                        marketWearer = null;
                    }), item.Id == selectedMarketItem);
                else RowTitle(rows, $"{item.Name} · {price}");
                int count = item.CanPack ? inStorage.GetValueOrDefault(item.Id, owned[item.Id].Count(unit => unit.AvailableInTown))
                    : owned[item.Id].Count();
                Note(rows, $"{count} in town · Can afford {quote.AffordableQuantity}");
            }
        });

        if (visiting && seller.Offers.FirstOrDefault(quote => quote.Equipment.Id == selectedMarketItem) is { } selected)
            DrawMarketPurchase(selected);
    }

    private static bool MatchesEquipment(MarketEquipment item, string query) =>
        item.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        item.Id.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        item.Category.Contains(query, StringComparison.OrdinalIgnoreCase);

    private static string EquipmentPrice(MarketEquipment item) =>
        $"{(item.CityPriceIsMinimum ? "From " : "")}{item.CityPriceKreuzer} kr";

    private void DrawMarketPurchase(EquipmentQuote quote)
    {
        var item = quote.Equipment;
        bool commission = item.PurchaseKind == MarketPurchaseKind.Commission;
        var sheet = Sheet(item.Name, $"{Words(item.Category)} · {(commission ? "Commission" : "In stock")}", close: false,
            icon: ItemIcon(item.Id, 150));
        ButtonFor(sheet, "‹  Close", () => Change(() => selectedMarketItem = null), paper: true);
        Note(sheet, $"{EquipmentPrice(item)} · {item.Unit}", true);
        Note(sheet, item.CanPack ? $"Packable · {Words(item.Load)} load" : "Town asset", true);
        if (commission) Note(sheet, $"Ready {SterzingMarketState.CommissionWatches} watches after placing the order.", true);

        var quantity = new HBoxContainer();
        sheet.AddChild(quantity);
        QuantityButton(quantity, "−", () => Change(() => marketQuantity--), marketQuantity <= 1).TooltipText = "Buy one less";
        var count = Text($"Quantity {marketQuantity}", 19, Ink, align: HorizontalAlignment.Center);
        count.CustomMinimumSize = new Vector2(130, 0);
        quantity.AddChild(count);
        QuantityButton(quantity, "+", () => Change(() => marketQuantity++),
            marketQuantity >= quote.AffordableQuantity).TooltipText = "Buy one more";
        Note(sheet, $"Total · {(long)marketQuantity * item.CityPriceKreuzer} kr", true);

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
            return $"Ordered {receipt.Quantity} × {name} for {receipt.CostKreuzer} kr · Ready {Date(receipt.ReadyTick)}";
        if (receipt.CollectionTick != receipt.PurchaseTick) return $"Collected {receipt.Quantity} × {name}.";
        return $"Bought {receipt.Quantity} × {name} for {receipt.CostKreuzer} kr.";
    }
}
