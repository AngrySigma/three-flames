using System;
using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Simulation;

namespace Tavern.Core.Town;

public enum SpecialistSkill { Architecture, Bushcraft, Climb, Doors, Languages, Search, SleightOfHand, Stealth, Tinkering, SneakAttack }

internal static class SpecialistSkills
{
    // Provisional weights from the recruitment fixture. The enum order fixes
    // the order of the weighted intervals in the saved random stream.
    private const int BaseWeight = 1, RepeatBonus = 1;
    private static readonly SpecialistSkill[] Pool = Enum.GetValues<SpecialistSkill>();

    internal static ImmutableSortedDictionary<SpecialistSkill, int> Allocate(
        ImmutableSortedDictionary<SpecialistSkill, int> increases, int points, ref Dice dice)
    {
        var ranks = increases.ToBuilder();
        int weight = Pool.Length * BaseWeight + ranks.Values.Sum() * RepeatBonus;
        for (int i = 0; i < points; i++)
        {
            int roll = dice.Roll(weight);
            foreach (var skill in Pool)
            {
                ranks.TryGetValue(skill, out int prior);
                roll -= BaseWeight + prior * RepeatBonus;
                if (roll > 0) continue;
                ranks[skill] = prior + 1;
                weight += RepeatBonus;
                break;
            }
        }
        return ranks.ToImmutable();
    }
}
