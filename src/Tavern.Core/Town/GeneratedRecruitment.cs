using System;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using Tavern.Core.Simulation;

namespace Tavern.Core.Town;

public enum RecruitAbility { Strength, Intelligence, Willpower, Agility, Toughness, Leadership }
public enum HireKind { Adventurer, Linkboy, Labourer, Infantry, Marksman, Polearm }

public static class GeneratedRecruitment
{
    public static int PortraitCount(HireKind kind, RecruitPortraitVariant variant) =>
        variant == RecruitPortraitVariant.Female && kind is HireKind.Adventurer or HireKind.Marksman or HireKind.Polearm ? 3 : 2;

    public const int ClassedApplicants = 4;
    public const int PreferredFaces = 3;
    public const int ClassDrawFaces = 4;

    public static ImmutableArray<HireKind> StandingKinds { get; } =
        [HireKind.Infantry, HireKind.Marksman, HireKind.Polearm];

    private static readonly (string Name, int[] Weights)[] Classes =
    [
        ("Fighter", [1, 0, 0, 2, 2, 0]),
        ("Specialist", [0, 1, 0, 2, 0, 1]),
        ("Magic-User", [0, 2, 0, 1, 0, 0]),
        ("Cleric", [0, 0, 2, 0, 1, 1])
    ];

    public static (string Preferred, string Alternative) ClassesFor(RecruitAbility first, RecruitAbility second,
        RecruitAbility third)
    {
        var choices = Classes.OrderByDescending(option =>
        {
            int primary = option.Weights[(int)first], secondary = option.Weights[(int)second],
                tertiary = option.Weights[(int)third];
            return (3 * primary + 2 * secondary + tertiary, primary, secondary, tertiary);
        }).Take(2).ToArray();
        return (choices[0].Name, choices[1].Name);
    }

    public static ImmutableArray<RecruitAbility> Rank(AbilityScores abilities, ref Dice dice)
    {
        var order = Enum.GetValues<RecruitAbility>();
        for (int index = order.Length - 1; index > 0; index--)
        {
            int swap = dice.Roll(index + 1) - 1;
            (order[index], order[swap]) = (order[swap], order[index]);
        }
        return Rank(abilities, order);
    }

    internal static ImmutableArray<RecruitAbility> Rank(AbilityScores abilities, RecruitAbility[] tieOrder)
    {
        int[] scores = [abilities.Strength, abilities.Intelligence, abilities.Willpower, abilities.Agility,
            abilities.Toughness, abilities.Leadership];
        return [.. tieOrder.OrderByDescending(ability => scores[(int)ability]).Take(3)];
    }

    public static string DrawClass(ImmutableArray<RecruitAbility> ranking, int draw)
    {
        var (preferred, alternative) = ClassesFor(ranking[0], ranking[1], ranking[2]);
        return draw is >= 1 and <= PreferredFaces ? preferred : draw == ClassDrawFaces ? alternative :
            throw new ArgumentOutOfRangeException(nameof(draw));
    }

    public static ImmutableArray<string> Targets { get; } =
        ["Fighter", "Specialist", "Magic-User", "Cleric", "Linkboy", "Labourer", "Infantry", "Marksman", "Polearm"];

    internal static ImmutableArray<Adventurer> Call(HiringNamePack names, ulong seed, int number, string? target)
    {
        if (target is null || Classes.Any(c => c.Name == target))
        {
            var people = Cohort(names, seed, number, target);
            if (target != null) return people[..ClassedApplicants];
            var dice = new Dice(seed ^ (ulong)number ^ 0x4D5553544552UL);
            return people.Add(Mercenary(StandingKinds[dice.Roll(StandingKinds.Length) - 1]));
        }
        var kind = Enum.Parse<HireKind>(target);
        return StandingKinds.Contains(kind) ? [Mercenary(kind)] :
            [Cohort(names, seed, number, null).Single(a => a.Kind == kind)];

        Adventurer Mercenary(HireKind role) =>
            Standing(names, seed ^ 0x43414C4CUL, role, number, "call-");
    }

    private static ImmutableArray<Adventurer> Cohort(HiringNamePack names, ulong seed, int number, string? target)
    {
        var profiles = ImmutableArray.CreateBuilder<Adventurer>(ClassedApplicants + 2);
        for (int slot = 0; slot < ClassedApplicants; slot++)
        {
            var dice = new Dice(seed ^ unchecked((ulong)number * 0xD6E8FEB86659FD93UL +
                (ulong)(slot + 1) * 0xA0761D6478BD642FUL));
            var scores = new AbilityScores(dice.ThreeD6(), dice.ThreeD6(), dice.ThreeD6(), dice.ThreeD6(),
                dice.ThreeD6(), dice.ThreeD6());
            string characterClass = target ?? DrawClass(Rank(scores, ref dice), dice.Roll(ClassDrawFaces));
            bool archer = characterClass == "Fighter" && dice.Roll(2) == 1;
            var template = TownFixtures.Applicants.First(a => a.Class == characterClass &&
                (a.Class != "Fighter" || (a.Role == FormationRole.Ranged) == archer));
            string id = CohortId($"recruit-{slot + 1}", number);
            var (name, portrait, origin, portraitIndex) = ApplicantNames.ForGenerated(names, seed, number, slot, ClassedApplicants + 2);
            var person = template with
            {
                Id = id, Name = name, PortraitVariant = portrait, PortraitIndex = portraitIndex, OriginId = origin,
                Abilities = scores, Equipped = Kit(id, template.Equipped)
            };
            if (characterClass == "Specialist")
                person = person with { SkillIncreases = SpecialistSkills.Allocate(person.SkillIncreases, 4, ref dice) };
            if (characterClass == "Magic-User")
                person = person with { Spellbook = WizardResearch.StartingBook(ref dice) };
            profiles.Add(person);
        }
        var linkboy = TownFixtures.Applicants.Single(a => a.Kind == HireKind.Linkboy);
        profiles.Add(Support(linkboy, ClassedApplicants));
        profiles.Add(Support(linkboy with { Id = "labourer", Class = "Labourer", Kind = HireKind.Labourer,
            Abilities = new(12, 10, 10, 10, 12, 10) }, ClassedApplicants + 1));
        return profiles.MoveToImmutable();

        Adventurer Support(Adventurer template, int slot)
        {
            var (name, portrait, origin, portraitIndex) =
                ApplicantNames.ForGenerated(names, seed, number, slot, ClassedApplicants + 2, template.Kind);
            string id = CohortId(template.Id, number);
            return template with { Id = id, Name = name, PortraitVariant = portrait, PortraitIndex = portraitIndex,
                OriginId = origin, Equipped = Kit(id, template.Equipped) };
        }
    }

    internal static Adventurer Standing(HiringNamePack names, ulong seed, HireKind kind, int serial, string prefix = "")
    {
        FormationRole role = kind == HireKind.Marksman ? FormationRole.Ranged : FormationRole.Melee;
        var items = kind switch
        {
            HireKind.Infantry => ImmutableArray.Create(
                new Item("sidesword", "Sidesword", LoadKind.Ordinary) { MeleeWeapon = MeleeWeapon.Sword },
                new Item("buckler", "Buckler", LoadKind.Ordinary)),
            HireKind.Marksman =>
            [
                new("longbow", "Longbow", LoadKind.Oversized),
                new("quiver", "Quiver with 20 arrows", LoadKind.Ordinary),
                new("dagger", "Dagger", LoadKind.Ordinary) { MeleeWeapon = MeleeWeapon.Dagger }
            ],
            HireKind.Polearm =>
            [
                new("halberd", "Halberd", LoadKind.Oversized) { MeleeWeapon = MeleeWeapon.Polearm },
                new("dagger", "Dagger", LoadKind.Ordinary) { MeleeWeapon = MeleeWeapon.Dagger }
            ],
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        string id = CohortId(prefix + kind.ToString().ToLowerInvariant(), serial);
        var (name, portrait, origin, portraitIndex) = ApplicantNames.ForGenerated(names, seed ^ 0xE7037ED1A0B428DBUL, serial,
            StandingKinds.IndexOf(kind), StandingKinds.Length, kind);
        return new(id, name, "Warrior", 0, new(10, 10, 10, 10, 10, 10), role,
            Kit(id, items.Add(new("padded-doublet", "Padded doublet", LoadKind.Ordinary))))
            { Kind = kind, PortraitVariant = portrait, PortraitIndex = portraitIndex, OriginId = origin };
    }

    public static string CohortId(string id, int number) => number <= 1 ? id :
        id + "@" + number.ToString(CultureInfo.InvariantCulture);

    private static ImmutableArray<Item> Kit(string id, ImmutableArray<Item> items) =>
        items.Select(item => item with { Id = id + "-" + item.Id }).ToImmutableArray();
}
