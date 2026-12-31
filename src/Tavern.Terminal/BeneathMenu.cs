using System.Collections.Generic;
using System.Linq;
using Tavern.Application;
using Tavern.Core.Expeditions;

namespace Tavern.Terminal;

internal static class BeneathMenu
{
    internal static IEnumerable<string> Town(TavernView view)
    {
        var known = view.Destinations.Where(d => d.Megadungeon != null).Select(d => d.Name).ToArray();
        if (known.Length > 0)
            yield return $"Beneath Sterzing · {string.Join(" · ", known)} · See Journal for routes.";
    }

    internal static string Entrance(DestinationView destination)
    {
        var map = destination.Megadungeon!;
        var first = map.Regions.FirstOrDefault(r => r.Id == map.EntranceRegionId);
        return first == null ? $"{destination.Name} · First region unreported"
            : $"{destination.Name} → {first.Name}";
    }

    internal static IEnumerable<string> Routes(MegadungeonView map)
    {
        if (map.Regions.IsEmpty)
        {
            yield return "No underground regions reported yet.";
            yield break;
        }
        yield return $"Reported regions · {string.Join(", ", map.Regions.Select(r => r.Name))}";
        var names = map.Regions.ToDictionary(r => r.Id, r => r.Name);
        foreach (var route in map.Routes)
            if (names.TryGetValue(route.From, out var from) && names.TryGetValue(route.To, out var to))
                yield return $"{from} ↔ {to} · {Watches(route.TravelWatches)} each way";
    }

    internal static bool CanTarget(DestinationView destination, string? id) =>
        destination.Megadungeon!.Targets.Any(r => r.Id == id) &&
        destination.Briefings.Goals.Any(g => g.Goal == ExpeditionGoal.RecoverKnownTarget && g.TargetId == id);

    internal static string Targets(DestinationView destination)
    {
        var targets = destination.Megadungeon!.Targets.Where(r => CanTarget(destination, r.Id)).Select(r => r.Name);
        return $"Targets from {destination.Name} · {string.Join(", ", targets.DefaultIfEmpty("none reported"))}";
    }

    internal static string Estimate(DestinationView destination, int now, long expected) =>
        destination.Megadungeon == null ? $"Estimated return tick {expected}" :
            $"Estimated return tick {expected} · Allow {Watches(expected - now - 1)} after departure, including roads.";

    private static string Watches(long count) => count == 1 ? "1 watch" : $"{count} watches";
}
