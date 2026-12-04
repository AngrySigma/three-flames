using System;
using System.Text.Json.Serialization;
using Tavern.Core.Simulation;

namespace Tavern.Core.Town;

public enum OfferTerms { Standard, Improved }

public sealed record Negotiation(
    [property: JsonRequired] int AcceptanceRoll,
    [property: JsonRequired] int MoraleRoll,
    [property: JsonRequired] OfferTerms Terms)
{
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
    public static string? Check(TownState state, string applicantId, OfferTerms terms)
    {
        if (TownFixtures.FindApplicant(applicantId) == null) return "Unknown applicant.";
        if (!Enum.IsDefined(terms)) return "Unknown offer terms.";
        return state.IsHired(applicantId) ? "This applicant has already been hired." : null;
    }

    public static TownState MakeOffer(TownState state, string applicantId, OfferTerms terms)
    {
        if (Check(state, applicantId, terms) is string error) throw new InvalidOperationException(error);

        ulong stream = state.TownRandom;
        var offer = state.Negotiations.TryGetValue(applicantId, out var previous)
            ? previous with { Terms = terms }
            : new Negotiation(Roll3D6(ref stream), Roll3D6(ref stream), terms);

        return state with { TownRandom = stream, Negotiations = state.Negotiations.SetItem(applicantId, offer) };
    }

    private static int Roll3D6(ref ulong stream)
    {
        int total = 0;
        for (int die = 0; die < 3; die++)
        {
            ulong value;
            do
            {
                // SplitMix64. Discard the bottom four values to sample six faces uniformly.
                ulong z = unchecked(stream += 0x9E3779B97F4A7C15UL);
                z = unchecked((z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL);
                z = unchecked((z ^ (z >> 27)) * 0x94D049BB133111EBUL);
                value = z ^ (z >> 31);
            } while (value < 4);
            total += 1 + (int)(value % 6);
        }
        return total;
    }
}
