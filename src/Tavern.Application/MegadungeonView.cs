using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Expeditions;

namespace Tavern.Application;

public sealed record MegadungeonRoute(string Id, string From, string To, int TravelWatches);
public sealed record MegadungeonView(string? EntranceRegionId, ImmutableArray<DungeonKnownRoom> Regions,
    ImmutableArray<MegadungeonRoute> Routes, ImmutableArray<DungeonKnownRoom> Targets)
{
    private ImmutableDictionary<string, int> Depths { get; init; } = ImmutableDictionary<string, int>.Empty;
    public int DepthOf(string regionId) => Depths.TryGetValue(regionId, out int depth) ? depth : 0;
    public ImmutableArray<string> FieldNotes { get; init; } = [];

    internal static MegadungeonView Project(MegadungeonMap map)
    {
        var paths = map.Paths();
        var regions = map.Regions.Select(r => new DungeonKnownRoom(r.Id, r.Name)).ToImmutableArray();
        return new(map.EntranceRegionId, regions, [.. map.Routes.Select(e => new MegadungeonRoute(e.Id, e.From, e.To, 1))],
            [.. regions.Where(r => paths.ContainsKey(r.Id))])
        {
            Depths = map.Regions.ToImmutableDictionary(r => r.Id, r => r.Depth),
            FieldNotes = map.FieldNotes
        };
    }
}
