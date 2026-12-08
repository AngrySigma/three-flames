using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Simulation;

namespace Tavern.Core.Town;

public sealed record MarketOffer(Item Item, int PriceKreuzer);
public sealed record ContractExtension(string MemberId, int PriceSechser);

public static class PlaytestEconomy
{
    public const int KreuzerPerSechser = 60;
    public const int WeekWatches = 28;
    public const int StartingSechser = 500;

    // One physical instance of each neutral fixture supply.
    private static readonly ImmutableArray<MarketOffer> Offers =
    [
        new(TownFixtures.Supplies.Single(i => i.Id == "rope"), 180),
        new(TownFixtures.Supplies.Single(i => i.Id == "torch"), 5),
        new(TownFixtures.Supplies.Single(i => i.Id == "rations"), 60),
        new(TownFixtures.Supplies.Single(i => i.Id == "lantern"), 180),
        new(TownFixtures.Supplies.Single(i => i.Id == "pole"), 60)
    ];

    public static ImmutableArray<MarketOffer> Available(TownState state) => !state.FirstPlayable ? [] :
        Offers.Where(o => !state.PurchasedSupplies.Contains(o.Item.Id)).ToImmutableArray();

    public static bool IsMarketItem(string id) => Offers.Any(o => o.Item.Id == id);

    public static int WeeklyPay(string id, OfferTerms terms) =>
        TownFixtures.FindApplicant(id)!.Role == FormationRole.Support
            ? terms == OfferTerms.Standard ? 8 : 12
            : terms == OfferTerms.Standard ? 25 : 50;

    public static TownState PayWeek(TownState state, string id, int fromTick)
    {
        var agreement = state.Negotiations[id];
        int cost = WeeklyPay(id, agreement.Terms);
        var updated = state with
        {
            Negotiations = state.Negotiations.SetItem(id, agreement with { PaidThroughTick = checked(fromTick + WeekWatches) })
        };
        if (agreement.Pay.Shares != 0)
            return updated with { TownCostsKreuzer = checked(updated.TownCostsKreuzer + cost * KreuzerPerSechser) };
        return updated with { WagesPaid = updated.WagesPaid.SetItem(id, updated.WagesPaid.GetValueOrDefault(id) + cost) };
    }

    public static TownState CommitDispatch(TownState state, PartyPreview preview)
    {
        foreach (var extension in preview.ContractExtensions)
        {
            var agreement = state.Negotiations[extension.MemberId];
            state = PayWeek(state, extension.MemberId, Math.Max(state.Tick, agreement.PaidThroughTick ?? state.Tick));
        }
        return state with
        {
            PurchasedSupplies = state.PurchasedSupplies.AddRange(preview.Purchases.Select(p => p.Item.Id)),
            TownCostsKreuzer = checked(state.TownCostsKreuzer + preview.Purchases.Sum(p => p.PriceKreuzer))
        };
    }
}
