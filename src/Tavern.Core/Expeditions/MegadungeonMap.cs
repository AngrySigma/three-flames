using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Simulation;
using Tavern.Core.World;

namespace Tavern.Core.Expeditions;

// A delivered route can be followed from either mouth, but a report of one
// entrance never identifies where the other one connects to the underground.
public sealed record MegadungeonMap(string? EntranceRegionId, ImmutableArray<DungeonRoom> Regions,
    ImmutableArray<DungeonEdge> Routes)
{
    public ImmutableArray<string> FieldNotes { get; init; } = [];

    public static bool Known(TownState town, MegadungeonEntrance entrance, int? beforeTick = null) =>
        town.Beneath != null && (town.RumourHistory.Any(h => h.Id == entrance.Rumour.Id &&
            (beforeTick == null || h.Tick < beforeTick)) ||
            town.Expeditions.Select(town.ReportedEntry).Any(entry => entrance.ReportedBy(beforeTick == null
                ? entry : entry with { Reports = [.. entry.Reports.Where(r => r.ReturnTick < beforeTick)] })));

    public static MegadungeonMap Reported(TownState town, MegadungeonEntrance entrance, int? beforeTick = null)
    {
        var site = town.Beneath!;
        var rooms = new HashSet<string>();
        var edges = new HashSet<string>();
        string? start = null;
        var fieldNotes = new Dictionary<string, Observation>();
        foreach (var trip in town.Expeditions.Where(e => MegadungeonEntrances.For(e.Entry.Destination) != null))
        foreach (var report in town.ReportedEntry(trip).Reports.Where(r => beforeTick == null || r.ReturnTick < beforeTick))
        foreach (var o in report.Log)
        {
            if (o.Subject is {} key && key.StartsWith("field-") && o.Action == "DungeonReport" && o.DungeonText != null &&
                (!fieldNotes.TryGetValue(key, out var old) || old.Tick < o.Tick))
                fieldNotes[key] = o;
            if (!o.Mapped) continue;
            if (o.Action == "ReachedEntrance" && o.Location == entrance.RegionId &&
                trip.Entry.Destination == entrance.DestinationId && trip.Entry.Briefing?.Goal != ExpeditionGoal.SurveySurface) start = entrance.RegionId;
            if (o.Action == "DungeonRoomMapped") rooms.Add(o.Location);
            if (o.Action == "DungeonPassageMapped") edges.Add(o.Location);
        }
        return new(start, [.. site.Rooms.Where(r => rooms.Contains(r.Id))],
            [.. site.Edges.Where(e => edges.Contains(e.Id) && rooms.Contains(e.From) && rooms.Contains(e.To))])
        {
            FieldNotes = [.. fieldNotes.Values.OrderByDescending(n => n.Tick).Select(n => $"Week {n.Tick / Tavern.Core.Town.PlaytestEconomy.WeekWatches + 1} · {n.DungeonText}")]
        };
    }

    public Dictionary<string, ImmutableArray<string>> Paths()
    {
        var paths = new Dictionary<string, ImmutableArray<string>>();
        if (EntranceRegionId == null) return paths;
        var queue = new Queue<string>();
        paths[EntranceRegionId] = [];
        queue.Enqueue(EntranceRegionId);
        while (queue.TryDequeue(out var here))
            foreach (var edge in Routes)
                if (edge.FromRoom(here) is { } next && paths.TryAdd(next, paths[here].Add(edge.Id)))
                    queue.Enqueue(next);
        return paths;
    }

    internal BriefingOptions Goals(DungeonSite site)
    {
        var paths = Paths();
        return new([new(ExpeditionGoal.Explore, "Explore", [GoalVariation.Standard]),
            .. site.Rooms.Any(r => r.Depth > 0)
                ? new BriefingGoalOption[] { new(ExpeditionGoal.SurveySurface, "Search outside the entrance · surface", [GoalVariation.Standard]) } : [],
            .. site.Stages.Any(s => s.Options.Any(o => o.Purpose == "treasure"))
                ? new BriefingGoalOption[] { new(ExpeditionGoal.GetTheGold, "Get the Gold", [GoalVariation.Standard]) } : [],
            .. Regions.Where(r => paths.ContainsKey(r.Id)).Select(r => new BriefingGoalOption(
                ExpeditionGoal.RecoverKnownTarget, "Explore " + r.Name, [GoalVariation.Standard], r.Id))],
            site.Stages.Any(s => s.Options.Any(o => o.Purpose is "safe" or "withdraw" or "risk"))
                ? [ExpeditionCaution.Cautious, ExpeditionCaution.Usual, ExpeditionCaution.Bold]
                : [ExpeditionCaution.Usual], [], []);
    }
}
