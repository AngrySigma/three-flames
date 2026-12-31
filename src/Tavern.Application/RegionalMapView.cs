using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Expeditions;
using Tavern.Core.World;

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

    public static RegionalMapView Project(ImmutableArray<DestinationView> destinations,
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
        if (destinations.FirstOrDefault(d => d.Id == CastleForecast.SiteId) is { } castle)
        {
            bool visited = library.Where(e => e.Destination == castle.Id).SelectMany(e => e.Reports)
                .SelectMany(r => r.Log).Any(o => o is { Action: "ReachedEntrance", Mapped: true, Location: "rf-01" });
            known = known.AddApproach(castle, castle.Id, "rf-approach",
                ["sterzing--parish", "parish--reifenstein-foot", "reifenstein-foot--reifenstein"], visited);
        }
        if (wiesen != null)
        {
            bool visited = library.Where(e => e.Destination == wiesen.Id).SelectMany(e => e.Reports)
                .SelectMany(r => r.Log).Any(o => o is { Action: "ReachedEntrance", Mapped: true, Location: "wiesen-1-door" });
            known = known.AddApproach(wiesen, "wiesen-site", "wiesen-approach",
                ["town-east-fork--sterzing", "town-east-fork--wiesen", "wiesen--wiesen-site"], visited);
        }
        foreach (var entrance in MegadungeonEntrances.All)
        {
            var destination = destinations.FirstOrDefault(d => d.Id == entrance.DestinationId);
            if (destination == null) continue;
            bool visited = library.Where(e => e.Destination == destination.Id).SelectMany(e => e.Reports)
                .SelectMany(r => r.Log).Any(o => o is { Action: "ReachedEntrance", Mapped: true } &&
                    (o.Location == destination.Id || o.Location == entrance.RegionId));
            known = known.AddApproach(destination, destination.Id, entrance.ApproachId,
                [.. entrance.Outbound.SelectMany(stretch => stretch.Connections)], visited);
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

    private RegionalMapView AddApproach(DestinationView destination, string waypointId, string approachId,
        ImmutableArray<string> ids, bool visited)
    {
        var knowledge = visited ? RegionalConnectionKnowledge.Witnessed : RegionalConnectionKnowledge.Rumoured;
        var connections = Connections.ToBuilder();
        var waypoints = WaypointIds.ToBuilder();
        foreach (string id in ids)
        {
            // Reed Mouth and the Wiesen site share the road as far as the village.
            var shared = connections.FirstOrDefault(edge => edge.Id == id);
            if (shared != null)
            {
                if (visited) connections[connections.IndexOf(shared)] = shared with { Knowledge = knowledge };
                continue;
            }
            var ends = id.Split("--");
            if (!waypoints.Contains(ends[0])) waypoints.Add(ends[0]);
            if (!waypoints.Contains(ends[1])) waypoints.Add(ends[1]);
            connections.Add(new(id, ends[0], ends[1], knowledge, Crossing(id)));
        }
        return this with
        {
            WaypointIds = waypoints.ToImmutable(),
            Connections = connections.ToImmutable(),
            Destinations = [.. Destinations, new(destination.Id, destination.Name, waypointId)],
            Routes = [.. Routes, new(approachId, destination.Id, ids)]
        };
    }

    private static string? Crossing(string connectionId) => connectionId switch
    {
        "town-east-fork--wiesen" => "town-bridge",
        "parish--gasteig" => "gasteig-bridge",
        "wiesen-bridge-fork--wiesen-south-bank" => "wiesen-bridge",
        _ => null
    };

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
                connections.Add(new(id, from, to, RegionalConnectionKnowledge.Rumoured, Crossing(id)));
            }
        }
        return map with { WaypointIds = waypoints.ToImmutable(), Connections = connections.ToImmutable() };
    }
}
