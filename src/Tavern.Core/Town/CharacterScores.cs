using System;

namespace Tavern.Core.Town;

public sealed record AbilityScores(int Strength, int Intelligence, int Willpower, int Agility, int Toughness, int Leadership)
{
    public static int Modifier(int score) => score switch
    {
        3 => -3,
        4 or 5 => -2,
        >= 6 and <= 8 => -1,
        >= 9 and <= 12 => 0,
        >= 13 and <= 15 => 1,
        16 or 17 => 2,
        18 => 3,
        _ => throw new ArgumentOutOfRangeException(nameof(score))
    };
}

// These are target numbers before circumstances such as cover or a blessing.
public sealed record SavingThrows(int Paralyse, int Poison, int Breath, int Device, int Magic)
{
    internal static SavingThrows Base(string characterClass, int level) => characterClass switch
    {
        "Fighter" when level >= 4 => new(12, 10, 13, 11, 14),
        "Fighter" => new(14, 12, 15, 13, 16),
        "Specialist" when level >= 5 => new(11, 12, 14, 13, 12),
        "Specialist" => new(14, 16, 15, 14, 14),
        "Cleric" when level >= 5 => new(12, 9, 14, 10, 12),
        "Cleric" => new(14, 11, 16, 12, 15),
        "Magic-User" when level >= 6 => new(11, 11, 14, 11, 12),
        "Magic-User" => new(13, 13, 16, 13, 14),
        "Linkboy" or "Labourer" => new(16, 14, 17, 15, 18),
        "Warrior" => new(16, 16, 16, 15, 18),
        _ => throw new ArgumentOutOfRangeException(nameof(characterClass))
    };

    internal SavingThrows WithModifiers(int paralysePoisonBreath, int deviceMagic) =>
        new(Paralyse - paralysePoisonBreath, Poison - paralysePoisonBreath, Breath - paralysePoisonBreath,
            Device - deviceMagic, Magic - deviceMagic);
}
