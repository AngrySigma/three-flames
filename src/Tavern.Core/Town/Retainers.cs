using System;
using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;

namespace Tavern.Core.Town;

public sealed record RetainerAssignment(string RetainerId, string EmployerId);
public sealed record EmployerGroup(string EmployerId, int Allowance, ImmutableArray<string> RetainerIds);

public static class Retainers
{
    private const int BaseAllowance = 1;

    public static bool IsRetainer(Adventurer person) => person.Kind != HireKind.Adventurer;
    public static bool IsMercenary(Adventurer person) => GeneratedRecruitment.StandingKinds.Contains(person.Kind);
    public static int Allowance(Adventurer employer) => Math.Max(0, BaseAllowance + employer.LeadershipModifier);

    public static string? CheckEmployer(TownState town, string retainer, string employer)
    {
        if ((town.Applicant(retainer) ?? town.StandingApplicants().FirstOrDefault(candidate => candidate.Id == retainer))
            is not { } candidate || !IsRetainer(candidate))
            return "Select a retainer.";
        return CheckVacancy(town, employer, retainer);
    }

    public static string? CheckVacancy(TownState town, string employer, string? except = null)
    {
        if (string.IsNullOrEmpty(employer) || !town.ActiveHire(employer) || town.Status(employer) != Whereabouts.InTown ||
            IsRetainer(town.Progress(employer).Person))
            return "Select an adventurer in town as employer.";
        return Occupied(town, employer, except) < Allowance(town.Progress(employer).Person) ?
            null : "The employer has no retainer places left.";
    }

    // Keep the last assignment on file until a replacement is chosen.
    public static RetainerAssignment? CurrentAssignment(TownState town, string id) =>
        town.RetainerAssignments.FirstOrDefault(a => a.RetainerId == id && town.ActiveHire(a.EmployerId));

    public static TownState Assign(TownState town, RetainerAssignment assignment)
    {
        var others = town.RetainerAssignments.RemoveAll(a => a.RetainerId == assignment.RetainerId);
        return town with { RetainerAssignments = others.Add(assignment) };
    }

    private static int Occupied(TownState town, string employer, string? except = null) =>
        town.RetainerAssignments.Count(a => a.EmployerId == employer && a.RetainerId != except &&
            town.Status(a.RetainerId) != Whereabouts.ConfirmedDead);

    internal static string? Organize(TownState town, Adventurer[] members, out ImmutableArray<EmployerGroup> groups)
    {
        groups = [];
        var employers = members.Where(m => !IsRetainer(m)).Select(m =>
            new EmployerGroup(m.Id, Allowance(m), [])).ToArray();
        if (employers.Length is < 1 or > 4) return "Select one to four available adventurers.";
        var vacancies = employers.Select(e => e.Allowance - Occupied(town, e.EmployerId)).ToArray();

        // Reserve explicitly attached places first. A flat draft from an
        // older client can put an unattached hire into a remaining place.
        var support = members.Where(IsRetainer).Select(m =>
            (m.Id, Mercenary: IsMercenary(m), Assignment: CurrentAssignment(town, m.Id)))
            .OrderBy(m => m.Assignment == null);
        foreach (var member in support)
        {
            int index;
            if (member.Assignment is { } assignment)
            {
                index = Array.FindIndex(employers, e => e.EmployerId == assignment.EmployerId);
                if (index < 0) return "A retainer can only depart with their employer.";
            }
            else
            {
                if (member.Mercenary) return "Assign each mercenary to an employer before dispatch.";
                index = Array.FindIndex(vacancies, remaining => remaining > 0);
                if (index < 0) return "Select an employer with an available retainer place.";
                vacancies[index]--;
            }
            var owner = employers[index];
            if (owner.RetainerIds.Length >= owner.Allowance) return "An employer has too many retainers.";
            employers[index] = owner with { RetainerIds = owner.RetainerIds.Add(member.Id) };
        }
        groups = [.. employers];
        return null;
    }
}
