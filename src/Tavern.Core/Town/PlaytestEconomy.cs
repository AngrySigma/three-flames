using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using Tavern.Core.Simulation;

namespace Tavern.Core.Town;

public sealed record MarketOffer(Item Item, int PriceKreuzer)
{
    public string SupplyId => PlaytestEconomy.SupplyKind(Item.Id);
    public int AffordableQuantity { get; init; }
}
public sealed record SupplyQuantity(string SupplyId, int Quantity);
public sealed record SupplyPurchase(string SupplyId, int Quantity, int UnitPriceKreuzer)
{
    public long CostKreuzer => (long)Quantity * UnitPriceKreuzer;
}
public sealed record ContractExtension(string MemberId, int PriceSechser);

public static class PlaytestEconomy
{
    public const int KreuzerPerSechser = 60;
    public const int SechserPerGulden = 10;
    public const int WeekWatches = 28;
    // Provisional campaign purse. Review after balancing the opening watches.
    public const int StartingSechser = 150;
    public const int LegacyStartingSechser = 500;

    internal static readonly ImmutableArray<MarketOffer> Offers =
    [
        new(TownFixtures.Supplies.Single(i => i.Id == "rope"), 180),
        new(TownFixtures.Supplies.Single(i => i.Id == "torch"), 5),
        new(TownFixtures.Supplies.Single(i => i.Id == "rations"), 60),
        new(TownFixtures.Supplies.Single(i => i.Id == "lantern"), 180),
        new(TownFixtures.Supplies.Single(i => i.Id == "pole"), 60),
        new(new Item("lamp-oil", "Flask of lamp oil", LoadKind.Ordinary), 25)
    ];

    public static ImmutableArray<MarketOffer> Available(TownState state) => !state.FirstPlayable ? [] :
        Offers.Select(o => NextOffer(state, o)).ToImmutableArray();

    private static MarketOffer NextOffer(TownState state, MarketOffer offer)
    {
        int price = TownServices.Quote(offer.PriceKreuzer, TownServices.Discount(state, "market"));
        int serial = state.PurchasedSupplies.Count(id => SupplyKind(id) == offer.SupplyId) + 1;
        return offer with
        {
            Item = AtSerial(offer.Item, serial),
            PriceKreuzer = price,
            AffordableQuantity = (int)Math.Clamp(state.SpendableKreuzer() / price, 0, int.MaxValue)
        };
    }

    internal static ImmutableArray<MarketOffer> Quote(MarketOffer first, int quantity)
    {
        int serial = Serial(first.Item.Id);
        return [.. Enumerable.Range(serial, quantity).Select(n => first with { Item = AtSerial(first.Item, n) })];
    }

    public static Item? FindSupply(string id)
    {
        if (SterzingMarketState.IsMarketInstance(id)) return null;
        string kind = SupplyKind(id);
        var template = Offers.FirstOrDefault(o => o.Item.Id == kind)?.Item ??
            TownFixtures.Supplies.FirstOrDefault(item => item.Id == kind);
        return template == null ? null : template with { Id = id };
    }

    public static string SupplyKind(string id)
    {
        if (SterzingMarketState.IsMarketInstance(id)) return SterzingMarketState.InstanceKind(id);
        int separator = id.IndexOf('@');
        if (separator <= 0 || Serial(id) <= 1) return id;
        string kind = id[..separator];
        return Offers.Any(o => o.Item.Id == kind) ? kind : id;
    }

    public static ImmutableArray<SupplyQuantity> CountSupplies(IEnumerable<string> ids) => [..
        ids.GroupBy(SupplyKind).Select(group => new SupplyQuantity(group.Key, group.Count()))];

    private static int Serial(string id)
    {
        int separator = id.IndexOf('@');
        if (separator < 0) return 1;
        var suffix = id.AsSpan(separator + 1);
        return suffix.Length > 0 && suffix[0] != '0' &&
            int.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out int serial) ? serial : 0;
    }

    private static Item AtSerial(Item item, int serial) => item with
        { Id = serial == 1 ? SupplyKind(item.Id) : SupplyKind(item.Id) + "@" + serial.ToString(CultureInfo.InvariantCulture) };

    public static bool ValidPurchasedSupplies(ImmutableArray<string> ids)
    {
        if (ids.IsDefault || ids.Any(id => id == null || SterzingMarketState.IsMarketInstance(id)) ||
            ids.Distinct().Count() != ids.Length) return false;
        return ids.GroupBy(SupplyKind).All(group => Offers.Any(o => o.Item.Id == group.Key) &&
            group.Select(Serial).Order().SequenceEqual(Enumerable.Range(1, group.Count())));
    }

    public static bool ValidPurchase(SupplyPurchase? purchase) => purchase is { Quantity: > 0 } &&
        Offers.Any(offer => offer.SupplyId == purchase.SupplyId && offer.PriceKreuzer == purchase.UnitPriceKreuzer);

    // Previous builds charged the list price on departure, even for trusted customers.
    public static bool ValidReceipt(TownState state, int departure, SupplyPurchase? purchase) =>
        ValidPurchase(purchase) || purchase is { Quantity: > 0 } &&
        Offers.Any(offer => offer.SupplyId == purchase.SupplyId && purchase.UnitPriceKreuzer ==
            TownServices.Quote(offer.PriceKreuzer, TownServices.Discount(state, "market", departure)));

    public static int WeeklyPay(Adventurer person, OfferTerms terms) => (person.Kind, terms) switch
    {
        (HireKind.Linkboy, OfferTerms.Standard) => 8,
        (HireKind.Linkboy, _) => 12,
        (HireKind.Labourer, OfferTerms.Standard) => 10,
        (HireKind.Labourer, _) => 15,
        (HireKind.Infantry, OfferTerms.Standard) => 19,
        (HireKind.Infantry, _) => 29,
        (HireKind.Marksman, OfferTerms.Standard) => 30,
        (HireKind.Marksman, _) => 45,
        (HireKind.Polearm, OfferTerms.Standard) => 25,
        (HireKind.Polearm, _) => 38,
        (_, OfferTerms.Standard) => 25,
        _ => 50
    };

    public static TownState PayWeek(TownState state, string id, int fromTick)
    {
        var agreement = state.Negotiations[id];
        var person = state.Applicant(id)!;
        int cost = WeeklyPay(person, agreement.Terms);
        var updated = state with
        {
            Negotiations = state.Negotiations.SetItem(id, agreement with
                { PaidThroughTick = (int)Math.Min(int.MaxValue, (long)fromTick + WeekWatches) })
        };
        if (!Retainers.IsRetainer(person))
            return updated with { TownCostsKreuzer = checked(updated.TownCostsKreuzer + cost * KreuzerPerSechser) };
        return updated with { WagesPaid = updated.WagesPaid.SetItem(id, updated.WagesPaid.GetValueOrDefault(id) + cost) };
    }

    public static TownState CommitDispatch(TownState state, PartyPreview preview)
    {
        foreach (var extension in preview.ContractExtensions)
        {
            var agreement = state.Negotiations[extension.MemberId];
            state = PayWeek(state, extension.MemberId, agreement.PaidThroughTick ?? state.Tick);
        }
        return state with
        {
            PurchasedSupplies = state.PurchasedSupplies.AddRange(preview.Purchases.Select(p => p.Item.Id)),
            TownCostsKreuzer = checked(state.TownCostsKreuzer + preview.Purchases.Sum(p => (long)p.PriceKreuzer))
        };
    }
}
