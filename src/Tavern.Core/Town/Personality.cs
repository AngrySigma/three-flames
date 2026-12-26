using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Simulation;

namespace Tavern.Core.Town;

[Flags]
public enum Personality { None = 0, Curious = 1, Loyal = 2, Greedy = 4, Timid = 8, Resolute = 16 }

public static class PersonalChoices
{
    // Stable across loads, progression and renaming. Never consume a campaign die.
    public static Personality For(TownState town, string id)
    {
        if (town.Personalities.TryGetValue(id, out var authored)) return authored;
        if (!town.GeneratedRecruitmentEnabled) return Personality.None;
        ulong seed = town.CampaignSeed ^ 0x484142495453UL;
        foreach (char c in id) seed = unchecked((seed ^ c) * 1099511628211UL);
        var dice = new Dice(seed);
        int face = dice.Roll(10);
        return face <= 5 ? (Personality)(1 << (face - 1)) : Personality.None;
    }

    public static ImmutableArray<WeightedAction> Weigh(ImmutableArray<WeightedAction> choices,
        IEnumerable<string> participants, TownState town)
    {
        if (choices.Length < 2) return choices;
        var people = participants.Distinct().Select(id => (Id: id, Tags: For(town, id)))
            .Where(p => p.Tags != Personality.None).ToArray();
        if (people.Length == 0) return choices;
        return [.. choices.Select(Influence)];

        WeightedAction Influence(WeightedAction choice)
        {
            if (choice.AdjustedWeight == 0) return choice;
            var id = choice.Id;
            var motive = id switch
            {
                "rescue-blow" or "lead-out" => Personality.Loyal,
                "Retreat" or "leave-the-arcade" or "turn-back" => Personality.Timid,
                "Hold" or "stand-in-recess" => Personality.Resolute,
                "inspect-den-from-cover" or "SearchAgain" => Personality.Curious,
                "Take" => Personality.Greedy,
                _ when id.StartsWith("journal:", StringComparison.Ordinal) ||
                    id.StartsWith("identify:", StringComparison.Ordinal) => Personality.Loyal,
                _ when id.StartsWith("take:", StringComparison.Ordinal) ||
                    id.EndsWith(":steal-and-fight", StringComparison.Ordinal) => Personality.Greedy,
                _ when id.EndsWith(":examine", StringComparison.Ordinal) => Personality.Curious,
                _ => Personality.None
            };
            if (motive == Personality.None) return choice;
            foreach (var person in people)
                if ((person.Tags & motive) != 0)
                    choice = choice with { Contributions = choice.Contributions.Add(new($"Trait:{person.Id}:{motive}", 1)) };
            return choice;
        }
    }
}
