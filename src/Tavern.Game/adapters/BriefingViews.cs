using System.Linq;
using Godot;
using Tavern.Core.Expeditions;

namespace Tavern.Game;

public partial class TownScreen
{
    private void DrawBriefingChoices(Control sheet, BriefingOptions options)
    {
        var firstGoal = options.Goals[0];
        var current = draftBriefing ?? new ExpeditionBriefing(firstGoal.Goal, firstGoal.Variations[0],
            options.Caution.Contains(ExpeditionCaution.Usual) ? ExpeditionCaution.Usual : options.Caution[0], firstGoal.TargetId);
        var goal = options.Goals.First(choice => choice.Goal == current.Goal && choice.TargetId == current.TargetId);
        RowTitle(sheet, "Main goal", true);
        foreach (var choice in options.Goals)
        {
            ButtonFor(sheet, choice.Name, () => Change(() => draftBriefing = current with
            {
                Goal = choice.Goal,
                TargetId = choice.TargetId,
                Variation = choice == goal ? current.Variation : choice.Variations[0]
            }), draftBriefing != null && choice == goal, paper: true);
        }

        var defaults = BriefingRow(sheet);
        ButtonFor(defaults, "Use default orders", () => Change(() => SetOrders(ExpeditionOrder.Explore)),
            draftBriefing == null && order == ExpeditionOrder.Explore, paper: true).SizeFlagsHorizontal = SizeFlags.ExpandFill;
        ButtonFor(defaults, "Bring everyone back", () => Change(() => SetOrders(ExpeditionOrder.BringEveryoneBack)),
            draftBriefing == null && order == ExpeditionOrder.BringEveryoneBack, paper: true).SizeFlagsHorizontal = SizeFlags.ExpandFill;

        void SetOrders(ExpeditionOrder choice)
        {
            if (!options.CanChooseEntry)
            {
                SelectDestination(destinationId!, choice);
                return;
            }
            // Timed expeditions require a briefing. Carry the watch through both shortcuts.
            var approach = choice == ExpeditionOrder.BringEveryoneBack ? GoalVariation.ReturnSafely : GoalVariation.Standard;
            draftBriefing = new ExpeditionBriefing(ExpeditionGoal.Explore, approach) { EntryWatch = current.EntryWatch };
        }

        if (draftBriefing == null && order == ExpeditionOrder.BringEveryoneBack) return;
        RowTitle(sheet, "Approach", true);
        var variations = new GridContainer { Columns = 2 };
        variations.AddThemeConstantOverride("h_separation", 6);
        variations.AddThemeConstantOverride("v_separation", 6);
        sheet.AddChild(variations);
        foreach (var variation in goal.Variations)
            ButtonFor(variations, Words(variation), () => Change(() => draftBriefing = current with { Variation = variation }),
                current.Variation == variation, paper: true).SizeFlagsHorizontal = SizeFlags.ExpandFill;

        RowTitle(sheet, "Caution", true);
        var caution = BriefingRow(sheet);
        foreach (var choice in options.Caution)
            ButtonFor(caution, Words(choice), () => Change(() => draftBriefing = current with { Caution = choice }),
                current.Caution == choice, paper: true).SizeFlagsHorizontal = SizeFlags.ExpandFill;

        if (!options.IndividualInstructions.IsEmpty) RowTitle(sheet, "Individual instructions", true);
        foreach (var subject in options.IndividualInstructions)
        {
            Note(sheet, subject.Name, true);
            var instruction = current.IndividualInstructions.FirstOrDefault(item => item.SubjectId == subject.SubjectId);
            var otherInstructions = current.IndividualInstructions.RemoveAll(item => item.SubjectId == subject.SubjectId);
            var choices = BriefingRow(sheet);
            ButtonFor(choices, "No instruction", () => Change(() => draftBriefing = current with
            {
                IndividualInstructions = otherInstructions
            }), instruction == null, paper: true).SizeFlagsHorizontal = SizeFlags.ExpandFill;
            foreach (var choice in subject.Choices)
                ButtonFor(choices, Words(choice), () => Change(() => draftBriefing = current with
                {
                    IndividualInstructions = otherInstructions.Add(new(subject.SubjectId, choice))
                }), instruction?.Choice == choice, paper: true).SizeFlagsHorizontal = SizeFlags.ExpandFill;
        }

        if (options.ConditionalReturns.IsEmpty) return;
        RowTitle(sheet, "Conditional return", true);
        ButtonFor(sheet, "No conditional return", () => Change(() => draftBriefing = current with { ReturnWhenSeenId = null }),
            current.ReturnWhenSeenId == null, paper: true);
        foreach (var option in options.ConditionalReturns)
            ButtonFor(sheet, option.Name, () => Change(() => draftBriefing = current with { ReturnWhenSeenId = option.TargetId }),
                current.ReturnWhenSeenId == option.TargetId, paper: true);
    }

    private static HBoxContainer BriefingRow(Control parent)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 6);
        parent.AddChild(row);
        return row;
    }

    private void DrawBriefingSummary(Control panel, string destination, ExpeditionBriefing briefing, bool paper = false)
    {
        var site = view.Destinations.FirstOrDefault(item => item.Id == destination);
        if (site?.Megadungeon is { } map && briefing.TargetId is { } targetId)
        {
            var region = map.Regions.FirstOrDefault(r => r.Id == targetId);
            Note(panel, region == null ? "Target · Previously reported region" : $"Target · {region.Name}", paper);
            return;
        }
        var options = site?.RecordedBriefings ?? BriefingOptions.Empty;
        var goal = options.Goals.FirstOrDefault(choice => choice.Goal == briefing.Goal && choice.TargetId == briefing.TargetId);
        Note(panel, $"Goal · {goal?.Name ?? Words(briefing.Goal)}", paper);
        Note(panel, $"Approach · {Words(briefing.Variation)}", paper);
        Note(panel, $"Caution · {Words(briefing.Caution)}", paper);
        foreach (var instruction in briefing.IndividualInstructions)
        {
            var subject = options.IndividualInstructions.FirstOrDefault(choice => choice.SubjectId == instruction.SubjectId);
            Note(panel, $"{subject?.Name ?? Words(instruction.SubjectId)} · {Words(instruction.Choice)}", paper);
        }

        if (briefing.ReturnWhenSeenId is { } target)
        {
            var option = options.ConditionalReturns.FirstOrDefault(choice => choice.TargetId == target);
            Note(panel, option?.Name ?? $"Head home when you see {Words(target)}", paper);
        }
    }
}
