using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;

namespace Tavern.Core.Town;

// Scenario inputs until campaign scheduling and the starting collection are set.
public sealed record ResearchConditions(int StartingLibrarySilver, int? CommittedDays = null);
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

    public static long RecoveredBookValue(TownState state) => state.Settlements()
        .SelectMany(s => s.CommonProperty).Where(i => i.Kind == LootKind.Book).Sum(i => (long)i.SilverValue);

    private static string? NextSubject(TownState state, string id) =>
        Grants(state, id).Except(state.Progress(id).Person.Spellbook).FirstOrDefault();

    public static string? Check(TownState state, string id, int days)
    {
        if (days < 1 || (long)state.Tick + 4L * days > int.MaxValue) return "Choose a period within the campaign clock.";
        if (id == null || !state.IsHired(id) || state.Status(id) != Whereabouts.InTown) return "The researcher must be in town.";
        if (state.Research.Any(a => a.Period.WizardId == id && a.Period.Status == ResearchStatus.InProgress))
            return "Research is already in progress.";
        var subject = NextSubject(state, id);
        if (subject == null) return "There is no outstanding level-granted spell.";
        if (state.ResearchConditions == null && RecoveredBookValue(state) < 1000 * SpellLevel(subject))
            return "The opening library value is unspecified for this campaign.";
        return null;
    }

    public static TownState Begin(TownState state, string id, int days)
    {
        if (Check(state, id, days) is string error) throw new InvalidOperationException(error);
        string subject = NextSubject(state, id)!;
        int tier = SpellLevel(subject);
        long library = (state.ResearchConditions?.StartingLibrarySilver ?? 0L) + RecoveredBookValue(state);
        var dice = new Dice(state.ResearchRandom ?? (state.CampaignSeed ^ 0xA0761D6478BD642FUL));
        int baseDays = dice.ThreeD6() * tier;
        int required = Math.Max(1, baseDays * (library < 1000 * tier ? 2 : 1) - state.Progress(id).Person.IntelligenceModifier);
        var period = new ResearchPeriod(id, subject, state.Tick, days, ResearchStatus.InProgress, null);
        return state with { ResearchRandom = dice.State, Research = state.Research.Add(new(period, required)) };
    }

    internal static TownState CloseWatch(TownState town, IEnumerable<string> newlyGranted)
    {
        var available = newlyGranted.ToList();
        var attempts = town.Research.ToBuilder();
        for (int i = 0; i < attempts.Count; i++)
        {
            var attempt = attempts[i];
            var period = attempt.Period;
            if (period.Status != ResearchStatus.InProgress || town.Tick - period.StartTick != 4L * period.CommittedDays) continue;
            var result = period.CommittedDays >= attempt.RequiredDays ? ResearchStatus.Learned : ResearchStatus.TooShort;
            attempts[i] = attempt with { Period = period with { Status = result, EndTick = town.Tick } };
            if (result == ResearchStatus.Learned) available.Add(period.WizardId);
        }
        town = town with { Research = attempts.ToImmutable() };
        if (town.ResearchConditions?.CommittedDays is int days)
        {
            foreach (string wizard in available.Distinct())
                if (Check(town, wizard, days) == null)
                    town = Begin(town, wizard, days);
        }
        return town;
    }

    public static TownState Interrupt(TownState town, ImmutableArray<string> departing)
    {
        return town with { Research = town.Research.Select(a =>
            a.Period.Status == ResearchStatus.InProgress && departing.Contains(a.Period.WizardId)
                ? a with { Period = a.Period with { Status = ResearchStatus.Interrupted, EndTick = town.Tick } }
                : a).ToImmutableArray() };
    }
}
