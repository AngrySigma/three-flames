using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;

namespace Tavern.Core.Town;

public enum TownService { Lodging, Cellar, Principles, Folio, Ale, Treatment }
public sealed record ServiceOrder(TownService Service)
{
    public ImmutableArray<string> Patients { get; init; } = [];
    public int Days { get; init; }
}

public sealed record ServiceOffer(TownService Service, string SiteId, string Name, int Silver, int LeadWatches = 0,
    int Beds = 0, int DailyIncome = 0, int DailyCost = 0, int ResearchValue = 0);

public sealed record TownReceipt(int Tick, string SiteId, bool Conversation, ServiceOrder? Order, int UnitSilver);
public sealed record TreatmentDay(string PatientId, int StartTick, int PriceSilver, int BookingTick)
{
    public int EndTick => StartTick + 4;
}

// All dates on receipts are closing boundaries. Derive recurring payments and completed work
// from the ledger, so neither loading nor reopening a visit can pay a second time.
public static class TownServices
{
    public const int WorkSilver = 10;
    public const int MaxTreatmentDays = 7;

    public static ImmutableArray<ServiceOffer> Catalogue { get; } =
    [
        new(TownService.Lodging, "builders-yard", "Expand lodging", 200, 12, Beds: 2, DailyIncome: 5),
        new(TownService.Cellar, "builders-yard", "Dig a cold cellar", 150, 8, DailyIncome: 3),
        new(TownService.Principles, "book-dealer", "First Principles of Natural Magic", 100, ResearchValue: 100),
        new(TownService.Folio, "book-dealer", "The Sterzing Folio of Conjurations", 900, ResearchValue: 900),
        new(TownService.Ale, "market", "Brewery agreement", 40, DailyIncome: 5, DailyCost: 2),
        new(TownService.Treatment, "doctor", "Book treatment", 28)
    ];

    public static int Discount(TownState town, string siteId, int beforeTick = int.MaxValue)
    {
        int points = town.TownReceipts.Where(r => r.SiteId == siteId && r.Tick < beforeTick)
            .Sum(r => r.Conversation ? 2 : 1);
        return DiscountAt(points);
    }

    private static int DiscountAt(int points) => points >= 6 ? 10 : points >= 3 ? 5 : 0;

    public static int Quote(int price, int discount) => price - (int)((long)price * discount / 100);

    public static int? Due(TownState town, ServiceOffer offer) =>
        town.TownReceipts.FirstOrDefault(r => r.Order?.Service == offer.Service)?.Tick + offer.LeadWatches;

    public static int Beds(TownState town) =>
        4 + Catalogue.Where(o => o.Beds > 0 && Due(town, o) <= town.Tick).Sum(o => o.Beds);

    public static int ResearchValue(TownState town) =>
        Catalogue.Where(o => o.ResearchValue > 0 && Due(town, o) <= town.Tick).Sum(o => o.ResearchValue);

    public static int WorkToday(TownState town) =>
        town.TownReceipts.Count(r => r.SiteId == "tavern" && r.Tick > town.Tick / 4 * 4);

    public static long BalanceSilver(TownState town)
    {
        var (work, income, expenses) = TotalsSilver(town);
        return work + income - expenses;
    }

    internal static (long Work, long Income, long Expenses) TotalsSilver(TownState town)
    {
        if (town.TownReceipts.IsEmpty) return default;
        int dawn = town.Tick / 4 * 4;
        long work = town.TownReceipts.Count(r => r.SiteId == "tavern" && r.Tick <= dawn);
        long income = 0, supplies = 0;
        foreach (var offer in Catalogue)
        {
            if (offer.DailyIncome <= 0 || Due(town, offer) is not int due || due >= dawn) continue;
            long days = dawn / 4 - due / 4;
            income += offer.DailyIncome * days;
            supplies += offer.DailyCost * days;
        }
        long purchases = town.TownReceipts.Where(r => r.Order?.Service != TownService.Treatment)
            .Sum(r => (long)r.UnitSilver);
        long care = Treatment(town).Where(day => day.StartTick <= town.Tick).Sum(day => (long)day.PriceSilver);
        return (work * WorkSilver, income, supplies + purchases + care);
    }

    public static long TreatmentStart(int openingTick) => (openingTick + 3L) / 4 * 4;

    private static bool Dispatched(TownState town, TreatmentDay day, int through) =>
        town.Expeditions.Any(e => e.Entry.DepartureTick > day.BookingTick &&
            e.Entry.DepartureTick <= through && e.Entry.Roster.Contains(day.PatientId));

    public static IEnumerable<TreatmentDay> Treatment(TownState town)
    {
        foreach (var receipt in town.TownReceipts)
        {
            if (receipt.Order is not { Service: TownService.Treatment } order) continue;
            int first = (int)TreatmentStart(receipt.Tick - 1);
            foreach (string id in order.Patients)
                for (int i = 0; i < order.Days; i++)
                {
                    var day = new TreatmentDay(id, first + i * 4, receipt.UnitSilver, receipt.Tick);
                    if (town.Negotiations[id].EndedTick < day.StartTick || Dispatched(town, day, day.StartTick)) break;
                    yield return day;
                }
        }
    }

    public static int Healing(TownState town, string id, int returned) =>
        Treatment(town).Count(day => day.PatientId == id && day.StartTick >= returned &&
            day.EndTick <= town.Tick && !Dispatched(town, day, day.EndTick));

    public static bool Eligible(TownState town, string id) =>
        town.ActiveHire(id) && town.Status(id) == Whereabouts.InTown &&
        town.TownCondition(id) is { Retired: false } health && health.Wounds < health.MaxWounds &&
        !Treatment(town).Any(day => day.PatientId == id && day.EndTick > TreatmentStart(town.Tick));

    private static bool ValidTerms(ServiceOrder order, int tick) =>
        !order.Patients.IsDefault && (order.Service == TownService.Treatment
            ? order.Days is >= 1 and <= MaxTreatmentDays && TreatmentStart(tick) + order.Days * 4 <= int.MaxValue &&
                !order.Patients.IsEmpty && order.Patients.All(id => !string.IsNullOrEmpty(id)) &&
                order.Patients.Distinct().Count() == order.Patients.Length
            : order.Days == 0 && order.Patients.IsEmpty);

    public static string? Check(TownState town, ServiceOrder order)
    {
        var offer = Catalogue.FirstOrDefault(o => o.Service == order.Service);
        if (!town.FirstPlayable || offer == null || town.ActiveTownVisit != offer.SiteId)
            return "This service is unavailable at this site.";
        if (!ValidTerms(order, town.Tick)) return "Check the patients and treatment dates.";
        if (town.Tick >= int.MaxValue - offer.LeadWatches) return "The work would exceed the campaign clock.";
        if (order.Service == TownService.Treatment)
        {
            if (order.Patients.Any(id => !Eligible(town, id))) return "Choose wounded, unbooked patients in town.";
        }
        else if (Due(town, offer) != null) return "This order is already on the books.";
        return town.SpendableKreuzer() < CostKreuzer(town, order)
            ? "The treasury cannot cover this order." : null;
    }

    public static long CostKreuzer(TownState town, ServiceOrder order)
    {
        var offer = Catalogue.Single(o => o.Service == order.Service);
        long price = Quote(offer.Silver, Discount(town, offer.SiteId));
        if (order.Service == TownService.Treatment) price *= (long)order.Days * order.Patients.Length;
        return price * PlaytestEconomy.KreuzerPerSechser;
    }

    public static TownState Record(TownState town, bool conversation, ServiceOrder? order)
    {
        if (!town.FirstPlayable) return town;
        string site = town.ActiveTownVisit ?? "tavern";
        int price = order == null ? 0 : Quote(Catalogue.Single(o => o.Service == order.Service).Silver,
            Discount(town, site));
        return town with { TownReceipts = town.TownReceipts.Add(new(town.Tick + 1, site, conversation, order, price)) };
    }

    public static bool ValidLedger(TownState town)
    {
        if (town.TownReceipts.IsDefault || !town.FirstPlayable && !town.TownReceipts.IsEmpty) return false;
        int last = 0;
        var unique = new HashSet<TownService>();
        var balances = new Dictionary<string, int>();
        foreach (var receipt in town.TownReceipts)
        {
            if (receipt == null || receipt.Tick <= last || receipt.Tick > town.Tick ||
                (receipt.SiteId == "tavern" ? receipt.Conversation : CitySite.Find(receipt.SiteId)?.WatchCost != 1))
                return false;
            last = receipt.Tick;
            int points = balances.GetValueOrDefault(receipt.SiteId);
            balances[receipt.SiteId] = points + (receipt.Conversation ? 2 : 1);
            if (receipt.Order is not { } order)
            {
                if (receipt.UnitSilver != 0) return false;
                continue;
            }
            var offer = Catalogue.FirstOrDefault(o => o.Service == order.Service);
            if (offer == null || receipt.SiteId != offer.SiteId || !ValidTerms(order, last - 1) ||
                receipt.UnitSilver != Quote(offer.Silver, DiscountAt(points)) ||
                last > int.MaxValue - offer.LeadWatches) return false;
            if (order.Service != TownService.Treatment && !unique.Add(order.Service)) return false;
            if (order.Patients.Any(id => !town.IsHired(id))) return false;
        }
        return true;
    }
}
