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
    private static readonly SpecialistSkill[] Pool = Enum.GetValues<SpecialistSkill>();

    internal static ImmutableSortedDictionary<SpecialistSkill, int> Allocate(
        ImmutableSortedDictionary<SpecialistSkill, int> increases, int points, ref Dice dice)
    {
        var ranks = increases.ToBuilder();
        var rules = RecruitmentRules.Current;
        int weight = Pool.Length * rules.SpecialistBaseWeight + ranks.Values.Sum() * rules.SpecialistRepeatBonus;
        for (int i = 0; i < points; i++)
        {
            int roll = dice.Roll(weight);
            foreach (var skill in Pool)
            {
                ranks.TryGetValue(skill, out int prior);
                roll -= rules.SpecialistBaseWeight + prior * rules.SpecialistRepeatBonus;
                if (roll > 0) continue;
                ranks[skill] = prior + 1;
                weight += rules.SpecialistRepeatBonus;
                break;
            }
        }
        return ranks.ToImmutable();
    }
}
