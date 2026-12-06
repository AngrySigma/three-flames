using System;
using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Simulation;

namespace Tavern.Core.Expeditions;

// Authored quarry gallery. Distances and the proposed advance are the party's
// estimates at the decision point. Null exit distance means it cannot place itself.
public sealed record QuarryLightRoute(int LightTurns, int? KnownExitFeet, byte ProposedAdvanceTurns,
    byte? GoalTurns = null, bool Mapped = false, bool HeadingHome = false, int? HeavierLoadPoints = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Valid => LightTurns >= 0 && KnownExitFeet is not < 0 && HeavierLoadPoints is not < 0;
}

public sealed record ReturnPace(string Load, int FeetPerTurn);
public sealed record ReturnMargin(ReturnPace Pace, long? TurnsFromHere, long? TurnsAfterAdvance, long? ProjectedMargin);

// Equal light suffices for a scenario. Equality on the CURRENT route home
// calls for an immediate choice even if a proposed advance already looks risky.
public sealed record LightBand(int UncoveredPaces, bool LastLightHome, bool ShortNow)
{
    public bool WorsenedFrom(LightBand earlier) => UncoveredPaces > earlier.UncoveredPaces ||
        LastLightHome && !earlier.LastLightHome || ShortNow && !earlier.ShortNow;
}

public sealed record LightForecast(long ExitFeet, int LightTurns, int ProposedTurns, int? GoalTurns, bool Mapped,
    int AdvanceTurns, int ProjectedLight, long ProjectedExitFeet, ImmutableArray<ReturnMargin> Returns, LightBand Band)
{
    public static LightForecast Estimate(int lightTurns, long knownExitFeet, int proposedTurns, int? goalTurns,
        int currentPace, ImmutableArray<ReturnPace> heavierPaces, bool mapped = false)
    {
        if (lightTurns < 0 || knownExitFeet < 0 || proposedTurns < 0 || goalTurns is < 0 || currentPace <= 0 ||
            heavierPaces.IsDefault || heavierPaces.Any(p => p == null || p.FeetPerTurn < 0))
            throw new ArgumentOutOfRangeException(nameof(knownExitFeet), "Invalid party route or pace estimate.");

        int advance = Math.Min(proposedTurns, goalTurns ?? proposedTurns);
        int litAdvance = Math.Min(advance, lightTurns);
        int left = lightTurns - litAdvance;
        long speed = (long)currentPace * (mapped ? 2 : 1);
        long distance = checked(knownExitFeet + litAdvance * speed + (advance - litAdvance) * (speed / 2));
        var returns = ImmutableArray.Create(new ReturnPace("Current", currentPace)).AddRange(heavierPaces)
            .Select(p =>
            {
                long rate = (long)p.FeetPerTurn * (mapped ? 2 : 1);
                long? now = Turns(knownExitFeet, rate), onward = Turns(distance, rate);
                return new ReturnMargin(p, now, onward, left - onward);
            }).ToImmutableArray();
        long nowTurns = returns[0].TurnsFromHere!.Value;
        int uncovered = returns.Where(r => !r.ProjectedMargin.HasValue || r.ProjectedMargin < 0)
            .Select(r => r.Pace.FeetPerTurn).Distinct().Count();
        return new(knownExitFeet, lightTurns, proposedTurns, goalTurns, mapped, advance, left, distance, returns,
            new(uncovered, knownExitFeet > 0 && lightTurns <= nowTurns, lightTurns < nowTurns));
    }

    public bool IsValidReplay()
    {
        if (Returns.IsDefaultOrEmpty || Returns.Any(r => r?.Pace == null || string.IsNullOrWhiteSpace(r.Pace.Load) ||
            r.Pace.FeetPerTurn < 0) || Returns[0].Pace.Load != "Current" || Returns[0].Pace.FeetPerTurn == 0 ||
            ExitFeet < 0 || LightTurns < 0 || ProposedTurns < 0 || GoalTurns is < 0)
            return false;
        try
        {
            var forecast = Estimate(LightTurns, ExitFeet, ProposedTurns, GoalTurns, Returns[0].Pace.FeetPerTurn,
                Returns.Skip(1).Select(r => r.Pace).ToImmutableArray(), Mapped);
            return forecast.AdvanceTurns == AdvanceTurns && forecast.ProjectedLight == ProjectedLight &&
                forecast.ProjectedExitFeet == ProjectedExitFeet && forecast.Band == Band && forecast.Returns.SequenceEqual(Returns);
        }
        catch (OverflowException) { return false; }
    }

    private static long? Turns(long feet, long rate) =>
        feet == 0 ? 0 : rate == 0 ? null : 1 + (feet - 1) / rate;

    // Only the light-driven trigger is suppressed within a band. A new
    // encounter, wound or idle goal choice may request a decision independently.
    public WeightedDecision? Decide(LightBand? previous, bool independentTrigger, bool headingHome, ref Dice dice)
    {
        if (previous != null && !independentTrigger && !Band.WorsenedFrom(previous)) return null;
        var home = ImmutableArray.CreateBuilder<ActionContribution>();
        if (Band.UncoveredPaces > 0) home.Add(new("InsufficientReturnLight", checked(3 * Band.UncoveredPaces)));
        if (Band.LastLightHome) home.Add(new("LastLightHome", 24));
        if (Band.ShortNow) home.Add(new("ReturnAlreadyShort", 8));
        if (headingHome) home.Add(new("HomewardGoal", 64));
        return WeightedDecision.Draw([new("GoHome", 1, home.ToImmutable()), new(AdvanceTurns == 0 ? "ExploreHere" : "Advance", 4, [])], ref dice);
    }
}
