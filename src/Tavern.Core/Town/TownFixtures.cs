using System.Collections.Immutable;
using System.Linq;

namespace Tavern.Core.Town;

public enum LoadKind { Ordinary, Oversized, MetalArmour, HeavyArmour }
public enum FormationRole { Melee, Ranged, MagicUser }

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
            [new("book", "Spellbook", LoadKind.Ordinary)])
    ];

    public static ImmutableArray<Item> Supplies { get; } =
    [
        new("rope", "Rope", LoadKind.Ordinary),
        new("torch", "Torch", LoadKind.Ordinary),
        new("rations", "Rations", LoadKind.Ordinary),
        new("lantern", "Lantern", LoadKind.Ordinary),
        new("pole", "Long pole", LoadKind.Oversized)
    ];

    internal static Adventurer? FindApplicant(string id) => Applicants.FirstOrDefault(a => a.Id == id);
}
