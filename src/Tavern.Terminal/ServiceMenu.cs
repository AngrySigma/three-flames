using System.Collections.Generic;
using System.Linq;
using Tavern.Application;
using Tavern.Core.Town;
using static Tavern.Application.MoneyText;

namespace Tavern.Terminal;

internal static class ServiceMenu
{
    internal static IEnumerable<string> Details(TavernView view)
    {
        if (view.Services is not { } services) yield break;
        yield return $"Inn · {services.Beds} beds · {services.WatchesWorkedToday} watches worked today";
        foreach (var order in services.Offers.Where(o => o.OrderedTick != null))
        {
            string status = order.CompletionTick > view.Time.Tick ? $"due at tick {order.CompletionTick}" : "complete";
            yield return $"{order.Offer.Name} · {FromSechser(order.PriceSilver)} paid · {status}";
        }
        foreach (var day in services.Appointments)
            yield return $"Treatment · {Program.MemberLabel(view, day.PatientId)} · tick {day.StartTick} · {FromSechser(day.PriceSilver)}";
    }

    internal static IEnumerable<(string Label, TownCommand Command)> Choices(TavernView view, bool includeSellers = true)
    {
        if (view.Services is not { } services) yield break;
        int tick = view.Time.Tick;
        if (view.Activity == TownActivity.Town)
        {
            yield return ($"Run the inn · 1 watch · {FromSechser(TownServices.WorkSilver)} at dawn", new RunInn(tick));
            foreach (var site in services.Offers.Select(o => o.Offer.SiteId).Distinct())
            {
                if (!includeSellers && view.EquipmentSellers.Any(s => s.SiteId == site)) continue;
                yield return ($"Visit {MarketMenu.SellerName(view, site)} · 1 watch", new StartTownVisit(tick, site));
            }
            yield break;
        }
        if (view.ActiveTownVisit is not { } visit) yield break;
        foreach (var quote in services.Offers.Where(q => q.Offer.SiteId == visit.Id && q.OrderedTick == null))
        {
            var offer = quote.Offer;
            if (offer.Service == TownService.Treatment)
            {
                foreach (string id in services.EligiblePatients)
                    yield return ($"Treat {Program.MemberLabel(view, id)} for one day from tick {services.TreatmentStartTick} · {FromSechser(quote.PriceSilver)} · finish visit",
                        new FinishTownVisit(tick) { Service = new(TownService.Treatment) { Patients = [id], Days = 1 } });
                continue;
            }
            string benefit = offer.ResearchValue > 0 ? $"+{FromSechser(offer.ResearchValue)} library value" :
                $"+{FromSechser(offer.DailyIncome - offer.DailyCost)}/day";
            if (offer.Beds > 0) benefit += $" · +{offer.Beds} beds";
            yield return ($"{offer.Name} · {FromSechser(quote.PriceSilver)} · {benefit} · ready tick {tick + 1L + offer.LeadWatches} · finish visit",
                new FinishTownVisit(tick) { Service = new(offer.Service) });
        }
    }
}
