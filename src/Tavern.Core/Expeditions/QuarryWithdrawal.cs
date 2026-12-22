using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Simulation;
using Tavern.Core.Town;
using static Tavern.Core.Expeditions.QuarryDelve;

namespace Tavern.Core.Expeditions;

public sealed record QuarryWithdrawal(bool CoverFailsAfterFirstRound = false);

public sealed record PursuitStep(int Tick, int Round, string GroupLeader, int Pace, int Roll,
    int LeadBefore, int? PursuerRoll, int PursuerPace)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public int LeadAfter => LeadBefore + Roll + Pace / 10 - (PursuerRoll is int d20 ? d20 + PursuerPace / 10 : 0);

    internal static PursuitStep RollStep(int tick, int round, TravelGroup group, int pace, int lead, bool opposed, ref Dice dice) =>
        new(tick, round, group.Members.First(m => m.Health.Mobile).Id, pace, dice.Roll(20), lead,
            opposed ? dice.Roll(20) : null, 90);
}

internal static class CoveredWithdrawal
{
    internal static TravelGroup? TryResolve(TravelGroup group, QuarryWithdrawal fixture, TownState town, int tick, ref Expedition trip, ref Dice dice)
    {
        var guardMembers = group.Members.Where(m => m.Health.CanFight &&
            town.Applicant(m.Id)!.Role == FormationRole.Melee).ToImmutableArray();
        if (guardMembers.IsEmpty) return null;
        var movingMembers = group.Members.RemoveRange(guardMembers);
        var runners = group with { Members = movingMembers };
        var guard = group with { Members = guardMembers };
        int guardPace = CarryPace(guard, town, out _);
        if (guardPace == 0) return null;

        var prepared = trip;
        runners = PrepareToCarry(runners.Observe(tick, "CoveredWithdrawal", Fork), town, tick, ref prepared, out int pace)
            .Observe(tick, "WithdrewUnderCover", Fork);
        if (pace == 0) return null;
        trip = prepared;
        guard = guard.Observe(tick, "CoveredWithdrawal", Fork).Observe(tick, "HeldRearGuard", Fork);
        int lead = 0, round = 1;
        while (true)
        {
            var progress = PursuitStep.RollStep(tick, round, runners, pace, lead, opposed: false, ref dice);
            trip = trip with { Pursuit = trip.Pursuit.Add(progress) };
            lead = progress.LeadAfter;
            if (lead > 20 + progress.PursuerPace / 10)
            {
                runners = ReachSurface(runners.Observe(tick, "RunnersCleared", Fork), tick, gallery: false);
                guard = Escape(guard.Observe(tick, "RearGuardBreakaway", Fork), tick,
                    guardPace, null, ref trip, ref dice, startingLead: 0, round: round + 1, gallery: true);
                break;
            }
            if (fixture.CoverFailsAfterFirstRound)
            {
                runners = Escape(runners.Observe(tick, "CoverFailed", Fork), tick, pace, null,
                    ref trip, ref dice, startingLead: lead, round: round + 1, gallery: false);
                guard = ReachSurface(guard.Observe(tick, "CoverFailed", Fork), tick, gallery: true);
                break;
            }
            round++;
        }
        trip = trip with { Fugitive = guard };
        return runners;
    }
}
