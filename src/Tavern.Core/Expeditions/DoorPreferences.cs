using System;
using System.Collections.Immutable;
using Tavern.Core.Simulation;

namespace Tavern.Core.Expeditions;

public enum DoorCondition { Stuck, Locked }

// First approach to the example door. Later participant selection and the
// occupants' response belong to the encounter, after the preference draw.
public sealed record DoorApproach(WeightedDecision Decision, int ExplorationTurnsSpent,
    int? EncounterRoll, bool EncounterTriggered, BashCheck? Bash);

public sealed record BashCheck(int ChanceInSix, int Roll)
{
    public bool CompleteSuccess => Roll <= ChanceInSix;
}

public static class DoorPreferences
{
    public static WeightedAction BreakHinges(ActionTags tags) => new("Hinges", 3,
        [.. tags.With("fighter", "favors-force").Each("FavorableFighter", 1),
         .. tags.With("crowbar").Once("Crowbar", 1),
         .. tags.With("quiet-order").Each("QuietOrder", -2)]);

    public static WeightedAction PickLock(ActionTags tags, int baseWeight) => new("PickLock", baseWeight,
        tags.With("specialist", "favors-picking").Each("FavorableSpecialist", 1));

    [Obsolete("Use PickLock(tags, baseWeight). Shared tools do not add preference weight.")]
    public static WeightedAction PickLock(ActionTags tags, int baseWeight, int toolsBonus) => PickLock(tags, baseWeight);

    // The encounter supplies a base picking weight only if picking is possible.
    // Expertise and equipment cannot add that option to a stuck door.
    public static ImmutableArray<WeightedAction> Options(DoorCondition door, ActionTags tags, int? pickLockBaseWeight = null)
    {
        var force = BreakHinges(tags);
        var leave = new WeightedAction("Leave", 1, []);
        return door switch
        {
            DoorCondition.Stuck => [force, new("Lubricate", 4, []), leave],
            DoorCondition.Locked when pickLockBaseWeight is int weight => [force, PickLock(tags, weight), leave],
            DoorCondition.Locked => [force, leave],
            _ => throw new ArgumentOutOfRangeException(nameof(door))
        };
    }

    public static DoorApproach Choose(DoorCondition door, ActionTags tags, ref Dice dice,
        int encounterChanceInSix, int? pickLockBaseWeight = null)
    {
        if (encounterChanceInSix is < 0 or > 6) throw new ArgumentOutOfRangeException(nameof(encounterChanceInSix));
        var decision = WeightedDecision.Draw(Options(door, tags, pickLockBaseWeight), ref dice)!;
        BashCheck? bash = null;
        if (decision.Action == "Hinges")
        {
            // Illustrative complete-success thresholds for the first bash.
            bash = new(door == DoorCondition.Stuck ? 3 : 1, dice.Roll(6));
        }
        int turns = decision.Action == "Lubricate" ? 1 : 0;
        int? encounterRoll = turns == 1 || bash != null ? dice.Roll(6) : null;
        return new(decision, turns, encounterRoll, encounterRoll <= encounterChanceInSix, bash);
    }
}
