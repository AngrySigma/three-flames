using System;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json.Serialization;

namespace Tavern.Core.Simulation;

public sealed record RequestMatch(string Request, ImmutableArray<string> Sources);

public sealed record ActionContribution(string Source, int Weight)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RequestMatch? Match { get; init; }

    internal bool IsValid()
    {
        if (string.IsNullOrWhiteSpace(Source) || Source == "Base") return false;
        if (Match == null) return true;
        var ids = Match.Sources;
        if (string.IsNullOrWhiteSpace(Match.Request) || ids.IsDefaultOrEmpty || ids.Any(string.IsNullOrWhiteSpace))
            return false;
        return (Source == Match.Request || (ids.Length == 1 && ids[0] == Source)) &&
            ids.SequenceEqual(ids.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
    }
}

// Encounter code supplies eligible actions and their active sources in stable ticket order.
public sealed record WeightedAction(string Id, int BaseWeight, ImmutableArray<ActionContribution> Contributions)
{
    public long PositiveWeight => BaseWeight + Contributions.Sum(c => Math.Max(0L, c.Weight));
    public long AdjustedWeight => Math.Max(0L, BaseWeight + Contributions.Sum(c => (long)c.Weight));
}

public sealed record WeightedDecision(ImmutableArray<WeightedAction> EligibleActions, long Roll,
    long? SourceRoll, string Action, string Source)
{
    // No selectable action leaves the encounter controller responsible for the fallback.
    public static WeightedDecision? Draw(ImmutableArray<WeightedAction> eligible, ref Dice dice)
    {
        long total = TotalWeight(eligible);
        if (total == 0) return null;
        long roll = dice.Roll(total);
        var action = Locate(eligible, roll, out long ticket);
        // Without discouragement the action roll already gives an unbiased source ticket.
        // With it, draw within the original positive pool to preserve every relative share.
        long? sourceRoll = action.AdjustedWeight < action.PositiveWeight ? dice.Roll(action.PositiveWeight) : null;
        return new(eligible, roll, sourceRoll, action.Id, SourceAt(action, sourceRoll ?? ticket));
    }

    public bool IsValidReplay()
    {
        if (!ValidActions(EligibleActions)) return false;
        long total = EligibleActions.Sum(a => a.AdjustedWeight);
        if (Roll < 1 || Roll > total) return false;
        var action = Locate(EligibleActions, Roll, out long ticket);
        if (action.Id != Action || (action.AdjustedWeight < action.PositiveWeight) != SourceRoll.HasValue ||
            SourceRoll < 1 || SourceRoll > action.PositiveWeight) return false;
        return Source == SourceAt(action, SourceRoll ?? ticket);
    }

    private static long TotalWeight(ImmutableArray<WeightedAction> actions)
    {
        if (!ValidActions(actions)) throw new ArgumentException("Invalid action weights or source IDs.", nameof(actions));
        return actions.Sum(a => a.AdjustedWeight);
    }

    private static bool ValidActions(ImmutableArray<WeightedAction> actions) =>
        !actions.IsDefault && actions.All(a => a != null && !string.IsNullOrWhiteSpace(a.Id) && a.BaseWeight >= 0 &&
            !a.Contributions.IsDefault && a.Contributions.All(c => c != null && c.IsValid())) &&
        actions.DistinctBy(a => a.Id).Count() == actions.Length;

    private static WeightedAction Locate(ImmutableArray<WeightedAction> actions, long roll, out long ticket)
    {
        ticket = roll;
        foreach (var action in actions)
        {
            long weight = action.AdjustedWeight;
            if (ticket <= weight) return action;
            ticket -= weight;
        }
        throw new ArgumentOutOfRangeException(nameof(roll));
    }

    private static string SourceAt(WeightedAction action, long ticket)
    {
        if (ticket <= action.BaseWeight) return "Base";
        ticket -= action.BaseWeight;
        foreach (var contribution in action.Contributions)
        {
            if (contribution.Weight <= 0) continue;
            if (ticket <= contribution.Weight) return contribution.Source;
            ticket -= contribution.Weight;
        }
        throw new ArgumentOutOfRangeException(nameof(ticket));
    }
}
