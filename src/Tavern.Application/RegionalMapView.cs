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
    private const string SterzingToThuinsFork = "sterzing--thuins-fork";
    private const string ThuinsForkToQuarry = "thuins-fork--thuins-quarry";

    internal static RegionalMapView Opening { get; } = new("sterzing-basin", [Sterzing], [], [], []);

    internal static RegionalMapView Project(ImmutableArray<DestinationView> destinations,
        ImmutableArray<LibraryEntry> library)
    {
        // The authored Thuins approach is one travel unit spanning these two map connections.
        var quarry = destinations.FirstOrDefault(d => d.Id == ThuinsDestination &&
            d.SiteKnowledge is { Mouth.Map: "sterzing-stage-a", Approach.Id: ThuinsApproach });
        if (quarry?.SiteKnowledge is not { } site) return Opening;

        bool reached = library.Where(e => e.Destination == quarry.Id).SelectMany(e => e.Reports)
            .SelectMany(r => r.Log).Any(o => o is { Action: "ReachedEntrance", Mapped: true } &&
                o.Location == site.Approach.To);
        var knowledge = reached ? RegionalConnectionKnowledge.Witnessed : RegionalConnectionKnowledge.Rumoured;
        return Opening with
        {
            WaypointIds = [Sterzing, ThuinsFork, ThuinsQuarry],
            Connections =
            [
                new(SterzingToThuinsFork, Sterzing, ThuinsFork, knowledge),
                new(ThuinsForkToQuarry, ThuinsFork, ThuinsQuarry, knowledge)
            ],
            Destinations = [new(quarry.Id, quarry.Name, ThuinsQuarry)],
            Routes = [new(ThuinsApproach, quarry.Id, [SterzingToThuinsFork, ThuinsForkToQuarry])]
        };
    }
}
