using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;

namespace Tavern.Core.Town;

// Opening collection for an authored scenario. Recovered books add to it in town.
public sealed record ResearchConditions(int StartingLibrarySilver);
public enum ResearchStatus { InProgress, Learned, TooShort, Interrupted }
public sealed record ResearchPeriod(string WizardId, string Subject, int StartTick, int CommittedDays,
    ResearchStatus Status, int? EndTick);
public sealed record ResearchAttempt(ResearchPeriod Period, int RequiredDays);

public static class WizardResearch
{
    // Researchable spellbook entries. The first tier follows the §10.1 shortlist.
    // The higher tiers are provisional Vogelfrei fixtures for levels 3–6.
    private static readonly string[][] Spells =
    [
        ["Charm Person", "Comprehend Languages", "Detect Magic", "Enlarge", "Faerie Fire", "Feather Fall",
         "Floating Disc", "Identify", "Light", "Magic Missile", "Shield", "Sleep", "Spider Climb"],
        ["Invisibility", "Knock", "Web"],
        ["Dispel Magic", "Fly", "Water Breathing"]
    ];

    public static int SpellLevel(string spell) => Array.FindIndex(Spells, tier => tier.Contains(spell)) + 1;

    internal static ImmutableArray<string> StartingBook(ref Dice dice)
    {
        var pool = Spells[0].ToList();
        var first = pool[dice.Roll(pool.Count) - 1];
        pool.Remove(first);
        return [first, pool[dice.Roll(pool.Count) - 1]];
    }

    private static IEnumerable<string> Grants(TownState state, string id) =>
        state.Settlements().SelectMany(s => s.Awards).Where(a => a.Id == id)
            .Select(a => a.ResearchSubject).OfType<string>();

    internal static string? DrawSubject(TownState state, Adventurer wizard, int newLevel, ref Dice dice)
    {
        int spellLevel = (newLevel + 1) / 2;
        var unknown = Spells[spellLevel - 1].Except(wizard.Spellbook).Except(Grants(state, wizard.Id)).ToArray();
        return unknown.Length == 0 ? null : unknown[dice.Roll(unknown.Length) - 1];
    }

    internal static TownState CloseWatch(TownState town)
    {
        var occupied = new HashSet<string>(StringComparer.Ordinal);
        var attempts = town.Research.ToBuilder();
        for (int i = 0; i < attempts.Count; i++)
        {
            var attempt = attempts[i];
            var period = attempt.Period;
            if (period.Status != ResearchStatus.InProgress) continue;
            occupied.Add(period.WizardId);
            if (town.Tick - period.StartTick != 4L * period.CommittedDays) continue;
            var result = period.CommittedDays >= attempt.RequiredDays ? ResearchStatus.Learned : ResearchStatus.TooShort;
            attempts[i] = attempt with { Period = period with { Status = result, EndTick = town.Tick } };
        }
        town = town with { Research = attempts.ToImmutable() };

        // Include older outstanding grants, such as a study interrupted by dispatch.
        // A Wizard who just finished a period can start another on the following watch.
        var grants = town.Settlements().SelectMany(s => s.Awards).Where(a => a.ResearchSubject != null)
            .GroupBy(a => a.Id).OrderBy(group => group.Key, StringComparer.Ordinal);
        foreach (var group in grants)
        {
            if (occupied.Contains(group.Key) || town.Status(group.Key) != Whereabouts.InTown) continue;
            var wizard = town.Progress(group.Key).Person;
            string? subject = group.Select(a => a.ResearchSubject!).Except(wizard.Spellbook).FirstOrDefault();
            if (subject != null) town = Begin(town, wizard, subject);
        }
        return town;
    }

    private static TownState Begin(TownState town, Adventurer wizard, string subject)
    {
        int tier = SpellLevel(subject);
        int multiplier = town.ResearchLibrarySilver() < 1000 * tier ? 2 * tier : tier;
        int Days(int total) => Math.Max(1, total * multiplier - wizard.IntelligenceModifier);

        // Provisional Wizard preference: choose uniformly within the plausible duration
        // range. Planning and the private 3d6 requirement use independent saved streams.
        int shortest = Days(3);
        int longest = Math.Min(Days(18), (int.MaxValue - town.Tick) / 4);
        if (longest < shortest) return town;
        var planner = new Dice(town.ResearchPlanRandom ?? (town.CampaignSeed ^ 0xE7037ED1A0B428DBUL));
        int commitment = shortest + planner.Roll(longest - shortest + 1) - 1;
        var period = new ResearchPeriod(wizard.Id, subject, town.Tick, commitment, ResearchStatus.InProgress, null);

        var dice = new Dice(town.ResearchRandom ?? (town.CampaignSeed ^ 0xA0761D6478BD642FUL));
        int required = Days(dice.ThreeD6());
        return town with { ResearchPlanRandom = planner.State, ResearchRandom = dice.State,
            Research = town.Research.Add(new(period, required)) };
    }

    public static TownState Interrupt(TownState town, ImmutableArray<string> departing)
    {
        return town with { Research = town.Research.Select(a =>
            a.Period.Status == ResearchStatus.InProgress && departing.Contains(a.Period.WizardId)
                ? a with { Period = a.Period with { Status = ResearchStatus.Interrupted, EndTick = town.Tick } }
                : a).ToImmutableArray() };
    }
}
