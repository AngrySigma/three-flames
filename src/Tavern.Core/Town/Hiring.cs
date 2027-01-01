using System;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json.Serialization;
using Tavern.Core.Simulation;

namespace Tavern.Core.Town;

public enum RecruitmentPhase { Unsearched, Bargaining, Closed }

public enum OfferTerms { Standard, Improved }

public sealed record HirePay(decimal Shares, int DailyWageSilver)
{
    public static HirePay FullShare { get; } = new(1, 0);
}

public sealed record HiringQuote(HirePay Pay, int? PrepaidWeekSechser);

public sealed record Negotiation(
    [property: JsonRequired] int AcceptanceRoll,
    [property: JsonRequired] int MoraleRoll,
    [property: JsonRequired] OfferTerms Terms)
{
    public int? OfferTick { get; init; }
    public int? EndedTick { get; init; }
    public HirePay Pay { get; init; } = HirePay.FullShare;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? PaidThroughTick { get; init; }

    [JsonIgnore]
    public bool Hired => AcceptanceRoll + (Terms == OfferTerms.Improved ? 1 : 0) >= 11;

    [JsonIgnore]
    public int BaseMorale => MoraleRoll switch
    {
        >= 3 and <= 6 => MoraleRoll - 1,
        7 or 8 => 6,
        >= 9 and <= 12 => 7,
        13 or 14 => 8,
        >= 15 and <= 18 => MoraleRoll - 6,
        _ => throw new InvalidOperationException("Invalid hiring roll.")
    };
}

public static class Hiring
{
    public static int ImprovedSearchFee => RecruitmentRules.Current.AdvertisedFeeSechser;
    public static int CallFee(TownState town, bool advertise = false) =>
        town.GeneratedRecruitmentEnabled ? (advertise ? ImprovedSearchFee : RecruitmentRules.Current.CallFeeSechser) : 0;

    public static bool Closed(TownState town, string id) => town.GeneratedRecruitmentEnabled &&
        town.Negotiations.TryGetValue(id, out var offer) && !offer.Hired &&
        (offer.OfferTick == town.Tick || offer.OfferTick == null);

    public static HiringQuote Quote(TownState state, Adventurer applicant, OfferTerms terms)
    {
        var pay = applicant.Kind switch
        {
            HireKind.Linkboy or HireKind.Labourer => new HirePay(0, state.FirstPlayable ? 0 : terms == OfferTerms.Standard ? 4 : 6),
            HireKind.Infantry or HireKind.Marksman or HireKind.Polearm => new HirePay(0.2m, 0),
            _ => state.Negotiations.GetValueOrDefault(applicant.Id)?.Pay ?? HirePay.FullShare
        };
        int? prepaid = state.FirstPlayable ? PlaytestEconomy.WeeklyPay(applicant, terms) : null;
        return new(pay, prepaid);
    }

    public static string? Check(TownState state, string applicantId, OfferTerms terms)
    {
        if (applicantId == null) return "Unknown applicant.";
        if (state.IsHired(applicantId)) return "This applicant has already been hired.";
        if (Closed(state, applicantId)) return "This applicant has already refused an offer this watch.";
        var applicant = AvailableApplicant(state, applicantId);
        if (applicant == null)
            return state.Search == RecruitmentPhase.Bargaining ? "Unknown applicant." :
                "Start a recruitment search to make an offer.";
        if (!Enum.IsDefined(terms)) return "Unknown offer terms.";
        if (state.FirstPlayable && state.Tick > int.MaxValue - PlaytestEconomy.WeekWatches)
            return "The campaign clock cannot fit another contract.";
        if (state.FirstPlayable && state.SpendableKreuzer() < PlaytestEconomy.WeeklyPay(applicant, terms) * PlaytestEconomy.KreuzerPerSechser)
            return "The treasury cannot cover the first week.";
        return null;
    }

    public static Adventurer? AvailableApplicant(TownState state, string applicantId) =>
        state.SearchApplicants()
            .FirstOrDefault(person => person.Id == applicantId);

    public static TownState MakeOffer(TownState state, string applicantId, OfferTerms terms)
    {
        if (Check(state, applicantId, terms) is string error) throw new InvalidOperationException(error);

        var dice = new Dice(state.TownRandom);
        var applicant = AvailableApplicant(state, applicantId)!;
        var pay = Quote(state, applicant, terms).Pay;
        var offer = state.Negotiations.TryGetValue(applicantId, out var previous)
            ? previous with { Terms = terms, Pay = pay, OfferTick = state.Tick }
            : new Negotiation(dice.ThreeD6(), dice.ThreeD6(), terms) { Pay = pay, OfferTick = state.Tick };

        var staged = state with { TownRandom = dice.State, Negotiations = state.Negotiations.SetItem(applicantId, offer) };
        if (state.GeneratedRecruitmentEnabled)
            staged = staged with { ApplicantProfiles = staged.ApplicantProfiles.SetItem(applicantId, applicant) };
        return state.FirstPlayable && offer.Hired ? PlaytestEconomy.PayWeek(staged, applicantId, state.Tick) : staged;
    }
}
