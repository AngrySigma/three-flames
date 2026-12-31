using System;
using System.Collections.Immutable;

namespace Tavern.Core.Town;

// Starting scores and training only. Joining, class, level and equipment belong to the caller.
public sealed record NamedStartingProfile(AbilityScores Abilities)
{
    private ImmutableSortedDictionary<SpecialistSkill, int> Training { get; init; } =
        ImmutableSortedDictionary<SpecialistSkill, int>.Empty;

    public static NamedStartingProfile Ingrid { get; } = new(new AbilityScores(16, 12, 17, 14, 16, 18));

    internal static NamedStartingProfile Volunteer(string id) => id switch
    {
        "fighter" => new(new AbilityScores(16, 10, 13, 12, 14, 8)),
        "specialist" => new(new AbilityScores(10, 14, 8, 16, 12, 13))
        {
            Training = ImmutableSortedDictionary<SpecialistSkill, int>.Empty
                .Add(SpecialistSkill.Tinkering, 2)
                .Add(SpecialistSkill.Search, 1)
                .Add(SpecialistSkill.Stealth, 1)
        },
        "scholar" => new(new AbilityScores(8, 16, 13, 14, 10, 12)),
        "cleric" => new(new AbilityScores(12, 10, 16, 8, 14, 13)),
        _ => throw new ArgumentOutOfRangeException(nameof(id))
    };

    public Adventurer ApplyTo(Adventurer template) =>
        template with { Abilities = Abilities, SkillIncreases = Training };
}
