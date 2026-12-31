using System;
using Tavern.Core.Simulation;

namespace Tavern.Core.Expeditions;

public sealed record CastleForecast(long ArrivalTick, long EntryTick, long ReturnTick,
    int WaitWatches, int CampRationsPerPerson)
{
    public const string SiteId = "reifenstein";

    public static CastleForecast For(long departureTick, Watch? entryWatch)
    {
        if (departureTick < 0 || entryWatch is { } watch && !Enum.IsDefined(watch))
            throw new ArgumentOutOfRangeException();
        long arrival = checked(departureTick + 2);
        int wait = entryWatch == null ? 0 : Wait(arrival, entryWatch.Value);
        long entry = checked(arrival + wait);
        return new(arrival, entry, checked(entry + 3), wait, (int)(entry / 4 - arrival / 4));
    }

    internal static int Wait(long arrival, Watch order) => ((int)order + 4 - (int)(arrival % 4)) % 4;
}
