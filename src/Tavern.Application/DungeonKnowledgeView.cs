using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Expeditions;

namespace Tavern.Application;

public sealed record DungeonKnownRoom(string Id, string Name);
public sealed record DungeonKnownPassage(string Id, string From, string To, int Feet, bool OneWay);
public sealed record DungeonKnownRescue(int OriginDepartureTick, string PersonId, string WitnessLocation);
public sealed record DungeonKnownPickup(string Id, string Name, string Room, int Silver)
{
    public bool Collected { get; init; }
    public bool Spent { get; init; }
    public ReportReference? Report { get; init; }
    public int ObservedTick { get; init; }
}
public sealed record DungeonKnownExit(string Id, string OriginRoom, string Text, ReportReference Report, int ObservedTick);
public enum DungeonFactKind { Other, Obstacle, TreasureLead }
public sealed record DungeonKnownFact(string Id, string Location, string Text, DungeonFactKind Kind,
    bool Cleared, ReportReference Report, int ObservedTick);
public sealed record DungeonKnowledgeView(MapAnchor Anchor, string EntranceId, string ApproachId,
    ImmutableArray<DungeonKnownRoom> Rooms, ImmutableArray<DungeonKnownPassage> Passages,
    ImmutableArray<string> CueIds, ImmutableArray<DungeonKnownPickup> Finds)
{
    public string EntranceName { get; init; } = "";
    public ImmutableArray<DungeonKnownExit> UnresolvedExits { get; init; } = [];
    public ImmutableArray<DungeonKnownFact> Facts { get; init; } = [];
    public ImmutableArray<DungeonKnownRescue> Rescues { get; init; } = [];

    private sealed record Witness(Observation Entry, ReportReference Report, int ReturnTick);

    internal static DungeonKnowledgeView Project(DungeonSite site, ImmutableArray<LibraryEntry> library)
    {
        var witnesses = library.Where(e => e.Destination == site.Id).SelectMany(e =>
            e.Reports.SelectMany((report, index) => report.Log.Select(o =>
                new Witness(o, new(e.DepartureTick, index), report.ReturnTick))))
            .OrderBy(w => w.Entry.Tick).ThenBy(w => w.ReturnTick).ToArray();
        var published = witnesses.Select(w => w.Entry).ToArray();
        var rooms = published.Where(o => o.Action == "DungeonRoomMapped").Select(o => o.Subject).ToHashSet();
        var edges = published.Where(o => o.Action == "DungeonPassageMapped").Select(o => o.Subject).ToHashSet();
        var cues = published.Where(o => o.Action == "DungeonCue").Select(o => o.Subject!).Distinct();
        var sight = witnesses.Where(w => w.Entry is { Action: "DungeonCue", Subject: not null, DungeonText: not null }).ToArray();
        var catalogue = site.AllCues().ToDictionary(c => c.Id);
        var finds = witnesses.Where(w => w.Entry.Action is "DungeonPickupSeen" or "DungeonPickupTaken" or
                "DungeonPickupPlaced" or "DungeonPickupSpent")
            .Select(w => (Witness: w, Item: site.Pickups.FirstOrDefault(p => p.Id == w.Entry.Subject)
                ?? site.ReportedFurnishingFind(w.Entry)))
            .Where(pair => pair.Item != null)
            .GroupBy(pair => pair.Item!.Id).Select(g =>
            {
                var (latest, pickup) = g.Last();
                return new DungeonKnownPickup(pickup!.Id, pickup.Name, latest.Entry.Location, pickup.Silver)
                {
                    Collected = latest.Entry.Action == "DungeonPickupTaken",
                    Spent = latest.Entry.Action == "DungeonPickupSpent",
                    Report = latest.Report,
                    ObservedTick = latest.Entry.Tick
                };
            }).ToImmutableArray();
        return new(site.Anchor, site.Approach.To, site.Approach.Id,
            site.Rooms.Where(r => rooms.Contains(r.Id)).Select(r => new DungeonKnownRoom(r.Id, r.Name)).ToImmutableArray(),
            site.Edges.Where(e => edges.Contains(e.Id))
                .Select(e => new DungeonKnownPassage(e.Id, e.From, e.To, e.Feet, e.OneWay)).ToImmutableArray(),
            cues.Concat(site.Rooms.Where(r => rooms.Contains(r.Id)).Select(r => r.Cue.Id))
                .Concat(site.Edges.Where(e => edges.Contains(e.Id)).Select(e => e.Cue.Id)).Distinct().ToImmutableArray(),
            finds)
        {
            EntranceName = site.Rooms.First(r => r.Id == site.Approach.To).Name,
            UnresolvedExits = sight.Where(w => (rooms.Contains(w.Entry.Location) || w.Entry.Location == site.Approach.To) &&
                    site.Edges.Any(e => e.Cue.Id == w.Entry.Subject && !edges.Contains(e.Id)))
                .GroupBy(w => (w.Entry.Subject, w.Entry.Location)).Select(g => g.Last())
                .Select(w => new DungeonKnownExit(w.Entry.Subject + ":" + w.Entry.Location, w.Entry.Location,
                    w.Entry.DungeonText!, w.Report, w.Entry.Tick)).ToImmutableArray(),
            Facts = witnesses.Where(w => w.Entry is { Subject: not null, DungeonText: not null } &&
                    (w.Entry.Action == "DungeonReport" || w.Entry.Action == "DungeonCue" &&
                        !site.Rooms.Any(r => r.Cue.Id == w.Entry.Subject) && !site.Edges.Any(e => e.Cue.Id == w.Entry.Subject)))
                .GroupBy(w => (w.Entry.Subject, w.Entry.Location)).Select(g => g.Last())
                .Select(w =>
                {
                    var observed = w.Entry;
                    catalogue.TryGetValue(observed.Subject!, out var cue);
                    var kind = cue?.Kind switch
                    {
                        "obstacle" => DungeonFactKind.Obstacle,
                        "treasure" => DungeonFactKind.TreasureLead,
                        _ => site.Objectives.Any(o => o.Cue == observed.Subject)
                            ? DungeonFactKind.TreasureLead : DungeonFactKind.Other
                    };
                    bool cleared = sight.Any(later => later.Entry.Tick >= observed.Tick &&
                        catalogue.TryGetValue(later.Entry.Subject!, out var change) && change.Clears == observed.Subject);
                    return new DungeonKnownFact(observed.Subject!, observed.Location, observed.DungeonText!, kind, cleared,
                        w.Report, observed.Tick);
                }).ToImmutableArray(),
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
