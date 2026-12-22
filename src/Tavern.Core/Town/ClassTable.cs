using System;
using System.Collections.Immutable;

namespace Tavern.Core.Town;

// Vogelfrei's Warrior, Rogue, Magic-User and Cleric tables cover levels 1–6.
// Each XP threshold after level two is twice the preceding threshold.
internal sealed record ClassTable(int BaseWounds, int StaminaDie, int LevelTwoXp, ImmutableArray<int> WoundLevels)
{
    private static readonly ClassTable Fighter = new(7, 6, 2000, [2, 4, 6]);
    private static readonly ClassTable Specialist = new(6, 3, 1500, [3, 5]);
    private static readonly ClassTable MagicUser = new(5, 2, 2250, [4]);
    private static readonly ClassTable Cleric = new(6, 3, 1750, [3, 5]);
    private static readonly ClassTable Linkboy = new(7, 6, 0, []);
    private static readonly ClassTable Warrior = new(7, 0, 0, []);

    public static ClassTable For(string name) => name switch
    {
        "Fighter" => Fighter,
        "Specialist" => Specialist,
        "Magic-User" => MagicUser,
        "Cleric" => Cleric,
        "Linkboy" or "Labourer" => Linkboy,
        "Warrior" => Warrior,
        _ => throw new ArgumentOutOfRangeException(nameof(name))
    };

    public int? NextThreshold(int level) =>
        LevelTwoXp > 0 && level is >= 1 and < 6 ? LevelTwoXp << (level - 1) : null;
}
