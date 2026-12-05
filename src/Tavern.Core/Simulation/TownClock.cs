using System.Collections.Immutable;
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
        return staged with { Expeditions = trips, Tick = checked(openingTick + 1) };
    }
}
