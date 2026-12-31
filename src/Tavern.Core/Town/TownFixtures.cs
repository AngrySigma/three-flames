using System;
using System.Collections.Immutable;
using System.Linq;
using System.Globalization;
using System.Text.Json.Serialization;
using Tavern.Core.Simulation;

namespace Tavern.Core.Town;

public enum LoadKind { Ordinary, Oversized, MetalArmour, HeavyArmour }
public enum FormationRole { Melee, Ranged, MagicUser, Support }
public enum RecruitPortraitVariant { Female, Male }

public enum MeleeWeapon { None, Dagger, Sword, Mace, Polearm }

public sealed record Item(string Id, string Name, LoadKind Load)
{
    public MeleeWeapon MeleeWeapon { get; init; }
    [JsonIgnore]
    public string SupplyId => PlaytestEconomy.SupplyKind(Id);
}
public sealed record Adventurer(string Id, string Name, string Class, int Level, AbilityScores Abilities,
    FormationRole Role, ImmutableArray<Item> Equipped)
{
    public HireKind Kind { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool AuthoredPersona { get; init; }
    public RecruitPortraitVariant? PortraitVariant { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OriginId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? PortraitIndex { get; init; }
    public int WeaponSkill => Class == "Fighter" ? 1 : 0;
    public int BallisticSkill => Class == "Fighter" ? 1 : 0;
    public int StrengthModifier => AbilityScores.Modifier(Abilities.Strength);
    public int IntelligenceModifier => AbilityScores.Modifier(Abilities.Intelligence);
    public int WillpowerModifier => AbilityScores.Modifier(Abilities.Willpower);
    public int LeadershipModifier => AbilityScores.Modifier(Abilities.Leadership);
    [JsonIgnore] public int RelationshipBonus { get; internal init; }
    public SavingThrows BaseSavingThrows => SavingThrows.Base(Class, Level);
    // Magic and Device usually describe magical effects. Other categories
    // can also be magical, such as a spell resolved against Paralyse.
    public SavingThrows SavingThrows => BaseSavingThrows.WithModifiers(
        WillpowerModifier + RelationshipBonus, IntelligenceModifier + RelationshipBonus);
    public SavingThrows SavingThrowsAgainst(bool magical)
    {
        int modifier = (magical ? IntelligenceModifier : WillpowerModifier) + RelationshipBonus;
        return BaseSavingThrows.WithModifiers(modifier, modifier);
    }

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
        new("fighter", "Fighter applicant", "Fighter", 1, new(8, 10, 12, 14, 11, 10), FormationRole.Melee,
            [new("sword", "Sword", LoadKind.Ordinary) { MeleeWeapon = MeleeWeapon.Sword }, new("harness", "Three-quarter harness", LoadKind.HeavyArmour)]),
        new("archer", "Archer applicant", "Fighter", 1, new(13, 12, 10, 15, 10, 11), FormationRole.Ranged,
            [new("bow", "Longbow", LoadKind.Oversized)]),
        new("scholar", "Scholar applicant", "Magic-User", 1, new(10, 14, 12, 9, 10, 11), FormationRole.MagicUser,
            [new("book", "Spellbook", LoadKind.Ordinary)]),
        new Adventurer("linkboy", "Linkboy applicant", "Linkboy", 0, new(9, 10, 9, 12, 10, 9), FormationRole.Support, [])
            { Kind = HireKind.Linkboy },
        new("specialist", "Specialist applicant", "Specialist", 1, new(11, 12, 10, 14, 10, 12), FormationRole.Ranged,
            [new("sling", "Sling", LoadKind.Ordinary)]),
        new("cleric", "Cleric applicant", "Cleric", 1, new(11, 10, 14, 9, 12, 13), FormationRole.Melee,
            [new("mace", "Mace", LoadKind.Ordinary) { MeleeWeapon = MeleeWeapon.Mace }])
    ];

    public static Item Shield { get; } = new("shield", "Shield", LoadKind.Ordinary);
    public static Item Treasure { get; } = new("treasure", "Treasure", LoadKind.Ordinary);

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
        int slot = Applicants.IndexOf(template);
        var identity = ApplicantNames.For(campaignSeed ?? 0, number, slot, Applicants.Length);
        template = template with { Name = identity.Name, PortraitVariant = identity.PortraitVariant };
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
        if (number <= 1) return template with
            { AuthoredPersona = template.Id is "fighter" or "scholar" or "specialist" or "cleric" };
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
