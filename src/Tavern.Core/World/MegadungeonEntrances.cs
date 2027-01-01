using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using Tavern.Core.Content;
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

    private const string Path = "world/megadungeon-entrances.json";
    public static ImmutableArray<MegadungeonEntrance> All { get; } = ReadEntrances(GameData.Read<EntranceMap>(Path));

    public static ImmutableArray<OpeningRumour> Rumours { get; } = [.. All.Select(e => e.Rumour)];

    public static MegadungeonEntrance? For(string destinationId) =>
        All.FirstOrDefault(e => e.DestinationId == destinationId);

    internal sealed record EntranceMap(string Map, int Width, int Height, ImmutableArray<Entrance> Entrances);
    internal sealed record Entrance(string DestinationId, string Name, string RegionId,
        [property: JsonRequired] int X, [property: JsonRequired] int Y, Rumour Rumour);
    internal sealed record Rumour(string Id, string Text, int Weight, int RepeatWeight);

    internal static ImmutableArray<MegadungeonEntrance> ReadEntrances(EntranceMap map)
    {
        if (!DungeonSite.ValidId(map.Map) || map.Entrances.IsDefaultOrEmpty ||
            map.Entrances[0]?.DestinationId != "trestle-adit")
            throw new InvalidDataException($"{Path} requires a map with Trestle Adit as its primary approach.");

        var entrances = ImmutableArray.CreateBuilder<MegadungeonEntrance>(map.Entrances.Length);
        foreach (var entry in map.Entrances)
        {
            if (entry == null || !DungeonSite.ValidId(entry.DestinationId) ||
                !DungeonSite.ValidId(entry.RegionId) || string.IsNullOrWhiteSpace(entry.Name) ||
                entry.X < 0 || entry.X >= map.Width || entry.Y < 0 || entry.Y >= map.Height ||
                entry.Rumour is not { } rumour || !DungeonSite.ValidId(rumour.Id) ||
                string.IsNullOrWhiteSpace(rumour.Text) || rumour.Weight is < 2 or > 10000 ||
                rumour.RepeatWeight < 1 || rumour.RepeatWeight >= rumour.Weight ||
                entrances.Any(e => e.DestinationId == entry.DestinationId || e.Rumour.Id == rumour.Id))
                throw new InvalidDataException($"{Path} invalid entrance or rumour at row {entrances.Count + 1}.");

            string id = entry.DestinationId;
            string approachId = id + "-approach";
            entrances.Add(new(id, entry.Name, entry.RegionId, approachId,
                new(map.Map, entry.X, entry.Y, map.Width, map.Height), Route(id),
                new(rumour.Id, rumour.Text, id, rumour.Weight, rumour.RepeatWeight, [id, approachId])));
        }
        return entrances.MoveToImmutable();
    }

    private static ImmutableArray<RoadStretch> Route(string destinationId)
    {
        string path = $"region/basin-road-encounters/routes/{destinationId}.json";
        var route = GameData.Read<ImmutableArray<RoadStretch>>(path);
        string current = "sterzing";
        foreach (var stretch in route)
        {
            if (stretch == null || !DungeonSite.ValidId(stretch.Profile) || stretch.Connections.IsDefaultOrEmpty ||
                stretch.AnchorConnection != stretch.Connections[^1])
                throw new InvalidDataException($"{path} requires a profile and the last connection as anchor.");
            foreach (var connection in stretch.Connections)
            {
                if (connection?.Split("--") is not [string from, string to] || from == to ||
                    !DungeonSite.ValidId(from) || !DungeonSite.ValidId(to) || (current != from && current != to))
                    throw new InvalidDataException($"{path} invalid connection '{connection}' from {current}.");
                current = current == from ? to : from;
            }
        }
        if (route.IsEmpty || current != destinationId)
            throw new InvalidDataException($"{path} must lead from Sterzing to {destinationId}.");
        return route;
    }
}
