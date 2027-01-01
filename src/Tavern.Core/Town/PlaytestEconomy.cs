using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Linq;
using Tavern.Core.Content;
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

internal sealed record DiscountTier(int Points, int Percent);

internal sealed record EconomySettings(int StartingSechser, int WorkSechser, int StartingBeds,
    int MaxTreatmentDays, int CommissionWatches, ImmutableArray<DiscountTier> Discounts)
{
    private const string Path = "balance/economy.json";
    internal static EconomySettings Current { get; } = Load();

    private static EconomySettings Load()
    {
        var data = GameData.Read<EconomySettings>(Path);
        data.Validate();
        return data;
    }

    internal void Validate()
    {
        if (!PlaytestEconomy.ValidStartingGrant(StartingSechser) ||
            WorkSechser <= 0 || StartingBeds <= 0 || MaxTreatmentDays is <= 0 or > int.MaxValue / 4 ||
            CommissionWatches is <= 0 or int.MaxValue || Discounts.IsDefault)
            throw new InvalidDataException($"{Path} requires positive amounts, valid durations and a discounts array.");
        int points = 0, percent = 0;
        foreach (var tier in Discounts)
        {
            if (tier == null || tier.Points <= points || tier.Percent <= percent || tier.Percent >= 100)
                throw new InvalidDataException($"{Path} requires increasing positive thresholds and increasing discounts below 100%.");
            (points, percent) = (tier.Points, tier.Percent);
        }
    }

    internal int DiscountAt(int points) => Discounts.LastOrDefault(t => t.Points <= points)?.Percent ?? 0;
}

public static class PlaytestEconomy
{
    public const int KreuzerPerSechser = 60;
    public const int SechserPerGulden = 10;
    public const int WeekWatches = 28;
    public static bool ValidStartingGrant(int sechser) => sechser is > 0 and <= int.MaxValue / KreuzerPerSechser;
    public static int StartingSechser => EconomySettings.Current.StartingSechser;
    public const int LegacyStartingSechser = 500;

    // Stable preparation IDs, order and historical prices for games without a catalogue.
    // In a market campaign the saved city price applies to both purchase paths.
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

    private static int ListPrice(TownState state, MarketOffer offer) =>
        state.Market == null ? offer.PriceKreuzer :
            state.Market.Catalogue.Items.First(item => item.Id == offer.Item.Id).CityPriceKreuzer;

    private static MarketOffer NextOffer(TownState state, MarketOffer offer)
    {
        int price = TownServices.Quote(ListPrice(state, offer), TownServices.Discount(state, "market"));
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

    // Price check for the original fixture without a market. Campaigns use ValidReceipt.
    public static bool ValidPurchase(SupplyPurchase? purchase) => purchase is { Quantity: > 0 } &&
        Offers.Any(offer => offer.SupplyId == purchase.SupplyId && offer.PriceKreuzer == purchase.UnitPriceKreuzer);

    // Previous builds charged the list price on departure, even for trusted customers.
    public static bool ValidReceipt(TownState state, int departure, SupplyPurchase? purchase)
    {
        if (purchase is not { Quantity: > 0 } ||
            Offers.FirstOrDefault(o => o.SupplyId == purchase.SupplyId) is not { } offer) return false;
        int price = ListPrice(state, offer);
        return purchase.UnitPriceKreuzer == price ||
            purchase.UnitPriceKreuzer == TownServices.Quote(price, TownServices.Discount(state, "market", departure));
    }

    internal sealed record Pay(int Standard, int Improved);
    private const string RatesPath = "balance/weekly-pay.json";
    private static readonly ImmutableDictionary<HireKind, Pay> Rates =
        ReadRates(GameData.Read<Dictionary<string, Pay>>(RatesPath));

    internal static ImmutableDictionary<HireKind, Pay> ReadRates(Dictionary<string, Pay> rows)
    {
        var rates = ImmutableDictionary.CreateBuilder<HireKind, Pay>();
        foreach (var kind in Enum.GetValues<HireKind>())
        {
            if (!rows.TryGetValue(kind.ToString(), out var pay) || pay == null ||
                pay.Standard <= 0 || pay.Improved < pay.Standard || pay.Improved > int.MaxValue / KreuzerPerSechser)
                throw new InvalidDataException($"{RatesPath} needs valid standard and improved weekly pay for {kind}.");
            rates.Add(kind, pay);
        }
        if (rows.Count != rates.Count) throw new InvalidDataException($"{RatesPath} contains an unknown hire kind.");
        return rates.ToImmutable();
    }

    public static int WeeklyPay(Adventurer person, OfferTerms terms)
    {
        var pay = Rates[person.Kind];
        return terms == OfferTerms.Standard ? pay.Standard : pay.Improved;
    }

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
