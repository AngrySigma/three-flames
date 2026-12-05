using System.Collections.Immutable;
using System.Linq;
using System.Globalization;

namespace Tavern.Core.Town;

public enum LoadKind { Ordinary, Oversized, MetalArmour, HeavyArmour }
public enum FormationRole { Melee, Ranged, MagicUser, Support }

public sealed record Item(string Id, string Name, LoadKind Load);
public sealed record Adventurer(string Id, string Name, string Class, int Level, int StrengthModifier,
    FormationRole Role, ImmutableArray<Item> Equipped);

// Replace together with the fixture content version when campaign content arrives.
// Each item ID names one physical instance. Equipped items are outside town stock.
public static class TownFixtures
{
    public static ImmutableArray<Adventurer> Applicants { get; } =
    [
        new("fighter", "Fighter applicant", "Fighter", 1, -1, FormationRole.Melee,
            [new("sword", "Sword", LoadKind.Ordinary), new("harness", "Three-quarter harness", LoadKind.HeavyArmour)]),
        new("archer", "Archer applicant", "Fighter", 1, 1, FormationRole.Ranged,
            [new("bow", "Longbow", LoadKind.Oversized)]),
        new("scholar", "Scholar applicant", "Magic-User", 1, 0, FormationRole.MagicUser,
            [new("book", "Spellbook", LoadKind.Ordinary)]),
        new("linkboy", "Linkboy applicant", "Linkboy", 0, 0, FormationRole.Support, [])
    ];

    public static ImmutableArray<Item> Supplies { get; } =
    [
        new("rope", "Rope", LoadKind.Ordinary),
        new("torch", "Torch", LoadKind.Ordinary),
        new("rations", "Rations", LoadKind.Ordinary),
        new("lantern", "Lantern", LoadKind.Ordinary),
        new("pole", "Long pole", LoadKind.Oversized)
    ];

    public static ImmutableArray<Adventurer> ForSearch(int number) =>
        number <= 1 ? Applicants : Applicants.Select(a => InCohort(a, number)).ToImmutableArray();

    private static Adventurer InCohort(Adventurer template, int number)
    {
        string suffix = "@" + number.ToString(CultureInfo.InvariantCulture);
        return template with { Id = template.Id + suffix,
            Equipped = template.Equipped.Select(i => i with { Id = i.Id + suffix }).ToImmutableArray() };
    }

    public static Adventurer? FindApplicant(string? id)
    {
        if (id == null) return null;
        var parts = id.Split('@');
        var template = Applicants.FirstOrDefault(a => a.Id == parts[0]);
        if (template == null || parts.Length == 1) return template;
        if (parts.Length != 2 || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int number) ||
            number < 2) return null;
        var person = InCohort(template, number);
        return person.Id == id ? person : null;
    }
}
