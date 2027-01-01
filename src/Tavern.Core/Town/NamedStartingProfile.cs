using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using Tavern.Core.Content;

namespace Tavern.Core.Town;

// Starting scores and training only. Joining, class, level and equipment belong to the caller.
public sealed record NamedStartingProfile(AbilityScores Abilities)
{
    private ImmutableSortedDictionary<SpecialistSkill, int> Training { get; init; } =
        ImmutableSortedDictionary<SpecialistSkill, int>.Empty;

    private sealed record Entry(AbilityScores Abilities, Dictionary<string, int> Training);
    private static readonly Dictionary<string, NamedStartingProfile> Profiles = Load();
    public static NamedStartingProfile Ingrid => Profiles["ingrid"];

    internal static NamedStartingProfile Volunteer(string id) =>
        id != "ingrid" && Profiles.TryGetValue(id, out var profile) ? profile :
            throw new ArgumentOutOfRangeException(nameof(id));

    private static Dictionary<string, NamedStartingProfile> Load()
    {
        const string path = "characters/named.json";
        var entries = GameData.Read<Dictionary<string, Entry>>(path);
        if (!entries.Keys.ToHashSet().SetEquals(["ingrid", "fighter", "specialist", "scholar", "cleric"]))
            throw new InvalidDataException($"content/{path} must cover Ingrid and all four volunteers.");
        var result = new Dictionary<string, NamedStartingProfile>();
        foreach (var (id, entry) in entries)
        {
            string field = $"content/{path} {id}";
            if (entry?.Training == null || entry.Training.Values.Any(rank => rank is < 1 or > 4) ||
                entry.Training.Values.Sum() != (id == "specialist" ? 4 : 0))
                throw new InvalidDataException($"{field} has invalid starting training.");
            var training = entry.Training.ToImmutableSortedDictionary(
                pair => RecruitmentProfile.Exact<SpecialistSkill>(pair.Key, field), pair => pair.Value);
            result.Add(id, new(RecruitmentProfile.CheckedScores(entry.Abilities, field)) { Training = training });
        }
        return result;
    }

    public Adventurer ApplyTo(Adventurer template) =>
        template with { Abilities = Abilities, SkillIncreases = Training };
}
