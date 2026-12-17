using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Expeditions;

namespace Tavern.Application;

public sealed record DungeonKnownRoom(string Id, string Name);
public sealed record DungeonKnownPassage(string Id, string From, string To, int Feet, bool OneWay);
public sealed record DungeonKnownRescue(int OriginDepartureTick, string PersonId, string WitnessLocation);
public sealed record DungeonKnownPickup(string Id, string Name, string Room, int Silver);
public sealed record DungeonKnowledgeView(MapAnchor Anchor, string EntranceId, string ApproachId,
    ImmutableArray<DungeonKnownRoom> Rooms, ImmutableArray<DungeonKnownPassage> Passages,
    ImmutableArray<string> CueIds, ImmutableArray<DungeonKnownPickup> Finds)
{
    public ImmutableArray<DungeonKnownRescue> Rescues { get; init; } = [];

    internal static DungeonKnowledgeView Project(DungeonSite site, ImmutableArray<LibraryEntry> library)
    {
        var published = library.Where(e => e.Destination == site.Id).SelectMany(e => e.Reports)
            .SelectMany(r => r.Log).ToArray();
        var rooms = published.Where(o => o.Action == "DungeonRoomMapped").Select(o => o.Subject).ToHashSet();
        var edges = published.Where(o => o.Action == "DungeonPassageMapped").Select(o => o.Subject).ToHashSet();
        var cues = published.Where(o => o.Action == "DungeonCue").Select(o => o.Subject!).Distinct();
        var finds = published.Where(o => o.Action is "DungeonPickupSeen" or "DungeonPickupTaken")
            .DistinctBy(o => o.Subject).Where(o => site.Pickups.Any(p => p.Id == o.Subject));
        return new(site.Anchor, site.Approach.To, site.Approach.Id,
            site.Rooms.Where(r => rooms.Contains(r.Id)).Select(r => new DungeonKnownRoom(r.Id, r.Name)).ToImmutableArray(),
            site.Edges.Where(e => edges.Contains(e.Id))
                .Select(e => new DungeonKnownPassage(e.Id, e.From, e.To, e.Feet, e.OneWay)).ToImmutableArray(),
            cues.Concat(site.Rooms.Where(r => rooms.Contains(r.Id)).Select(r => r.Cue.Id))
                .Concat(site.Edges.Where(e => edges.Contains(e.Id)).Select(e => e.Cue.Id)).Distinct().ToImmutableArray(),
            finds.Select(o =>
            {
                var item = site.Pickups.First(p => p.Id == o.Subject);
                return new DungeonKnownPickup(item.Id, item.Name, o.Location, item.Silver);
            }).ToImmutableArray())
        {
            Rescues = published.Where(o => o is { Action: "DungeonMissingWitness", Subject: not null, Value: not null })
                .Where(o => !published.Any(later => later.Value == o.Value && later.Subject == o.Subject &&
                    later.Action is "DungeonDeathIdentified" or "FreedCaptive") &&
                    !library.Where(e => e.DepartureTick == o.Value).SelectMany(e => e.Reports)
                        .SelectMany(r => r.Returned).Any(m => m.Id == o.Subject))
                .DistinctBy(o => (o.Value, o.Subject))
                .Select(o => new DungeonKnownRescue(o.Value!.Value, o.Subject!, o.Location)).ToImmutableArray()
        };
    }
}
