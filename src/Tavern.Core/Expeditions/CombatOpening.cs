using Tavern.Core.Simulation;

namespace Tavern.Core.Expeditions;

// Use a separate stream so initiative never changes damage, loot or route draws.
public sealed record CombatOpening(int Awareness, int Party, int Opponents)
{
    public bool Ambush => Awareness <= 2;
    public bool Valid => Awareness is >= 1 and <= 6 &&
        (Ambush ? Party == 0 && Opponents == 0 : Party is >= 1 and <= 6 && Opponents is >= 1 and <= 6);

    public static CombatOpening Roll(ref Dice dice)
    {
        int awareness = dice.Roll(6);
        return awareness <= 2 ? new(awareness, 0, 0) : new(awareness, dice.Roll(6), dice.Roll(6));
    }

    // Stable stream domain chosen to preserve pre-existing alert encounter
    // replays (including the seed 2 traded blow). Every campaign rolls identically.
    internal static Dice Stream(ulong campaign, int departure) =>
        new(campaign ^ ((ulong)departure << 32) ^ 0x434F4D42415401EEUL);
    public string Account => Ambush ? "We were caught off guard. They struck before we could answer." :
        Party > Opponents ? "We took the initiative." :
        Opponents > Party ? "They moved first, but we were ready." : "Both sides moved at once.";
}
