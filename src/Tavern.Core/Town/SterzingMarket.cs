using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Text.Json.Serialization;
using Tavern.Core.Simulation;

namespace Tavern.Core.Town;

public enum MarketPurchaseKind { Stock, Commission }

public sealed record MarketEquipment(string Id, string Name, string Category, MarketPurchaseKind PurchaseKind,
    string Unit, int CityPriceKreuzer, int? RuralPriceKreuzer, bool CityPriceIsMinimum, bool RuralPriceIsMinimum,
    LoadKind Load)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int MeleeSave { get; init; }
    [JsonIgnore]
    public bool IsFitted => Category == "armour" && PurchaseKind == MarketPurchaseKind.Commission;
    [JsonIgnore]
    public string SellerId => Category switch
    {
        "melee" => "smithy",
        "armour" or "ranged" or "ammunition" or "firearm" or "firearm-accessory" => "armory",
        "vehicle" => "builders-yard",
        _ => "market"
    };

    [JsonIgnore]
    public bool CanPack => Category is not ("animal" or "vehicle");

    internal Item ToItem(string instanceId) => PlaytestEconomy.FindSupply(instanceId) ??
        new Item(instanceId, Name, Load);
}

public sealed record EquipmentCatalogue(int SchemaVersion, ImmutableArray<MarketEquipment> Items)
{
    public bool IsValid()
    {
        if (SchemaVersion != 1 || Items.IsDefaultOrEmpty ||
            Items.Any(item => item == null || !ValidId(item.Id) || string.IsNullOrWhiteSpace(item.Name) ||
                string.IsNullOrWhiteSpace(item.Unit) || item.Category is not ("gear" or "container" or "food" or "armour" or
                    "melee" or "ranged" or "ammunition" or "firearm" or "firearm-accessory" or "animal" or "vehicle" or "curiosity") ||
                item.MeleeSave is < 0 or > 6 || item.CityPriceKreuzer <= 0 || item.RuralPriceKreuzer is <= 0 ||
                (item.RuralPriceKreuzer == null && item.RuralPriceIsMinimum) ||
                !Enum.IsDefined(item.PurchaseKind) || !Enum.IsDefined(item.Load)) ||
            Items.Select(item => item.Id).Distinct(StringComparer.Ordinal).Count() != Items.Length)
            return false;
        // Every preparation offer must match its market counterpart.
        return PlaytestEconomy.Offers.All(offer => Items.Any(item => item.Id == offer.SupplyId &&
            item.SellerId == "market" && item.PurchaseKind == MarketPurchaseKind.Stock &&
            !item.CityPriceIsMinimum && item.CityPriceKreuzer == offer.PriceKreuzer && item.Load == offer.Item.Load));
    }

    private static bool ValidId(string? id) => !string.IsNullOrEmpty(id) && id.Length <= 100 &&
        id[0] is >= 'a' and <= 'z' && id.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');
}

public sealed record MarketPurchaseRequest(string ItemId, int Quantity, int? ConfirmedUnitPriceKreuzer = null,
    string? AdventurerId = null);
public sealed record CollectMarketOrder(int PurchaseTick);
public sealed record MarketPurchaseReceipt(string SellerId, string ItemId, int UnitPriceKreuzer,
    int PurchaseTick, int ReadyTick, int? CollectionTick, ImmutableArray<string> InstanceIds, string? AdventurerId)
{
    [JsonIgnore]
    public int Quantity => InstanceIds.Length;
    [JsonIgnore]
    public long CostKreuzer => (long)UnitPriceKreuzer * Quantity;
}

public sealed record OwnedMarketUnit(string ItemId, Item Item, bool AvailableInTown, bool CanPack)
{
    public string? FittedFor { get; init; }
}
public sealed record SterzingMarketState(EquipmentCatalogue Catalogue, bool Funded,
    ImmutableArray<MarketPurchaseReceipt> Receipts)
{
    public const int FundedStartingKreuzer = 240_000;
    public const int CommissionWatches = 4;

    public string? FittedFor(string instanceId) =>
        IsMarketInstance(instanceId) ? Receipts.FirstOrDefault(r => r.AdventurerId != null &&
            r.CollectionTick != null && r.InstanceIds.Contains(instanceId))?.AdventurerId : null;

    private const string InstancePrefix = "market-";

    public static MarketEquipment Quote(TownState state, MarketEquipment item, int beforeTick = int.MaxValue)
    {
        int discount = TownServices.Discount(state, item.SellerId, beforeTick);
        return discount == 0 ? item : item with { CityPriceKreuzer = TownServices.Quote(item.CityPriceKreuzer, discount) };
    }

    public string? Check(TownState state, MarketPurchaseRequest order)
    {
        var item = Catalogue.Items.FirstOrDefault(entry => entry.Id == order.ItemId);
        if (item == null || item.SellerId != state.ActiveTownVisit) return "This seller does not offer that item.";
        item = Quote(state, item);
        if (order.Quantity <= 0) return "Enter a positive purchase quantity.";
        if ((item.CityPriceIsMinimum || order.ConfirmedUnitPriceKreuzer != null) &&
            order.ConfirmedUnitPriceKreuzer != item.CityPriceKreuzer)
            return "Confirm the current unit price.";
        if (item.IsFitted)
        {
            if (order.AdventurerId is not { } wearer || !state.CanDepart(wearer))
                return "Choose an available adventurer for the armour.";
        }
        else if (order.AdventurerId != null) return "This purchase needs no fitted wearer.";
        if (item.PurchaseKind == MarketPurchaseKind.Commission && state.Tick >= int.MaxValue - CommissionWatches)
            return "The commission cannot be ready before the campaign clock limit.";
        return (long)order.Quantity * item.CityPriceKreuzer > state.SpendableKreuzer()
            ? "The treasury cannot cover this purchase." : null;
    }

    public long CostKreuzer(TownState state, MarketPurchaseRequest order) =>
        (long)order.Quantity * Quote(state, Catalogue.Items.Single(item => item.Id == order.ItemId)).CityPriceKreuzer;

    public TownState Buy(TownState state, MarketPurchaseRequest order)
    {
        var item = Quote(state, Catalogue.Items.Single(entry => entry.Id == order.ItemId));
        var routine = PlaytestEconomy.Available(state).FirstOrDefault(offer => offer.SupplyId == item.Id);
        ImmutableArray<string> ids;
        if (routine != null)
            ids = PlaytestEconomy.Quote(routine, order.Quantity).Select(offer => offer.Item.Id).ToImmutableArray();
        else
        {
            int prior = Receipts.Where(receipt => receipt.ItemId == item.Id).Sum(receipt => receipt.Quantity);
            ids = Enumerable.Range(checked(prior + 1), order.Quantity)
                .Select(serial => InstanceId(item.Id, serial)).ToImmutableArray();
        }
        int tick = checked(state.Tick + 1);
        bool commission = item.PurchaseKind == MarketPurchaseKind.Commission;
        var receipt = new MarketPurchaseReceipt(item.SellerId, item.Id, item.CityPriceKreuzer, tick,
            checked(tick + (commission ? CommissionWatches : 0)), commission ? null : tick, ids, order.AdventurerId);
        return state with
        {
            Market = this with { Receipts = Receipts.Add(receipt) },
            PurchasedSupplies = routine == null ? state.PurchasedSupplies : state.PurchasedSupplies.AddRange(ids),
            TownCostsKreuzer = checked(state.TownCostsKreuzer + receipt.CostKreuzer)
        };
    }

    public string? CheckCollection(TownState state, CollectMarketOrder order)
    {
        var receipt = Receipts.FirstOrDefault(entry => entry.PurchaseTick == order.PurchaseTick);
        if (receipt == null || receipt.SellerId != state.ActiveTownVisit || receipt.CollectionTick != null)
            return "There is no outstanding order at this seller.";
        return state.Tick < receipt.ReadyTick ? "This order is still in progress." : null;
    }

    public TownState Collect(TownState state, CollectMarketOrder order)
    {
        var receipt = Receipts.Single(entry => entry.PurchaseTick == order.PurchaseTick);
        return state with { Market = this with
        {
            Receipts = Receipts.Replace(receipt, receipt with { CollectionTick = checked(state.Tick + 1) })
        } };
    }

    public IEnumerable<Item> PackableStock(int tick) => OwnedOutsideRoutine(tick)
        .Where(unit => unit.Definition.CanPack).Select(unit => unit.Definition.ToItem(unit.InstanceId));

    public ImmutableArray<OwnedMarketUnit> Inventory(TownState state, ImmutableArray<Item> available)
    {
        var availableIds = available.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        var unavailable = state.Expeditions.SelectMany(trip => trip.UsedSupplies).ToHashSet(StringComparer.Ordinal);
        var items = Catalogue.Items.ToDictionary(item => item.Id, StringComparer.Ordinal);
        return [.. Receipts.Where(receipt => receipt.CollectionTick <= state.Tick).SelectMany(receipt =>
        {
            var definition = items[receipt.ItemId];
            return receipt.InstanceIds.Where(id => !unavailable.Contains(id)).Select(id =>
                new OwnedMarketUnit(definition.Id, definition.ToItem(id), !definition.CanPack || availableIds.Contains(id),
                    definition.CanPack) { FittedFor = receipt.AdventurerId });
        })];
    }

    private IEnumerable<(MarketEquipment Definition, string InstanceId)> OwnedOutsideRoutine(int tick)
    {
        var items = Catalogue.Items.ToDictionary(item => item.Id, StringComparer.Ordinal);
        return Receipts.Where(receipt => receipt.CollectionTick <= tick).SelectMany(receipt =>
            receipt.InstanceIds.Where(IsMarketInstance).Select(id => (items[receipt.ItemId], id)));
    }

    public bool IsValid(TownState state)
    {
        if (!state.FirstPlayable || Catalogue == null || !Catalogue.IsValid() || Receipts.IsDefault) return false;
        var items = Catalogue.Items.ToDictionary(item => item.Id, StringComparer.Ordinal);
        var routineIds = state.PurchasedSupplies.ToHashSet(StringComparer.Ordinal);
        var serials = new Dictionary<string, int>(StringComparer.Ordinal);
        var unique = new HashSet<string>(StringComparer.Ordinal);
        int previous = 0;
        bool routineOil = false;
        long cost = 0;
        foreach (var receipt in Receipts)
        {
            if (receipt == null || string.IsNullOrEmpty(receipt.ItemId) ||
                !items.TryGetValue(receipt.ItemId, out var item) || receipt.SellerId != item.SellerId ||
                receipt.UnitPriceKreuzer != Quote(state, item, receipt.PurchaseTick).CityPriceKreuzer || receipt.PurchaseTick <= previous ||
                receipt.PurchaseTick > state.Tick || receipt.InstanceIds.IsDefaultOrEmpty ||
                !ValidDelivery(state, item, receipt) ||
                receipt.CostKreuzer > state.TownCostsKreuzer - cost) return false;
            bool routine = PlaytestEconomy.ValidPurchase(new(item.Id, 1, item.CityPriceKreuzer));
            // Before flasks were sold during preparation, receipts used market-lamp-oil@N.
            // Keep those IDs intact, including in the packing of trips already underway.
            if (item.Id == "lamp-oil" && receipt.InstanceIds[0] is { } first)
            {
                if (!IsMarketInstance(first)) routineOil = true;
                else if (routineOil) return false;
                else routine = false;
            }
            int serial = serials.GetValueOrDefault(item.Id);
            foreach (string id in receipt.InstanceIds)
            {
                if (id == null || !unique.Add(id) || (routine
                    ? !routineIds.Contains(id) || PlaytestEconomy.SupplyKind(id) != item.Id
                    : id != InstanceId(item.Id, ++serial))) return false;
            }
            serials[item.Id] = serial;
            previous = receipt.PurchaseTick;
            cost += receipt.CostKreuzer;
        }
        return true;
    }

    private static bool ValidDelivery(TownState state, MarketEquipment item, MarketPurchaseReceipt receipt)
    {
        if (item.PurchaseKind == MarketPurchaseKind.Stock)
            return receipt.ReadyTick == receipt.PurchaseTick && receipt.CollectionTick == receipt.PurchaseTick &&
                receipt.AdventurerId == null;
        if (item.Category == "armour" ? receipt.AdventurerId is not { } wearer || !state.IsHired(wearer)
            : receipt.AdventurerId != null) return false;
        return receipt.ReadyTick == (long)receipt.PurchaseTick + CommissionWatches &&
            (receipt.CollectionTick == null || receipt.CollectionTick > receipt.ReadyTick && receipt.CollectionTick <= state.Tick);
    }

    public static bool IsMarketInstance(string id) => id.StartsWith(InstancePrefix, StringComparison.Ordinal) &&
        id.Contains('@');

    internal static string InstanceKind(string id) => id[InstancePrefix.Length..id.IndexOf('@')];

    private static string InstanceId(string itemId, int serial) =>
        InstancePrefix + itemId + "@" + serial.ToString(CultureInfo.InvariantCulture);
}
