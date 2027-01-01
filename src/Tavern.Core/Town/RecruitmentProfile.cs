using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using Tavern.Core.Content;

namespace Tavern.Core.Town;

internal sealed record StartingItem(string Id, string Name, string Load, string MeleeWeapon = "None");

internal sealed record RecruitmentProfile(string Id, string Name, string Kind, string CharacterClass, string Role,
    AbilityScores? Abilities, ImmutableArray<StartingItem> Equipped)
{
    internal static readonly ImmutableArray<Adventurer> Applicants = Load("characters/applicants.json",
        ["fighter", "archer", "scholar", "linkboy", "specialist", "cleric"]);

    internal static readonly ImmutableDictionary<HireKind, Adventurer> Retainers =
        Load("characters/retainers.json", ["labourer", "infantry", "marksman", "polearm"])
            .Append(Applicants.Single(a => a.Kind == HireKind.Linkboy)).ToImmutableDictionary(a => a.Kind);

    private static ImmutableArray<Adventurer> Load(string path, string[] ids)
    {
        var rows = GameData.Read<RecruitmentProfile[]>(path);
        if (!rows.Select(row => row?.Id).SequenceEqual(ids))
            throw new InvalidDataException($"content/{path} requires IDs in this order: {string.Join(", ", ids)}.");
        var people = rows.Select(row => row.ToAdventurer(path)).ToImmutableArray();
        // Fixtures use bare item IDs. Generated retainers prefix each kit with its owner's ID.
        if (path == "characters/applicants.json" && people.SelectMany(p => p.Equipped)
            .GroupBy(item => item.Id).Any(group => group.Count() > 1))
            throw new InvalidDataException($"Duplicate equipped ID in content/{path}.");
        return people;
    }

    internal static T Exact<T>(string text, string field) where T : struct, Enum =>
        Enum.TryParse<T>(text, out var value) && Enum.GetName(value) == text ? value :
            throw new InvalidDataException($"Invalid {field} '{text}'. Expected an exact {typeof(T).Name} name.");

    internal static AbilityScores CheckedScores(AbilityScores? scores, string field) =>
        scores is { Strength: >= 3 and <= 18, Intelligence: >= 3 and <= 18, Willpower: >= 3 and <= 18,
            Agility: >= 3 and <= 18, Toughness: >= 3 and <= 18, Leadership: >= 3 and <= 18 } ? scores :
            throw new InvalidDataException($"{field} requires all six abilities in the range 3 to 18.");

    internal Adventurer ToAdventurer(string path)
    {
        string field = $"content/{path} {Id}";
        var kind = Exact<HireKind>(Kind, field);
        var role = Exact<FormationRole>(Role, field);
        // Fixed identity and role links are used by saves, recruitment and introductions.
        bool valid = (Id, kind, CharacterClass, role) switch
        {
            ("fighter", HireKind.Adventurer, "Fighter", FormationRole.Melee) or
            ("archer", HireKind.Adventurer, "Fighter", FormationRole.Ranged) or
            ("scholar", HireKind.Adventurer, "Magic-User", not FormationRole.Support) or
            ("specialist", HireKind.Adventurer, "Specialist", not FormationRole.Support) or
            ("cleric", HireKind.Adventurer, "Cleric", not FormationRole.Support) or
            ("linkboy", HireKind.Linkboy, "Linkboy", FormationRole.Support) or
            ("labourer", HireKind.Labourer, "Labourer", FormationRole.Support) or
            ("infantry", HireKind.Infantry, "Warrior", FormationRole.Melee) or
            ("marksman", HireKind.Marksman, "Warrior", FormationRole.Ranged) or
            ("polearm", HireKind.Polearm, "Warrior", FormationRole.Melee) => true,
            _ => false
        };
        if (!valid || string.IsNullOrWhiteSpace(Name) || Equipped.IsDefault || CharacterClass == "Warrior" && Abilities != null)
            throw new InvalidDataException($"{field} has an invalid starting profile.");
        // The campaign save format requires exactly ten in every mercenary ability.
        AbilityScores scores = CharacterClass == "Warrior" ? new(10, 10, 10, 10, 10, 10) : CheckedScores(Abilities, field);
        var items = ImmutableArray.CreateBuilder<Item>(Equipped.Length);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in Equipped)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.Id) || item.Id.Any(c => !char.IsAsciiLetterLower(c) &&
                !char.IsAsciiDigit(c) && c != '-') || !ids.Add(item.Id) || string.IsNullOrWhiteSpace(item.Name))
                throw new InvalidDataException($"{field} has invalid or duplicate equipment.");
            items.Add(new(item.Id, item.Name, Exact<LoadKind>(item.Load, field))
                { MeleeWeapon = Exact<MeleeWeapon>(item.MeleeWeapon, field) });
        }
        return new(Id, Name, CharacterClass, kind == HireKind.Adventurer ? 1 : 0, scores, role,
            items.MoveToImmutable()) { Kind = kind };
    }
}
