using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;

namespace Tavern.Core.Town;

// An authored project supplies the quote for a whole commitment. The Wizard chooses its duration.
public sealed record PaidResearchProject(string Subject, int CostSilver);
public sealed record ResearchConditions(int StartingLibrarySilver, PaidResearchProject? PaidProject = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsValid => StartingLibrarySilver >= 0 && (PaidProject == null ||
        (PaidProject.CostSilver > 0 && WizardResearch.SpellLevel(PaidProject.Subject) > 0));
}
public sealed record ResearchPlan(string Subject, int CommittedDays, int CostSilver);
public enum ResearchStatus { InProgress, Learned, TooShort, Interrupted }
public sealed record ResearchPeriod(string WizardId, string Subject, int StartTick, int CommittedDays,
    ResearchStatus Status, int? EndTick)
{
    public int CostSilver { get; init; }
}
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
            .ToLookup(a => a.Id, a => a.ResearchSubject!);
        var project = town.ResearchConditions?.PaidProject;
        foreach (var (id, agreement) in town.Negotiations)
        {
            if (!agreement.Hired || agreement.EndedTick != null || occupied.Contains(id) || (!grants.Contains(id) && project == null) ||
                Identification.Busy(town, id, town.Tick - 1) || town.Status(id) != Whereabouts.InTown) continue;
            var wizard = town.Progress(id).Person;
            if (wizard.Class != "Magic-User") continue;
            string? grant = grants[id].Except(wizard.Spellbook).FirstOrDefault();
            if (grant != null) town = Consider(town, wizard, grant, 0);
            else if (project != null && !wizard.Spellbook.Contains(project.Subject) &&
                SpellLevel(project.Subject) <= (wizard.Level + 1) / 2)
                town = Consider(town, wizard, project.Subject, project.CostSilver);
        }
        return town;
    }

    private static TownState Consider(TownState town, Adventurer wizard, string subject, int costSilver)
    {
        int tier = SpellLevel(subject);
        int multiplier = town.ResearchLibrarySilver() < 1000 * tier ? 2 * tier : tier;
        int Days(int total) => Math.Max(1, total * multiplier - wizard.IntelligenceModifier);

        var plans = town.PendingResearch;
        plans.TryGetValue(wizard.Id, out var waiting);
        ResearchPlan plan;
        if (waiting != null && waiting.Subject == subject)
            plan = waiting with { CostSilver = costSilver }; // A later level grant can cover this subject.
        else
        {
            int shortest = Days(3);
            int longest = Math.Min(Days(18), (int.MaxValue - town.Tick) / 4);
            if (longest < shortest) return town;
            var planner = new Dice(town.ResearchPlanRandom ?? (town.CampaignSeed ^ 0xE7037ED1A0B428DBUL));
            plan = new(subject, shortest + planner.Roll(longest - shortest + 1) - 1, costSilver);
            town = town with { ResearchPlanRandom = planner.State };
        }
        if (costSilver > 0 && town.PersonalSilver(wizard) < costSilver)
            return town with { PendingResearch = plans.SetItem(wizard.Id, plan) };
        if ((long)town.Tick + 4L * plan.CommittedDays > int.MaxValue) return town;

        var period = new ResearchPeriod(wizard.Id, subject, town.Tick, plan.CommittedDays, ResearchStatus.InProgress, null)
            { CostSilver = costSilver };
        var dice = new Dice(town.ResearchRandom ?? (town.CampaignSeed ^ 0xA0761D6478BD642FUL));
        int required = Days(dice.ThreeD6());
        return town with { ResearchRandom = dice.State, Research = town.Research.Add(new(period, required)),
            PendingResearch = waiting?.Subject == subject ? plans.Remove(wizard.Id) : plans };
    }

    public static TownState Interrupt(TownState town, ImmutableArray<string> departing)
    {
        return town with { Research = town.Research.Select(a =>
            a.Period.Status == ResearchStatus.InProgress && departing.Contains(a.Period.WizardId)
                ? a with { Period = a.Period with { Status = ResearchStatus.Interrupted, EndTick = town.Tick } }
                : a).ToImmutableArray() };
    }
}
