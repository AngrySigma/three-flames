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
    public static HiringQuote Quote(TownState state, Adventurer applicant, OfferTerms terms)
    {
        var pay = applicant.Role == FormationRole.Support
            ? new HirePay(0, state.FirstPlayable ? 0 : terms == OfferTerms.Standard ? 4 : 6)
            : state.Negotiations.GetValueOrDefault(applicant.Id)?.Pay ?? HirePay.FullShare;
        int? prepaid = state.FirstPlayable ? PlaytestEconomy.WeeklyPay(applicant.Id, terms) : null;
        return new(pay, prepaid);
    }

    public static string? Check(TownState state, string applicantId, OfferTerms terms)
    {
        if (state.Search != RecruitmentPhase.Bargaining) return "Start a recruitment search to make an offer.";
        if (!TownFixtures.ForSearch(state.SearchNumber).Any(a => a.Id == applicantId)) return "Unknown applicant.";
        if (!Enum.IsDefined(terms)) return "Unknown offer terms.";
        if (state.FirstPlayable && state.Tick > int.MaxValue - PlaytestEconomy.WeekWatches)
            return "The campaign clock cannot fit another contract.";
        if (state.FirstPlayable && state.TreasuryKreuzer() < PlaytestEconomy.WeeklyPay(applicantId, terms) * PlaytestEconomy.KreuzerPerSechser)
            return "The treasury cannot cover the first week.";
        return state.IsHired(applicantId) ? "This applicant has already been hired." : null;
    }

    public static TownState MakeOffer(TownState state, string applicantId, OfferTerms terms)
    {
        if (Check(state, applicantId, terms) is string error) throw new InvalidOperationException(error);

        var dice = new Dice(state.TownRandom);
        var pay = Quote(state, TownFixtures.FindApplicant(applicantId)!, terms).Pay;
        var offer = state.Negotiations.TryGetValue(applicantId, out var previous)
            ? previous with { Terms = terms, Pay = pay }
            : new Negotiation(dice.ThreeD6(), dice.ThreeD6(), terms) { Pay = pay };

        var staged = state with { TownRandom = dice.State, Negotiations = state.Negotiations.SetItem(applicantId, offer) };
        return state.FirstPlayable && offer.Hired ? PlaytestEconomy.PayWeek(staged, applicantId, state.Tick) : staged;
    }
}
