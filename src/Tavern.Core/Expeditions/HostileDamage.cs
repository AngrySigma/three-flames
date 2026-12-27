using System;
using Tavern.Core.Simulation;

namespace Tavern.Core.Expeditions;

public static class HostileDamage
{
    // Keep the original die sizes as the attack ratings in content and saves.
    public static int Roll(int faces, ref Dice dice) => faces switch
    {
        6 => Math.Min(dice.Roll(8), dice.Roll(8)),
        10 => Math.Max(dice.Roll(8), dice.Roll(8)),
        _ => dice.Roll(faces)
    };
}
