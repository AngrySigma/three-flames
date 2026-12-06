using System;
using System.Collections.Immutable;
using System.Linq;
using System.Globalization;
using Tavern.Core.Simulation;

namespace Tavern.Core.Town;

public enum LoadKind { Ordinary, Oversized, MetalArmour, HeavyArmour }
public enum FormationRole { Melee, Ranged, MagicUser, Support }

public enum MeleeWeapon { None, Dagger, Sword, Mace }

public sealed record Item(string Id, string Name, LoadKind Load)
{
    public MeleeWeapon MeleeWeapon { get; init; }
}
public sealed record Adventurer(string Id, string Name, string Class, int Level, int StrengthModifier,
    FormationRole Role, ImmutableArray<Item> Equipped)
{
    public int IntelligenceModifier { get; init; }
    public ImmutableArray<string> Spellbook { get; init; } = [];
    public ImmutableSortedDictionary<SpecialistSkill, int> SkillIncreases { get; init; } =
        ImmutableSortedDictionary<SpecialistSkill, int>.Empty;
}

// Replace together with the fixture content version when campaign content arrives.
// Each item ID names one physical instance. Equipped items are outside town stock.
public static class TownFixtures
{
    public static ImmutableArray<Adventurer> Applicants { get; } =
    [
        new("fighter", "Fighter applicant", "Fighter", 1, -1, FormationRole.Melee,
            [new("sword", "Sword", LoadKind.Ordinary) { MeleeWeapon = MeleeWeapon.Sword }, new("harness", "Three-quarter harness", LoadKind.HeavyArmour)]),
        new("archer", "Archer applicant", "Fighter", 1, 1, FormationRole.Ranged,
            [new("bow", "Longbow", LoadKind.Oversized)]),
        new("scholar", "Scholar applicant", "Magic-User", 1, 0, FormationRole.MagicUser,
            [new("book", "Spellbook", LoadKind.Ordinary)]) { IntelligenceModifier = 1 },
        new("linkboy", "Linkboy applicant", "Linkboy", 0, 0, FormationRole.Support, []),
        new("specialist", "Specialist applicant", "Specialist", 1, 0, FormationRole.Ranged,
            [new("sling", "Sling", LoadKind.Ordinary)]),
        new("cleric", "Cleric applicant", "Cleric", 1, 0, FormationRole.Melee,
            [new("mace", "Mace", LoadKind.Ordinary) { MeleeWeapon = MeleeWeapon.Mace }])
    ];

    public static Item Shield { get; } = new("shield", "Shield", LoadKind.Ordinary);

    internal static Item RecoveredSword(string id) => new(id, "Recovered magic sword", LoadKind.Ordinary) { MeleeWeapon = MeleeWeapon.Sword };

    public static ImmutableArray<Item> Supplies { get; } =
    [
        new("rope", "Rope", LoadKind.Ordinary),
        new("torch", "Torch", LoadKind.Ordinary),
        new("rations", "Rations", LoadKind.Ordinary),
        new("lantern", "Lantern", LoadKind.Ordinary),
        new("pole", "Long pole", LoadKind.Oversized),
        Shield
    ];

    public static ImmutableArray<Adventurer> ForSearch(int number, ulong? campaignSeed = null, bool fighterStartsWithDagger = false) =>
        Applicants.Select(a => InCohort(a, number, campaignSeed, fighterStartsWithDagger)).ToImmutableArray();

    private static Adventurer InCohort(Adventurer template, int number, ulong? campaignSeed, bool fighterStartsWithDagger)
    {
        if (fighterStartsWithDagger && template.Id == "fighter")
            template = template with { Equipped = template.Equipped.Select(i => i.MeleeWeapon == MeleeWeapon.Sword
                ? new Item("dagger", "Dagger", LoadKind.Ordinary) { MeleeWeapon = MeleeWeapon.Dagger } : i).ToImmutableArray() };
        if (template.Class == "Specialist" && campaignSeed is ulong seed)
        {
            // Each search has one Specialist. Keep their creation stream independent
            // of offers and expedition dice so viewing or reloading never spends a roll.
            var dice = new Dice(seed ^ unchecked((ulong)Math.Max(1, number) * 0x94D049BB133111EBUL));
            template = template with { SkillIncreases = SpecialistSkills.Allocate(template.SkillIncreases, 4, ref dice) };
        }
        if (template.Class == "Magic-User" && campaignSeed is ulong wizardSeed)
        {
            var dice = new Dice(wizardSeed ^ unchecked((ulong)Math.Max(1, number) * 0xBF58476D1CE4E5B9UL));
            template = template with { Spellbook = WizardResearch.StartingBook(ref dice) };
        }
        if (number <= 1) return template;
        string suffix = "@" + number.ToString(CultureInfo.InvariantCulture);
        return template with { Id = template.Id + suffix,
            Equipped = template.Equipped.Select(i => i with { Id = i.Id + suffix }).ToImmutableArray() };
    }

    public static Adventurer? FindApplicant(string? id, ulong? campaignSeed = null, bool fighterStartsWithDagger = false)
    {
        if (id == null) return null;
        var parts = id.Split('@');
        var template = Applicants.FirstOrDefault(a => a.Id == parts[0]);
        if (template == null) return null;
        if (parts.Length == 1) return InCohort(template, 1, campaignSeed, fighterStartsWithDagger);
        if (parts.Length != 2 || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int number) ||
            number < 2) return null;
        var person = InCohort(template, number, campaignSeed, fighterStartsWithDagger);
        return person.Id == id ? person : null;
    }
}
