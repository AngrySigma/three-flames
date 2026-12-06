using Tavern.Core.Simulation;

namespace Tavern.Core.Expeditions;

// Preference inputs for an eligible door action. The encounter determines which
// actions the door permits and resolves the chosen action separately.
public static class DoorPreferences
{
    public static WeightedAction BreakHinges(ActionTags tags) => new("Hinges", 3,
        [.. tags.With("fighter", "favors-force").Each("FavorableFighter", 1),
         .. tags.With("crowbar").Once("Crowbar", 1),
         .. tags.With("quiet-order").Each("QuietOrder", -2)]);

    public static WeightedAction PickLock(ActionTags tags, int baseWeight, int toolsBonus)
    {
        var able = tags.With("specialist", "can-pick");
        return new("PickLock", baseWeight,
            [.. tags.With("specialist", "favors-picking").Each("FavorableSpecialist", 1),
             .. able.And(tags.With("lockpicks")).Once("EquippedLockpicker", toolsBonus)]);
    }
}
