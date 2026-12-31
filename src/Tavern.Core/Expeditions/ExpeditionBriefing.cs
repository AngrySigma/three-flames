using System;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json.Serialization;
using Tavern.Core.Simulation;
using Tavern.Core.World;

namespace Tavern.Core.Expeditions;

public enum ExpeditionGoal { Explore, GetTheGold, RecoverKnownTarget, SurveySurface }
public enum GoalVariation { Standard, AvoidAddedLoads, CollectTreasure, ReturnSafely, MaximumHaul, FocusOnTarget, TakeOpportunities }
public enum ExpeditionCaution { Cautious, Usual, Bold }
public enum BriefingInstructionChoice { RecoverIfUseful, LeaveInPlace }

public sealed record ExpeditionBriefing(ExpeditionGoal Goal, GoalVariation Variation = GoalVariation.Standard,
    ExpeditionCaution Caution = ExpeditionCaution.Usual, string? TargetId = null, string? ReturnWhenSeenId = null)
{
    public ImmutableArray<BriefingInstruction> IndividualInstructions { get; init; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Watch? EntryWatch { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool AuthorizeRelease { get; init; }
}

public sealed record BriefingInstruction(string SubjectId, BriefingInstructionChoice Choice);
public sealed record BriefingGoalOption(ExpeditionGoal Goal, string Name, ImmutableArray<GoalVariation> Variations,
    string? TargetId = null);
public sealed record BriefingReturnOption(string TargetId, string Name);
public sealed record BriefingInstructionOption(string SubjectId, string Name, ImmutableArray<BriefingInstructionChoice> Choices);
public sealed record BriefingOptions(ImmutableArray<BriefingGoalOption> Goals, ImmutableArray<ExpeditionCaution> Caution,
    ImmutableArray<BriefingReturnOption> ConditionalReturns, ImmutableArray<BriefingInstructionOption> IndividualInstructions)
{
    public static BriefingOptions Empty { get; } = new([], [], [], []);
    public bool CanChooseEntry { get; init; }
    public bool CanAuthorizeRelease { get; init; }

    public static BriefingOptions For(TownState town, string destination, int? beforeTick = null)
    {
        if (MegadungeonEntrances.For(destination) is { } entrance)
            return MegadungeonMap.Known(town, entrance, beforeTick)
                ? MegadungeonMap.Reported(town, entrance, beforeTick).Goals(town.Beneath!) : Empty;
        var goals = ImmutableArray.Create<BriefingGoalOption>(
            new(ExpeditionGoal.Explore, "Explore", [GoalVariation.Standard, GoalVariation.AvoidAddedLoads,
                GoalVariation.CollectTreasure, GoalVariation.ReturnSafely]),
            new(ExpeditionGoal.GetTheGold, "Get the Gold", [GoalVariation.Standard, GoalVariation.MaximumHaul]));
        var caution = ImmutableArray.Create(ExpeditionCaution.Cautious, ExpeditionCaution.Usual, ExpeditionCaution.Bold);
        if (town.SiteFor(destination) is { } graph && town.KnowsDestination(destination))
        {
            var reports = town.Expeditions.Where(e => e.Entry.Destination == destination)
                .Select(town.ReportedEntry).SelectMany(e => e.Reports)
                .Where(r => beforeTick == null || r.ReturnTick < beforeTick)
                .OrderBy(r => r.ReturnTick).SelectMany(r => r.Log).ToArray();
            var known = reports.Select(o => o.Subject).ToHashSet(StringComparer.Ordinal);
            // Old receipts can contain orders that were legal before exhausted leads were retired.
            // For a new departure, resolve by observation time, even if a lost journal arrived late.
            if (beforeTick == null)
            {
                foreach (var cue in graph.AllCues().Where(c => c.Clears != null && known.Contains(c.Id)))
                    known.Remove(cue.Clears);
                foreach (var latest in reports.Where(o => o.Action is "DungeonPickupSeen" or "DungeonPickupPlaced"
                             or "DungeonPickupTaken" or "DungeonPickupSpent")
                         .GroupBy(o => o.Subject).Select(g => g.OrderBy(o => o.Tick).Last()))
                    if (latest.Action is "DungeonPickupTaken" or "DungeonPickupSpent") known.Remove(latest.Subject);
            }
            var targets = graph.Objectives.Where(o => known.Contains(o.Cue)).ToArray();
            return new(goals.AddRange(targets.Select(o => new BriefingGoalOption(ExpeditionGoal.RecoverKnownTarget,
                o.Name, [GoalVariation.Standard, GoalVariation.FocusOnTarget, GoalVariation.TakeOpportunities], o.Id))),
                caution, targets.Select(o => new BriefingReturnOption(o.Id, "Head home when you see " + o.Name)).ToImmutableArray(),
                graph.Pickups.Where(p => known.Contains(p.Id)).Select(p => new BriefingInstructionOption(p.Id, p.Name,
                    [BriefingInstructionChoice.RecoverIfUseful, BriefingInstructionChoice.LeaveInPlace])).ToImmutableArray())
            {
                CanChooseEntry = destination == CastleForecast.SiteId,
                CanAuthorizeRelease = destination == CastleForecast.SiteId &&
                    reports.Any(o => o is { Action: "DungeonCue", Subject: "rf-warning" }) &&
                    !reports.Any(o => o.Subject is "rf-released" or "rf-release")
            };
        }
        if (town.AuthoredQuarry is not { } site || site.Id != destination || !town.KnowsDestination(destination)) return Empty;
        var observations = town.Expeditions.Where(e => e.Entry.Destination == destination)
            .Select(town.ReportedEntry).SelectMany(e => e.Reports)
            .Where(r => beforeTick == null || r.ReturnTick < beforeTick).SelectMany(r => r.Log).ToArray();
        if (!observations.Any(o => o.BriefingTag == site.Stash.Id) ||
            beforeTick == null && observations.Any(site.ReportsStashDepleted)) return new(goals, caution, [], []);
        return new(goals.Add(new(ExpeditionGoal.RecoverKnownTarget, "Recover the tally stash",
            [GoalVariation.Standard, GoalVariation.FocusOnTarget, GoalVariation.TakeOpportunities], site.Stash.Id)),
            caution, [new(site.Stash.Id, "Head home when you see the tally stash")],
            [new(site.Stash.Id, "Tally stash", [BriefingInstructionChoice.RecoverIfUseful, BriefingInstructionChoice.LeaveInPlace])]);
    }

    public bool Supports(ExpeditionBriefing briefing) =>
        (briefing.EntryWatch == null || CanChooseEntry && Enum.IsDefined(briefing.EntryWatch.Value)) &&
        (!briefing.AuthorizeRelease || CanAuthorizeRelease && briefing is
            { Goal: ExpeditionGoal.Explore, Variation: GoalVariation.Standard, TargetId: null, ReturnWhenSeenId: null }) &&
        Caution.Contains(briefing.Caution) &&
        Goals.Any(g => g.Goal == briefing.Goal && g.TargetId == briefing.TargetId && g.Variations.Contains(briefing.Variation)) &&
        (briefing.ReturnWhenSeenId == null || ConditionalReturns.Any(option => option.TargetId == briefing.ReturnWhenSeenId)) &&
        !briefing.IndividualInstructions.IsDefault &&
        briefing.IndividualInstructions.All(instruction => instruction != null && IndividualInstructions.Any(option =>
            option.SubjectId == instruction.SubjectId && option.Choices.Contains(instruction.Choice))) &&
        briefing.IndividualInstructions.Select(instruction => instruction.SubjectId).Distinct().Count() ==
            briefing.IndividualInstructions.Length;
}
