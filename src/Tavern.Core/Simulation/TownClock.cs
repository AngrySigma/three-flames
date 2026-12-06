using System;
using System.Collections.Generic;
using System.Linq;
using System.Collections.Immutable;
using Tavern.Core.Town;
using Tavern.Core.Expeditions;

namespace Tavern.Core.Simulation;

public enum Watch { Morning, Afternoon, Evening, Night }

public readonly record struct TownClock(int Tick)
{
    public int DayIndex => Tick / 4;
    public Watch Watch => (Watch)(Tick % 4);
}

internal delegate bool TryRecoverItem(string id, bool claim = true);

public sealed class CompletedWatch
{
    private readonly int openingTick;
    private readonly ImmutableArray<(int Index, Expedition Trip)> updates;

    public CompletedWatch(TownState opening)
    {
        openingTick = opening.Tick;
        var changes = ImmutableArray.CreateBuilder<(int, Expedition)>();
        HashSet<string>? recovered = null;
        // Discoveries remain available until someone takes the item. All groups
        // advancing this watch claim against the same physical inventory.
        bool TryRecover(string id, bool claim)
        {
            recovered ??= opening.Expeditions.SelectMany(e => e.Entry.Reports.SelectMany(r => r.Returned)
                    .Concat(new[] { e.Main, e.Fugitive }.OfType<TravelGroup>().SelectMany(g => g.Members)))
                .SelectMany(m => m.Loot).Select(item => item.Id)
                .Concat(opening.Expeditions.SelectMany(e => e.MissingJournals)).ToHashSet(StringComparer.Ordinal);
            return claim ? recovered.Add(id) : !recovered.Contains(id);
        }

        for (int i = 0; i < opening.Expeditions.Length; i++)
        {
            var trip = opening.Expeditions[i];
            if (trip.Main != null || trip.Fugitive != null)
                changes.Add((i, ExpeditionTravel.Advance(trip, opening, TryRecover)));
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
        if (next.Tick % 4 == 0)
        {
            var payroll = next.WagesPaid.ToBuilder();
            foreach (var (id, agreement) in next.Negotiations)
            {
                if (!agreement.Hired || agreement.Pay.DailyWageSilver == 0 ||
                    next.Status(id) is Whereabouts.ConfirmedDead or Whereabouts.Disappeared) continue;
                payroll.TryGetValue(id, out long previous);
                payroll[id] = checked(previous + agreement.Pay.DailyWageSilver);
            }
            next = next with { WagesPaid = payroll.ToImmutable() };
        }
        if (next.HolyWater is { } ritual) next = next with { HolyWater = ritual.AtBoundary(next) };
        return WizardResearch.CloseWatch(next);
    }
}
