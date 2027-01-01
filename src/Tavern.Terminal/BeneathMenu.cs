using System.Collections.Generic;
using System.Linq;
using Tavern.Application;
using Tavern.Core.Expeditions;
using Tavern.Core.Town;

namespace Tavern.Terminal;

internal static class BeneathMenu
{
    // Old campaigns carry their original site and do not offer surface work.
    private static bool HasSurface(DestinationView destination) =>
        destination.Briefings.Goals.Any(g => g.Goal == ExpeditionGoal.SurveySurface);

    // An entrance's danger is public even before a party brings back its first map.
    private static int EntryDepth(DestinationView destination) =>
        HasSurface(destination) ? destination.Id switch
        {
            "trestle-adit" => 1,
            "reed-mouth" => 2,
            _ => 0
        } : 0;

    private static string Risk(int depth) => $"depth {depth} · level {depth + 1} suggested";

    private static string WithDepth(string name, int depth) => depth > 0 ? $"{name} (depth {depth})" : name;

    internal static IEnumerable<string> Town(TavernView view)
    {
        var known = view.Destinations.Where(d => d.Megadungeon != null).Select(d =>
            WithDepth(d.Name, EntryDepth(d))).ToArray();
        if (known.Length > 0)
            yield return $"Beneath Sterzing · {string.Join(" · ", known)} · See Journal for routes.";
    }

    internal static string Entrance(DestinationView destination)
    {
        var map = destination.Megadungeon!;
        var first = map.Regions.FirstOrDefault(r => r.Id == map.EntranceRegionId);
        string label = first == null ? $"{destination.Name} · First region unreported"
            : $"{destination.Name} → {first.Name}";
        int depth = EntryDepth(destination);
        return depth == 0 ? label : $"{label} · Underground {Risk(depth)}";
    }

    internal static IEnumerable<string> Guidance(DestinationView destination)
    {
        if (!HasSurface(destination)) yield break;
        yield return "Level 1 · Search outside the entrance for paid surface work.";
        yield return "Explore goes underground. Deeper searches risk tougher fights for richer finds.";
        yield return "Usual limits descent by party level. Cautious limits it further. Bold and Get the Gold ignore that limit.";
        if (!destination.Megadungeon!.Targets.IsEmpty)
            yield return "Target a reported region to search inside it again. Buyers offer weekly work once its workings are known.";
    }

    internal static IEnumerable<string> Preview(DestinationView destination, PartyPreview preview)
    {
        if (destination.Megadungeon is not { } map || !HasSurface(destination)) yield break;
        if (preview.Briefing?.Goal == ExpeditionGoal.SurveySurface)
        {
            yield return "Surface · depth 0 · level 1 suggested. Pack rations for the road and tools for the job.";
            yield break;
        }

        int depth = EntryDepth(destination);
        if (preview.Briefing?.TargetId is { } target && map.DepthOf(target) > 0)
        {
            depth = map.DepthOf(target);
            yield return $"Target · {Risk(depth)}. The party follows the reported route.";
        }
        if (preview.Party is not { } party)
            yield return "Level 1 · Choose order or region target → Search outside the entrance.";
        else
        {
            yield return $"Party levels · {string.Join(", ", party.Formation.Select(c => c.Member.Level))}";
            if (party.Formation.Any(c => c.Member.Level <= depth))
                yield return "High risk for lower-level members. For paid surface work, choose Search outside the entrance.";
        }
        if (preview.Briefing is { Goal: ExpeditionGoal.GetTheGold } or { Goal: ExpeditionGoal.Explore, Caution: ExpeditionCaution.Bold })
            yield return "The party may descend beyond its level.";
        yield return "Pack torches or a lantern with lamp oil, plus rations for the return. Rope helps on climbs and a pole can test devices.";
    }

    internal static IEnumerable<string> Routes(MegadungeonView map, int tick)
    {
        if (map.Regions.IsEmpty)
            yield return "No underground regions reported yet.";
        else
        {
            yield return $"Reported regions · {string.Join(", ", map.Regions.Select(r => r.Name))}";
            var names = map.Regions.ToDictionary(r => r.Id, r => r.Name);
            foreach (var route in map.Routes)
                if (names.TryGetValue(route.From, out var from) && names.TryGetValue(route.To, out var to))
                    yield return $"{from} ↔ {to} · {Watches(route.TravelWatches)} each way";
        }
        if (!map.FieldNotes.IsEmpty)
        {
            yield return $"Field notes · latest reports · now week {tick / PlaytestEconomy.WeekWatches + 1}";
            foreach (string note in map.FieldNotes) yield return note;
        }
    }

    internal static bool CanTarget(DestinationView destination, string? id) =>
        destination.Megadungeon!.Targets.Any(r => r.Id == id) &&
        destination.Briefings.Goals.Any(g => g.Goal == ExpeditionGoal.RecoverKnownTarget && g.TargetId == id);

    internal static string GoalLabel(DestinationView destination, BriefingGoalOption goal)
    {
        int depth = goal.TargetId == null ? 0 : destination.Megadungeon!.DepthOf(goal.TargetId);
        return depth == 0 ? goal.Name : $"{goal.Name} · {Risk(depth)}";
    }

    internal static string Targets(DestinationView destination)
    {
        var map = destination.Megadungeon!;
        var targets = map.Targets.Where(r => CanTarget(destination, r.Id)).Select(r =>
            WithDepth(r.Name, map.DepthOf(r.Id)));
        return $"Targets from {destination.Name} · {string.Join(", ", targets.DefaultIfEmpty("none reported"))}";
    }

    internal static string Estimate(DestinationView destination, int now, long expected) =>
        destination.Megadungeon == null ? $"Estimated return tick {expected}" :
            $"Estimated return tick {expected} · Allow {Watches(expected - now - 1)} after departure, including roads.";

    private static string Watches(long count) => count == 1 ? "1 watch" : $"{count} watches";
}
