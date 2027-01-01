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
    internal static SavingThrows Base(string characterClass, int level) =>
        ClassTable.For(characterClass).SavesAt(level);

    internal SavingThrows WithModifiers(int paralysePoisonBreath, int deviceMagic) =>
        new(Paralyse - paralysePoisonBreath, Poison - paralysePoisonBreath, Breath - paralysePoisonBreath,
            Device - deviceMagic, Magic - deviceMagic);
}
