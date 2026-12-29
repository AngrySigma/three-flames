using System;
using System.Collections.Generic;
using System.Linq;
using Tavern.Application;
using Tavern.Core.Expeditions;
using Tavern.Core.Town;
using static Tavern.Application.MoneyText;

namespace Tavern.Terminal;

internal static class MarketMenu
{
    internal static string SellerName(TavernView view, string id) =>
        view.CitySites.FirstOrDefault(site => site.Id == id)?.Name ?? id;

    internal static EquipmentSellerView? ActiveSeller(TavernView view) =>
        view.EquipmentSellers.FirstOrDefault(seller => seller.SiteId == view.ActiveTownVisit?.Id);

    internal static string Quote(EquipmentQuote quote)
    {
        var item = quote.Equipment;
        string price = FromKreuzer(item.CityPriceKreuzer);
        if (item.CityPriceIsMinimum) price = $"from {price}";
        string type = item.PurchaseKind == MarketPurchaseKind.Commission ? " · commission" : "";
        return $"{item.Name} · {price} per {item.Unit}{type}";
    }

    internal static bool RequiresWearer(MarketEquipment item) =>
        item is { Category: "armour", PurchaseKind: MarketPurchaseKind.Commission };

    internal static IEnumerable<HireView> Wearers(TavernView view) =>
        view.Roster.Where(hire => hire.Status == Whereabouts.InTown && hire.Condition is { Mobile: true });

    internal static FinishTownVisit Buy(TavernView view, EquipmentQuote quote, int quantity, string? wearer) =>
        new(view.Time.Tick)
        {
            MarketPurchase = new(quote.Equipment.Id, quantity, quote.Equipment.CityPriceKreuzer, wearer)
        };

    internal static FinishTownVisit Collect(TavernView view, int purchaseTick) =>
        new(view.Time.Tick) { MarketCollection = new(purchaseTick) };

    internal static IEnumerable<MarketPurchaseReceipt> Ready(TavernView view, EquipmentSellerView seller) =>
        view.MarketReceipts.Where(r => r.SellerId == seller.SiteId && r.CollectionTick == null && r.ReadyTick <= view.Time.Tick);

    private static string ItemName(TavernView view, MarketPurchaseReceipt receipt) =>
        view.EquipmentSellers.First(seller => seller.SiteId == receipt.SellerId).Offers
            .First(quote => quote.Equipment.Id == receipt.ItemId).Equipment.Name;

    internal static string CollectionLabel(TavernView view, MarketPurchaseReceipt receipt) =>
        $"Collect {ItemName(view, receipt)} ×{receipt.Quantity} · order tick {receipt.PurchaseTick}";

    internal static string Receipt(TavernView view, MarketPurchaseReceipt receipt)
    {
        string delivery = receipt.CollectionTick is int collected
            ? $"received at tick {collected} · {string.Join(", ", receipt.InstanceIds)}"
            : receipt.ReadyTick <= view.Time.Tick ? "ready to collect" : $"ready at tick {receipt.ReadyTick}";
        string wearer = receipt.AdventurerId is string id ? $" · fitted for {Program.MemberLabel(view, id)}" : "";
        return $"{ItemName(view, receipt)} ×{receipt.Quantity} · {FromKreuzer(receipt.CostKreuzer)} · order tick {receipt.PurchaseTick} · {delivery}{wearer}";
    }

    internal static IEnumerable<string> TownDetails(TavernView view)
    {
        foreach (var line in ServiceMenu.Details(view)) yield return line;
        if (!view.MarketInventory.IsEmpty)
        {
            yield return "Equipment inventory";
            foreach (var unit in view.MarketInventory)
            {
                string status = !unit.AvailableInTown ? "unavailable" : unit.CanPack ? "in town stock" : "town asset";
                yield return $"  {unit.Item.Name} ({unit.Item.Id}) · {status}";
            }
        }
        if (!view.MarketReceipts.IsEmpty)
        {
            yield return "Equipment receipts";
            foreach (var receipt in view.MarketReceipts) yield return $"  {Receipt(view, receipt)}";
        }
    }
}
