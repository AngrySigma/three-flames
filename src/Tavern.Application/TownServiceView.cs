using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Simulation;
using Tavern.Core.Town;

namespace Tavern.Application;

public sealed record ServiceQuote(ServiceOffer Offer, int PriceSilver, int? OrderedTick, int? CompletionTick);

public sealed record TownServiceView(int Beds, int WatchesWorkedToday, int? LastWorkTick,
    ImmutableArray<ServiceQuote> Offers, ImmutableDictionary<string, int> Discounts,
    ImmutableArray<string> EligiblePatients, ImmutableArray<TreatmentDay> Appointments, long TreatmentStartTick)
{
    internal static TownServiceView? Project(TownState town)
    {
        if (!town.FirstPlayable) return null;
        var discounts = CitySite.Sterzing.Where(site => site.WatchCost == 1)
            .ToImmutableDictionary(site => site.Id, site => TownServices.Discount(town, site.Id));
        var offers = TownServices.Catalogue.Select(offer =>
        {
            var receipt = offer.Service == TownService.Treatment ? null :
                town.TownReceipts.FirstOrDefault(r => r.Order?.Service == offer.Service);
            return new ServiceQuote(offer, receipt?.UnitSilver ?? TownServices.Quote(offer.Silver, discounts[offer.SiteId]),
                receipt?.Tick, receipt?.Tick + offer.LeadWatches);
        });
        return new(TownServices.Beds(town), TownServices.WorkToday(town),
            town.TownReceipts.LastOrDefault(r => r.SiteId == "tavern")?.Tick,
            [.. offers], discounts, [.. town.Negotiations.Keys.Where(id => TownServices.Eligible(town, id))],
            [.. TownServices.Treatment(town).Where(day => day.EndTick > town.Tick)],
            TownServices.TreatmentStart(town.Tick));
    }
}
