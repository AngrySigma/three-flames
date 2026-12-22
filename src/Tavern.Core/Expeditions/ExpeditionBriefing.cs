using System;
using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Simulation;

namespace Tavern.Core.Expeditions;

public enum ExpeditionGoal { Explore, GetTheGold, RecoverKnownTarget }
public enum GoalVariation { Standard, AvoidAddedLoads, CollectTreasure, ReturnSafely, MaximumHaul, FocusOnTarget, TakeOpportunities }
public enum ExpeditionCaution { Cautious, Usual, Bold }
public enum BriefingInstructionChoice { RecoverIfUseful, LeaveInPlace }

public sealed record ExpeditionBriefing(ExpeditionGoal Goal, GoalVariation Variation = GoalVariation.Standard,
    ExpeditionCaution Caution = ExpeditionCaution.Usual, string? TargetId = null, string? ReturnWhenSeenId = null)
{
    public ImmutableArray<BriefingInstruction> IndividualInstructions { get; init; } = [];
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

    public static BriefingOptions For(TownState town, string destination, int? beforeTick = null)
    {
        var goals = ImmutableArray.Create<BriefingGoalOption>(
            new(ExpeditionGoal.Explore, "Explore", [GoalVariation.Standard, GoalVariation.AvoidAddedLoads,
                GoalVariation.CollectTreasure, GoalVariation.ReturnSafely]),
            new(ExpeditionGoal.GetTheGold, "Get the Gold", [GoalVariation.Standard, GoalVariation.MaximumHaul]));
        var caution = ImmutableArray.Create(ExpeditionCaution.Cautious, ExpeditionCaution.Usual, ExpeditionCaution.Bold);
        if (town.Dungeon is { } graph && graph.Id == destination && town.KnowsDestination(destination))
        {
            var known = town.Expeditions.Where(e => e.Entry.Destination == destination)
                .Select(town.ReportedEntry).SelectMany(e => e.Reports)
                .Where(r => beforeTick == null || r.ReturnTick < beforeTick)
                .SelectMany(r => r.Log).Select(o => o.Subject).ToHashSet(StringComparer.Ordinal);
            var targets = graph.Objectives.Where(o => known.Contains(o.Cue)).ToArray();
            return new(goals.AddRange(targets.Select(o => new BriefingGoalOption(ExpeditionGoal.RecoverKnownTarget,
                o.Name, [GoalVariation.Standard, GoalVariation.FocusOnTarget, GoalVariation.TakeOpportunities], o.Id))),
                caution, targets.Select(o => new BriefingReturnOption(o.Id, "Head home when you see " + o.Name)).ToImmutableArray(),
                graph.Pickups.Where(p => known.Contains(p.Id)).Select(p => new BriefingInstructionOption(p.Id, p.Name,
                    [BriefingInstructionChoice.RecoverIfUseful, BriefingInstructionChoice.LeaveInPlace])).ToImmutableArray());
        }
        if (town.AuthoredQuarry is not { } site || site.Id != destination || !town.KnowsDestination(destination)) return Empty;
        var stashReported = town.Expeditions.Where(e => e.Entry.Destination == destination)
            .Select(town.ReportedEntry).SelectMany(e => e.Reports)
            .Any(r => (beforeTick == null || r.ReturnTick < beforeTick) &&
                r.Log.Any(o => o.BriefingTag == site.Stash.Id));
        if (!stashReported) return new(goals, caution, [], []);
        return new(goals.Add(new(ExpeditionGoal.RecoverKnownTarget, "Recover the tally stash",
            [GoalVariation.Standard, GoalVariation.FocusOnTarget, GoalVariation.TakeOpportunities], site.Stash.Id)),
            caution, [new(site.Stash.Id, "Head home when you see the tally stash")],
            [new(site.Stash.Id, "Tally stash", [BriefingInstructionChoice.RecoverIfUseful, BriefingInstructionChoice.LeaveInPlace])]);
    }

    public bool Supports(ExpeditionBriefing briefing) =>
        Caution.Contains(briefing.Caution) &&
        Goals.Any(g => g.Goal == briefing.Goal && g.TargetId == briefing.TargetId && g.Variations.Contains(briefing.Variation)) &&
        (briefing.ReturnWhenSeenId == null || ConditionalReturns.Any(option => option.TargetId == briefing.ReturnWhenSeenId)) &&
        !briefing.IndividualInstructions.IsDefault &&
        briefing.IndividualInstructions.All(instruction => instruction != null && IndividualInstructions.Any(option =>
            option.SubjectId == instruction.SubjectId && option.Choices.Contains(instruction.Choice))) &&
        briefing.IndividualInstructions.Select(instruction => instruction.SubjectId).Distinct().Count() ==
            briefing.IndividualInstructions.Length;
}
