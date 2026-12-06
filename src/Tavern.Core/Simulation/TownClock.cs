using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Town;
using Tavern.Core.Expeditions;

namespace Tavern.Core.Simulation;

public enum Watch { Morning, Afternoon, Evening, Night }

public readonly record struct TownClock(int Tick)
{
    public int DayIndex => Tick / 4;
    public Watch Watch => (Watch)(Tick % 4);
}

public sealed class CompletedWatch
{
    private readonly int openingTick;
    private readonly ImmutableArray<(int Index, Expedition Trip)> updates;

    public CompletedWatch(TownState opening)
    {
        openingTick = opening.Tick;
        var changes = ImmutableArray.CreateBuilder<(int, Expedition)>();
        for (int i = 0; i < opening.Expeditions.Length; i++)
        {
            var trip = opening.Expeditions[i];
            if (trip.Main != null || trip.Fugitive != null)
                changes.Add((i, ExpeditionTravel.Advance(trip, opening)));
        }
        updates = changes.ToImmutable();
    }

    public TownState CloseAfterPlayerAction(TownState staged)
    {
        if (staged.Tick != openingTick)
            throw new System.InvalidOperationException("Autonomous results belong to a different watch.");
        var trips = staged.Expeditions;
        foreach (var update in updates) trips = trips.SetItem(update.Index, update.Trip);
        var next = staged with { Expeditions = trips, Tick = checked(openingTick + 1) };
        int tick = next.Tick;
        var grants = updates.SelectMany(update => update.Trip.Entry.Reports)
            .Where(report => report.ReturnTick == tick).SelectMany(report => report.Settlement.Awards)
            .Where(award => award.ResearchSubject != null).Select(award => award.Id);
        next = WizardResearch.CloseWatch(next, grants);
        if (next.Tick % 4 != 0) return next;
        var payroll = next.WagesPaid.ToBuilder();
        foreach (var (id, agreement) in next.Negotiations)
        {
            if (!agreement.Hired || agreement.Pay.DailyWageSilver == 0 ||
                next.Status(id) is Whereabouts.ConfirmedDead or Whereabouts.Disappeared) continue;
            payroll.TryGetValue(id, out long previous);
            payroll[id] = checked(previous + agreement.Pay.DailyWageSilver);
        }
        return next with { WagesPaid = payroll.ToImmutable() };
    }
}
