using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Linq;
using Tavern.Core.Content;
using Tavern.Core.Simulation;

namespace Tavern.Core.Town;

public enum RecruitAbility { Strength, Intelligence, Willpower, Agility, Toughness, Leadership }
public enum HireKind { Adventurer, Linkboy, Labourer, Infantry, Marksman, Polearm }

public static class GeneratedRecruitment
{
    // Includes optional outfits so existing saves can retain their original selection.
    public static int PortraitCount(HireKind kind, RecruitPortraitVariant variant) =>
        variant == RecruitPortraitVariant.Female && kind is HireKind.Adventurer or HireKind.Marksman or HireKind.Polearm ? 3 : 2;

    internal static int RollPortrait(Dice dice, HireKind kind, RecruitPortraitVariant variant)
    {
        // Keep the seeded face. The third asset is an alternate outfit for the second.
        int index = dice.Roll(PortraitCount(kind, variant));
        return index == 3 ? 2 : index;
    }

    public const int ClassedApplicants = 4;
    public static int PreferredFaces => RecruitmentRules.Current.PreferredFaces;
    public static int ClassDrawFaces => RecruitmentRules.Current.ClassDrawFaces;

    public static ImmutableArray<HireKind> SoldierKinds { get; } =
        [HireKind.Infantry, HireKind.Marksman, HireKind.Polearm];

    internal sealed record ClassWeight(string Name, Dictionary<string, int> Weights);
    private static readonly (string Name, int[] Weights)[] Classes =
        LoadWeights(GameData.Read<ClassWeight[]>("characters/class-weights.json"));

    internal static (string Name, int[] Weights)[] LoadWeights(ClassWeight[] rows)
    {
        const string path = "content/characters/class-weights.json";
        var abilities = Enum.GetNames<RecruitAbility>();
        if (rows.Length != 4 || !rows.Select(row => row?.Name).ToHashSet()
            .SetEquals(["Fighter", "Specialist", "Magic-User", "Cleric"]) ||
            rows.Any(row => row.Weights == null || !row.Weights.Keys.ToHashSet().SetEquals(abilities) ||
                row.Weights.Values.Any(value => value is < 0 or > 10000)))
            throw new InvalidDataException($"{path} requires four distinct classes with all six ability weights.");
        var classes = rows.Select(row => (row.Name, abilities.Select(key => row.Weights[key]).ToArray())).ToArray();
        // General calls reroll abilities until the selected class matches. Reject
        // unreachable classes up front so an edit cannot hang a recruitment call.
        var reachable = new HashSet<string>();
        var order = Enum.GetValues<RecruitAbility>();
        foreach (var first in order)
        foreach (var second in order)
        foreach (var third in order)
        {
            if (first == second || first == third || second == third) continue;
            var (preferred, alternative) = RankClasses(classes, first, second, third);
            reachable.Add(preferred);
            reachable.Add(alternative);
        }
        foreach (var row in rows)
            if (!reachable.Contains(row.Name)) throw new InvalidDataException($"{path} makes {row.Name} unreachable.");
        return classes;
    }

    public static (string Preferred, string Alternative) ClassesFor(RecruitAbility first, RecruitAbility second,
        RecruitAbility third) => RankClasses(Classes, first, second, third);

    private static (string Preferred, string Alternative) RankClasses((string Name, int[] Weights)[] classes,
        RecruitAbility first, RecruitAbility second, RecruitAbility third)
    {
        var choices = classes.OrderByDescending(option =>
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
        if (draw < 1 || draw > ClassDrawFaces) throw new ArgumentOutOfRangeException(nameof(draw));
        return draw <= PreferredFaces ? preferred : alternative;
    }

    public const string AnyClass = "Any class";
    public static ImmutableArray<string> CharacterClasses { get; } = [.. Classes.Select(c => c.Name)];
    public static ImmutableArray<string> Occupations { get; } =
        ["Linkboy", "Labourer", .. SoldierKinds.Select(k => k.ToString())];
    public static ImmutableArray<string> Targets { get; } = [.. CharacterClasses, .. Occupations];

    public const string AnyOccupation = "Any occupation";
    public static bool IsOccupation(string? target) =>
        target == AnyOccupation || target != null && Occupations.Contains(target);

    public static bool OpeningCall(int previousSearches, string? target) =>
        previousSearches == 0 && (target == null || target == AnyClass);

    public static int Chance(string target, bool improved) =>
        target != null && RecruitmentRules.Current.TargetChances.TryGetValue(target, out int chance) ?
            chance + (improved ? 1 : 0) : throw new ArgumentOutOfRangeException(nameof(target));

    public static (int First, int More) GeneralChances(string target, bool improved) => target switch
    {
        AnyClass => RecruitmentRules.Current.AnyClass.For(improved),
        AnyOccupation => RecruitmentRules.Current.AnyOccupation.For(improved),
        _ => throw new ArgumentOutOfRangeException(nameof(target))
    };

    private static int Count(string target, bool improved, ref Dice dice)
    {
        if (target is AnyClass or AnyOccupation)
        {
            var (first, more) = GeneralChances(target, improved);
            // Keep the first character check on its own die even at 6/6, so
            // improving the same search can never lose an extra applicant.
            if (target == AnyClass && dice.Roll(6) > first) return 0;
            int total = 1;
            while (dice.Roll(6) <= more) total++;
            return total;
        }

        int roll = dice.Roll(6);
        if (roll > Chance(target, improved)) return 0;
        if (Chance(target, false) == 1) return 1;
        // A natural one grants the next person outright. Roll again only to extend the chain.
        int count = 1;
        while (roll == 1)
        {
            count++;
            roll = dice.Roll(6);
        }
        return count;
    }

    private static string Pick(ImmutableArray<string> options, bool improved, ref Dice dice)
    {
        int draw = dice.Roll(options.Sum(job => Chance(job, improved)));
        foreach (string job in options)
            if ((draw -= Chance(job, improved)) <= 0) return job;
        throw new InvalidOperationException("Invalid recruitment weights.");
    }

    internal static ImmutableArray<Adventurer> Call(HiringNamePack names, ulong seed, int number, string? target, bool advertise)
    {
        target ??= AnyClass;
        bool opening = OpeningCall(number - 1, target);
        var roll = new Dice(seed ^ ((ulong)number << 32) ^ 0x4558545241UL);
        int count = opening ? ClassedApplicants : Count(target, advertise, ref roll);
        var roles = new Dice(seed ^ ((ulong)number << 32) ^ 0x524F4C4553UL);
        if (!IsOccupation(target))
            return Cohort(names, seed, number, target, count, opening, advertise, ref roles);

        var people = ImmutableArray.CreateBuilder<Adventurer>(count);
        for (int slot = 0; slot < count; slot++)
        {
            string job = target == AnyOccupation ? Pick(Occupations, advertise, ref roles) : target;
            var kind = Enum.Parse<HireKind>(job);
            string id = CohortId($"hand-{slot + 1}-{job.ToLowerInvariant()}", number);
            var (name, portrait, origin, portraitIndex) = ApplicantNames.ForGenerated(names, seed, number, slot, count, kind);
            var template = RecruitmentProfile.Retainers[kind];
            people.Add(template with { Id = id, Name = name, PortraitVariant = portrait, PortraitIndex = portraitIndex,
                OriginId = origin, Equipped = Kit(id, template.Equipped) });
        }
        return people.MoveToImmutable();
    }

    private static ImmutableArray<Adventurer> Cohort(HiringNamePack names, ulong seed, int number, string target,
        int classCount, bool opening, bool improved, ref Dice roles)
    {
        var profiles = ImmutableArray.CreateBuilder<Adventurer>(classCount);
        for (int slot = 0; slot < classCount; slot++)
        {
            var dice = new Dice(seed ^ unchecked((ulong)number * 0xD6E8FEB86659FD93UL +
                (ulong)(slot + 1) * 0xA0761D6478BD642FUL));
            // The opening four retain the campaign's original stat-led character generation.
            // For a weighted general search sample a compatible profile for the drawn class.
            string? requested = target == AnyClass && !opening ? Pick(CharacterClasses, improved, ref roles) : null;
            AbilityScores scores;
            string characterClass;
            do
            {
                scores = new AbilityScores(dice.ThreeD6(), dice.ThreeD6(), dice.ThreeD6(),
                    dice.ThreeD6(), dice.ThreeD6(), dice.ThreeD6());
                characterClass = target == AnyClass ? DrawClass(Rank(scores, ref dice), dice.Roll(ClassDrawFaces)) : target;
            } while (requested != null && requested != characterClass);
            bool archer = characterClass == "Fighter" && dice.Roll(RecruitmentRules.Current.FighterArcherOneIn) == 1;
            var template = TownFixtures.Applicants.First(a => a.Class == characterClass &&
                (a.Class != "Fighter" || (a.Role == FormationRole.Ranged) == archer));
            string id = CohortId($"recruit-{slot + 1}", number);
            // Preserve name assignments from the original six-slot opening draw.
            var (name, portrait, origin, portraitIndex) = ApplicantNames.ForGenerated(names, seed, number,
                slot, opening ? ClassedApplicants + 2 : classCount);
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

    public static string CohortId(string id, int number) => number <= 1 ? id :
        id + "@" + number.ToString(CultureInfo.InvariantCulture);

    private static ImmutableArray<Item> Kit(string id, ImmutableArray<Item> items) =>
        items.Select(item => item with { Id = id + "-" + item.Id }).ToImmutableArray();
}
