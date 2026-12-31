using System;
using System.Collections.Generic;
using System.Linq;
using Tavern.Application;
using Tavern.Core.Expeditions;

namespace Tavern.Terminal;

internal static class BriefingMenu
{
    internal sealed record Choice(string Label, ExpeditionBriefing? Value, ExpeditionOrder? Order = null);
    internal sealed record Field(string Label, IReadOnlyList<Choice> Choices);

    internal static string ActionLabel(DestinationView destination) =>
        CastleMenu.Applies(destination) ? "Set expedition briefing and entry watch" :
        destination.Megadungeon == null ? "Set expedition briefing" : "Choose order or region target";

    internal static string OrderLabel(DestinationView destination, ExpeditionOrder order, ExpeditionBriefing? briefing)
    {
        if (briefing?.AuthorizeRelease == true) return "Final release authorized";
        if ((destination.Megadungeon != null || CastleMenu.Applies(destination)) && briefing != null)
            return destination.Briefings.Goals.FirstOrDefault(g =>
                g.Goal == briefing.Goal && g.TargetId == briefing.TargetId)?.Name ?? Program.OrderName(order);
        return Program.OrderName(order);
    }

    internal static IReadOnlyList<Field> Fields(DestinationView destination, Choice? choice)
    {
        var options = destination.Briefings;
        var selected = choice?.Value;
        var firstGoal = options.Goals[0];
        var current = selected ?? new ExpeditionBriefing(firstGoal.Goal, firstGoal.Variations[0],
            options.Caution.Contains(ExpeditionCaution.Usual) ? ExpeditionCaution.Usual : options.Caution[0], firstGoal.TargetId);
        var goal = options.Goals.First(g => g.Goal == current.Goal && g.TargetId == current.TargetId);
        if (destination.Megadungeon != null)
        {
            var orders = options.Goals.Where(g => g.TargetId == null || BeneathMenu.CanTarget(destination, g.TargetId))
                .Select(g => new Choice(BeneathMenu.GoalLabel(destination, g), current with
                    { Goal = g.Goal, TargetId = g.TargetId, Variation = g.Variations[0] })).ToList();
            orders.Insert(1, new("Bring everyone back", null, ExpeditionOrder.BringEveryoneBack));
            string label = choice?.Order is { } order ? Program.OrderName(order) : goal.Name;
            List<Field> regional = [new($"Order or target · {label}", orders)];
            if (choice?.Order == null && current.Goal != ExpeditionGoal.SurveySurface && options.Caution.Length > 1)
                regional.Add(new($"Caution · {current.Caution}", options.Caution
                    .Select(c => new Choice(c.ToString(), current with { Caution = c })).ToArray()));
            return regional;
        }
        // A release order replaces all other objectives. Changing the goal or approach withdraws it.
        var ordinary = current with { AuthorizeRelease = false };
        List<Field> fields =
        [
            new($"Goal · {goal.Name}", options.Goals.Select(g => new Choice(g.Name, g == goal ? ordinary : ordinary with
                { Goal = g.Goal, TargetId = g.TargetId, Variation = g.Variations[0] })).ToArray()),
            new($"Approach · {Variation(current.Variation)}", goal.Variations
                .Select(v => new Choice(Variation(v), ordinary with { Variation = v })).ToArray()),
            new($"Caution · {current.Caution}", options.Caution
                .Select(c => new Choice(c.ToString(), current with { Caution = c })).ToArray())
        ];
        if (CastleMenu.Applies(destination)) fields.AddRange(CastleMenu.Orders(destination, current));
        foreach (var instruction in options.IndividualInstructions)
        {
            var existing = current.IndividualInstructions.FirstOrDefault(i => i.SubjectId == instruction.SubjectId);
            var other = current.IndividualInstructions.RemoveAll(i => i.SubjectId == instruction.SubjectId);
            fields.Add(new($"{instruction.Name} · {Instruction(existing?.Choice)}",
                [new("No individual instruction", ordinary with { IndividualInstructions = other }), .. instruction.Choices
                    .Select(c => new Choice(Instruction(c), ordinary with
                    { IndividualInstructions = other.Add(new(instruction.SubjectId, c)) }))]));
        }
        if (!options.ConditionalReturns.IsEmpty)
            fields.Add(new($"Conditional return · {ReturnLabel(options, current.ReturnWhenSeenId)}",
                [new("No condition", ordinary with { ReturnWhenSeenId = null }), .. options.ConditionalReturns
                    .Select(r => new Choice(r.Name, ordinary with { ReturnWhenSeenId = r.TargetId }))]));
        if (selected != null)
            fields.Add(new("Clear briefing", [new("Use destination orders", null)]));
        return fields;
    }

    internal static IEnumerable<string> Summary(BriefingOptions options, ExpeditionBriefing? briefing)
    {
        if (briefing == null) yield break;
        string goal = options.Goals.FirstOrDefault(g => g.Goal == briefing.Goal && g.TargetId == briefing.TargetId)?.Name ??
            (briefing.TargetId is { } target ? $"Recover {target}" :
                briefing.Goal == ExpeditionGoal.GetTheGold ? "Get the Gold" : "Explore");
        if (briefing.Goal == ExpeditionGoal.SurveySurface)
        {
            yield return $"Briefing · {goal}";
            yield break;
        }
        yield return $"Briefing · {goal} · {Variation(briefing.Variation)} · {briefing.Caution}";
        foreach (var instruction in briefing.IndividualInstructions)
        {
            string subject = options.IndividualInstructions.FirstOrDefault(i => i.SubjectId == instruction.SubjectId)?.Name ??
                instruction.SubjectId;
            yield return $"  {subject} · {Instruction(instruction.Choice)}";
        }
        if (briefing.ReturnWhenSeenId != null)
            yield return $"  {ReturnLabel(options, briefing.ReturnWhenSeenId)}";
    }

    private static string ReturnLabel(BriefingOptions options, string? id) => id == null ? "No condition" :
        options.ConditionalReturns.FirstOrDefault(r => r.TargetId == id)?.Name ?? $"Head home when you see {id}";

    private static string Instruction(BriefingInstructionChoice? choice) => choice switch
    {
        BriefingInstructionChoice.RecoverIfUseful => "Recover if useful",
        BriefingInstructionChoice.LeaveInPlace => "Leave in place",
        _ => "No individual instruction"
    };

    private static string Variation(GoalVariation variation) => variation switch
    {
        GoalVariation.AvoidAddedLoads => "Avoid added loads",
        GoalVariation.CollectTreasure => "Collect treasure",
        GoalVariation.ReturnSafely => "Return safely",
        GoalVariation.MaximumHaul => "Maximum haul",
        GoalVariation.FocusOnTarget => "Focus on target",
        GoalVariation.TakeOpportunities => "Take opportunities",
        _ => variation.ToString()
    };
}
