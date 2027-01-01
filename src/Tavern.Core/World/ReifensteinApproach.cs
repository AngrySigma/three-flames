using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using Tavern.Core.Content;
using Tavern.Core.Expeditions;

namespace Tavern.Core.World;

// The road book embedded in saves has a different historical watch split.
public static class ReifensteinApproach
{
    private const string Path = "world/reifenstein-approach.json";
    private static readonly Lazy<ImmutableArray<RoadStretch>> Outbound = new(() =>
        Read(GameData.Read<ImmutableArray<RoadStretch>>(Path)));

    // RoadWatch has already deducted the watch just travelled.
    internal static RoadStretch ForWatch(bool outbound, int remaining)
    {
        var route = Outbound.Value;
        if (outbound) return route[route.Length - 1 - remaining];
        var stretch = route[remaining];
        return stretch with { Connections = [.. stretch.Connections.Reverse()] };
    }

    internal static ImmutableArray<RoadStretch> Read(ImmutableArray<RoadStretch> route)
    {
        // CastleForecast and the dungeon approach both require two watches each way.
        if (route.IsDefault || route.Length != 2)
            throw new InvalidDataException($"{Path} requires two outward watches.");

        string current = "sterzing";
        var visited = new HashSet<string> { current };
        foreach (var stretch in route)
        {
            if (stretch == null || !DungeonSite.ValidId(stretch.Profile) || stretch.Connections.IsDefaultOrEmpty ||
                stretch.AnchorConnection != stretch.Connections[^1])
                throw new InvalidDataException($"{Path} requires a profile and the final connection as anchor.");
            foreach (var connection in stretch.Connections)
            {
                if (connection?.Split("--") is not [string from, string to] ||
                    !DungeonSite.ValidId(from) || !DungeonSite.ValidId(to) || (current != from && current != to))
                    throw new InvalidDataException($"{Path} invalid connection '{connection}' from {current}.");
                current = current == from ? to : from;
                if (!visited.Add(current))
                    throw new InvalidDataException($"{Path} repeats waypoint '{current}'.");
            }
        }
        if (current != CastleForecast.SiteId)
            throw new InvalidDataException($"{Path} must end at {CastleForecast.SiteId}.");
        return route;
    }

    // Check the installed book separately from a saved campaign's road data and profile override.
    public static void Validate(RoadEncounterPack pack)
    {
        foreach (var stretch in Outbound.Value)
        {
            if (!pack.Profiles.ContainsKey(stretch.Profile))
                throw new InvalidDataException($"{Path} unknown profile '{stretch.Profile}'.");
            foreach (var connection in stretch.Connections)
                if (!pack.ConnectionProfiles.ContainsKey(connection))
                    throw new InvalidDataException($"{Path} unknown connection '{connection}'.");
        }
    }
}
