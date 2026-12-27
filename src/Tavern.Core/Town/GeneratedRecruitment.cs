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

    public const string AnyClass = "Any class";
    public static ImmutableArray<string> CharacterClasses { get; } = [.. Classes.Select(c => c.Name)];
    public static ImmutableArray<string> Occupations { get; } =
        ["Linkboy", "Labourer", .. StandingKinds.Select(k => k.ToString())];
    public static ImmutableArray<string> Targets { get; } = [.. CharacterClasses, .. Occupations];

    // The extra roll is independent of the regular applicants and of offer rolls.
    public static int ExtraChanceInSix(string target) => target switch
    {
        "Magic-User" => 1, "Cleric" => 2, "Specialist" => 3,
        "Fighter" or AnyClass => 4,
        _ when Occupations.Contains(target) => 5,
        _ => throw new ArgumentOutOfRangeException(nameof(target))
    };

    internal static ImmutableArray<Adventurer> Call(HiringNamePack names, ulong seed, int number, string? target, bool advertise)
    {
        if (target == null)
        {
            var dice = new Dice(seed ^ (ulong)number ^ 0x4D5553544552UL);
            return Cohort(names, seed, number, null)
                .Add(Support(names, seed, number, HireKind.Linkboy))
                .Add(Support(names, seed, number, HireKind.Labourer))
                .Add(Mercenary(StandingKinds[dice.Roll(StandingKinds.Length) - 1]));
        }
        var roll = new Dice(seed ^ ((ulong)number << 32) ^ 0x4558545241UL);
        bool extra = advertise && roll.Roll(6) <= ExtraChanceInSix(target);
        if (target == AnyClass || CharacterClasses.Contains(target))
        {
            int count = ClassedApplicants + (extra ? 1 : 0);
            return Cohort(names, seed, number, target == AnyClass ? null : target, count);
        }

        var kind = Enum.Parse<HireKind>(target);
        bool soldier = StandingKinds.Contains(kind);
        var first = soldier ? Mercenary(kind) : Support(names, seed, number, kind);
        if (!extra) return [first];
        var second = soldier ? Standing(names, seed ^ 0x4558545241UL, kind, number, "extra-") :
            Support(names, seed, number, kind, extra: true);
        return [first, second];

        Adventurer Mercenary(HireKind role) =>
            Standing(names, seed ^ 0x43414C4CUL, role, number, "call-");
    }

    private static ImmutableArray<Adventurer> Cohort(HiringNamePack names, ulong seed, int number, string? target,
        int classCount = ClassedApplicants)
    {
        var profiles = ImmutableArray.CreateBuilder<Adventurer>(classCount);
        for (int slot = 0; slot < classCount; slot++)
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
        return profiles.MoveToImmutable();
    }

    private static Adventurer Support(HiringNamePack names, ulong seed, int number, HireKind kind, bool extra = false)
    {
        var linkboy = TownFixtures.Applicants.Single(a => a.Kind == HireKind.Linkboy);
        var template = kind == HireKind.Linkboy ? linkboy : linkboy with
        {
            Id = "labourer", Class = "Labourer", Kind = HireKind.Labourer, Abilities = new(12, 10, 10, 10, 12, 10)
        };
        int slot = ClassedApplicants + (kind == HireKind.Linkboy ? 0 : 1);
        // An occupation-only call leaves the class slots free for another name.
        if (extra) slot = ClassedApplicants - 1;
        var (name, portrait, origin, portraitIndex) =
            ApplicantNames.ForGenerated(names, seed, number, slot, ClassedApplicants + 2, kind);
        string id = CohortId((extra ? "extra-" : "") + template.Id, number);
        return template with { Id = id, Name = name, PortraitVariant = portrait, PortraitIndex = portraitIndex,
            OriginId = origin, Equipped = Kit(id, template.Equipped) };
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
