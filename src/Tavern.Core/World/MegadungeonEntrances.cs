using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Expeditions;

namespace Tavern.Core.World;

/// <summary>A surface destination and the region it reaches in the shared underground site.</summary>
public sealed record MegadungeonEntrance(string DestinationId, string Name, string RegionId,
    string ApproachId, MapAnchor Anchor, ImmutableArray<RoadStretch> Outbound, OpeningRumour Rumour)
{
    public int OutwardWatches => Outbound.Length;
    public int HomewardWatches => Outbound.Length;
    public ImmutableArray<RoadStretch> Homeward => [.. Outbound.Reverse().Select(stretch =>
        stretch with { Connections = [.. stretch.Connections.Reverse()] })];

    public bool ReportedBy(LibraryEntry entry) => entry.Reports.SelectMany(report => report.Log)
        .Any(o => o is { Action: "RoadRumourHeard", RoadWitness: { } witness } &&
            witness.LearnedWaypoints.Contains(DestinationId) &&
            witness.LearnedConnections.Contains(Outbound[^1].AnchorConnection));
}

public static class MegadungeonEntrances
{
    public const string SiteId = "beneath-sterzing";

    public static ImmutableArray<MegadungeonEntrance> All { get; } =
    [
        Entrance("trestle-adit", "Trestle Adit", "split-workings", 754, 773,
            "trestle-timberman", 3,
            "At the fork below Stange, turn uphill by the old trestle. There’s an open cut behind the uprights.",
            [
                Stretch("valley-road", ["sterzing--parish", "parish--gasteig"]),
                Stretch("stange-footslope", ["gasteig--gravel-fork", "gravel-fork--trestle-fork",
                    "trestle-fork--trestle-adit"])
            ]),
        Entrance("reed-mouth", "Reed Mouth", "bellwater", 916, 721,
            "reed-bank-fisher", 2,
            "Cross the second bridge at Wiesen. Follow the pale stones along the south bank. The water’s low enough to walk into the cleft behind the reeds.",
            [
                Stretch("safe-road", ["town-east-fork--sterzing", "town-east-fork--wiesen"]),
                Stretch("wiesen-margin", ["wiesen--wiesen-bridge-fork", "wiesen-bridge-fork--wiesen-south-bank",
                    "wiesen-south-bank--reed-bank", "reed-bank--reed-mouth"])
            ])
    ];

    public static ImmutableArray<OpeningRumour> Rumours { get; } = [.. All.Select(e => e.Rumour)];

    public static MegadungeonEntrance? For(string destinationId) =>
        All.FirstOrDefault(e => e.DestinationId == destinationId);

    private static RoadStretch Stretch(string profile, ImmutableArray<string> connections) =>
        new(connections[^1], connections, profile);

    private static MegadungeonEntrance Entrance(string id, string name, string regionId, int x, int y,
        string rumourId, int weight, string text, ImmutableArray<RoadStretch> outbound)
    {
        string approachId = id + "-approach";
        return new(id, name, regionId, approachId, new("sterzing-stage-a", x, y, 1769, 1388), outbound,
            new(rumourId, text, id, weight, 1, [id, approachId]));
    }
}
