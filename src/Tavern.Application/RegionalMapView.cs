using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Expeditions;

namespace Tavern.Application;

public enum RegionalConnectionKnowledge { Rumoured, Witnessed }
public enum RegionalPassageStatus { Open, Closed }

public sealed record RegionalPassageReport(RegionalPassageStatus Status, int ObservedTick, int ReportedTick);
public sealed record RegionalConnectionView(string Id, string FromWaypointId, string ToWaypointId,
    RegionalConnectionKnowledge Knowledge, string? CrossingId = null, RegionalPassageReport? PassageReport = null);
public sealed record RegionalDestinationView(string Id, string Name, string WaypointId);
public sealed record RegionalRouteView(string Id, string DestinationId, ImmutableArray<string> ConnectionIds);

/// <summary>Published map knowledge. Clients align the waypoint and connection IDs to their artwork.</summary>
public sealed record RegionalMapView(string MapId, ImmutableArray<string> WaypointIds,
    ImmutableArray<RegionalConnectionView> Connections, ImmutableArray<RegionalDestinationView> Destinations,
    ImmutableArray<RegionalRouteView> Routes)
{
    private const string Sterzing = "sterzing";
    private const string ThuinsFork = "thuins-fork";
    private const string ThuinsQuarry = "thuins-quarry";
    private const string ThuinsDestination = "thuins-old-quarry";
    private const string ThuinsApproach = "thuins-quarry-approach";
    private const string PointcrawlDestination = "ktt-old-quarry";
    private const string PointcrawlApproach = "ktt-quarry-approach";
    private const string SterzingToThuinsFork = "sterzing--thuins-fork";
    private const string ThuinsForkToQuarry = "thuins-fork--thuins-quarry";

    internal static RegionalMapView Opening { get; } = new("sterzing-basin", [Sterzing], [], [], []);

    internal static RegionalMapView Project(ImmutableArray<DestinationView> destinations,
        ImmutableArray<LibraryEntry> library)
    {
        // The authored Thuins approach is one travel unit spanning these two map connections.
        var quarries = destinations.Where(d => d.Id == ThuinsDestination &&
            d.SiteKnowledge is { Mouth.Map: "sterzing-stage-a", Approach.Id: ThuinsApproach } ||
            d.Id == PointcrawlDestination &&
            d.DungeonKnowledge is { Anchor: { Map: "sterzing-stage-a", X: 835, Y: 720, Width: 1769, Height: 1388 },
                ApproachId: PointcrawlApproach }).ToArray();
        var wiesen = destinations.FirstOrDefault(d => d.Id == "wiesen" &&
            d.DungeonKnowledge is { ApproachId: "wiesen-approach", EntranceId: "wiesen-1-door" });
        var known = Opening;
        if (wiesen != null)
        {
            bool visited = library.Where(e => e.Destination == wiesen.Id).SelectMany(e => e.Reports)
                .SelectMany(r => r.Log).Any(o => o is { Action: "ReachedEntrance", Mapped: true, Location: "wiesen-1-door" });
            var status = visited ? RegionalConnectionKnowledge.Witnessed : RegionalConnectionKnowledge.Rumoured;
            known = known with
            {
                WaypointIds = [Sterzing, "town-east-fork", "wiesen", "wiesen-site"],
                Connections =
                [
                    new("town-east-fork--sterzing", "town-east-fork", Sterzing, status),
                    new("town-east-fork--wiesen", "town-east-fork", "wiesen", status, "town-bridge"),
                    new("wiesen--wiesen-site", "wiesen", "wiesen-site", status)
                ],
                Destinations = [new(wiesen.Id, wiesen.Name, "wiesen-site")],
                Routes = [new("wiesen-approach", wiesen.Id, ["town-east-fork--sterzing", "town-east-fork--wiesen", "wiesen--wiesen-site"])]
            };
        }
        if (quarries.Length == 0) return PublishRoadLeads(known, library);

        bool reached = quarries.Any(quarry => library.Where(e => e.Destination == quarry.Id).SelectMany(e => e.Reports)
            .SelectMany(r => r.Log).Any(o => o is { Action: "ReachedEntrance", Mapped: true } &&
                o.Location == (quarry.SiteKnowledge?.Approach.To ?? quarry.DungeonKnowledge!.EntranceId)));
        var knowledge = reached ? RegionalConnectionKnowledge.Witnessed : RegionalConnectionKnowledge.Rumoured;
        known = known with
        {
            WaypointIds = [.. known.WaypointIds, ThuinsFork, ThuinsQuarry],
            Connections =
            [
                .. known.Connections,
                new(SterzingToThuinsFork, Sterzing, ThuinsFork, knowledge),
                new(ThuinsForkToQuarry, ThuinsFork, ThuinsQuarry, knowledge)
            ],
            Destinations = [.. known.Destinations, .. quarries.Select(q => new RegionalDestinationView(q.Id, q.Name, ThuinsQuarry))],
            Routes = [.. known.Routes, .. quarries.Select(q => new RegionalRouteView(q.SiteKnowledge?.Approach.Id ??
                q.DungeonKnowledge!.ApproachId, q.Id, [SterzingToThuinsFork, ThuinsForkToQuarry]))]
        };
        return PublishRoadLeads(known, library);
    }

    private static RegionalMapView PublishRoadLeads(RegionalMapView map, ImmutableArray<LibraryEntry> library)
    {
        var reports = library.SelectMany(entry => entry.Reports).SelectMany(report => report.Log)
            .Select(observation => observation.RoadWitness).OfType<RoadWitness>().ToArray();
        if (reports.Length == 0) return map;

        var connections = map.Connections.ToBuilder();
        var waypoints = map.WaypointIds.ToBuilder();
        foreach (var witness in reports)
        {
            foreach (string waypoint in witness.LearnedWaypoints)
                if (!waypoints.Contains(waypoint)) waypoints.Add(waypoint);
            foreach (string id in witness.LearnedConnections)
            {
                if (id.Split("--") is not [string from, string to] || connections.Any(edge => edge.Id == id)) continue;
                if (!waypoints.Contains(from)) waypoints.Add(from);
                if (!waypoints.Contains(to)) waypoints.Add(to);
                connections.Add(new(id, from, to, RegionalConnectionKnowledge.Rumoured));
            }
        }
        return map with { WaypointIds = waypoints.ToImmutable(), Connections = connections.ToImmutable() };
    }
}
