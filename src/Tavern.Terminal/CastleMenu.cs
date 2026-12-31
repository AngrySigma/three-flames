using System.Collections.Generic;
using System.Linq;
using Tavern.Application;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;
using static Tavern.Terminal.BriefingMenu;

namespace Tavern.Terminal;

internal static class CastleMenu
{
    internal static bool Applies(DestinationView destination) => destination.Id == CastleForecast.SiteId;

    internal const string Route = "Sterzing → parish → Reifenstein foot → castle · 2 watches each way";

    private static string Entry(Watch? watch) => watch?.ToString() ?? "On arrival";

    internal static IEnumerable<Field> Orders(DestinationView destination, ExpeditionBriefing current)
    {
        yield return new($"Entry watch · {Entry(current.EntryWatch)}",
            [new("Enter on arrival", current with { EntryWatch = null }),
                .. System.Enum.GetValues<Watch>().Select(w => new Choice($"Enter · {w}",
                    current with { EntryWatch = w }))]);

        if (destination.CanAuthorizeRelease)
            yield return new($"Final release · {(current.AuthorizeRelease ? "authorized" : "withheld")}",
                [new("Withhold authorization", current with { AuthorizeRelease = false }),
                 new("Authorize final release on this expedition · replaces other objectives",
                     new ExpeditionBriefing(ExpeditionGoal.Explore, Caution: current.Caution)
                     { EntryWatch = current.EntryWatch, AuthorizeRelease = true })]);
    }

    private static string Date(long tick) => $"day {tick / 4 + 1}, {(Watch)(tick % 4)} (tick {tick})";

    internal static string Order(ExpeditionBriefing? briefing) =>
        $"Entry watch · {Entry(briefing?.EntryWatch)}" +
        (briefing?.AuthorizeRelease == true ? " · Final release authorized" : "");

    internal static IEnumerable<string> Forecast(DestinationView destination, int now, ExpeditionBriefing? briefing)
    {
        if (!Applies(destination)) yield break;
        long departure = (long)now + 1;
        var forecast = CastleForecast.For(departure, briefing?.EntryWatch);
        yield return Order(briefing);
        yield return Route;
        yield return $"Departure · {Date(departure)}";
        yield return $"Estimated arrival · {Date(forecast.ArrivalTick)}";
        string wait = forecast.WaitWatches == 1 ? "1 watch" : $"{forecast.WaitWatches} watches";
        string food = forecast.CampRationsPerPerson == 1 ? "1 ration" : $"{forecast.CampRationsPerPerson} rations";
        yield return $"Wait outside · {wait} · Camp cost · {food} per person";
        yield return $"Estimated entry · {Date(forecast.EntryTick)} · 1 watch inside";
        yield return $"Estimated return · {Date(forecast.ReturnTick)}";
        if (briefing?.EntryWatch != null) yield return "Road delays may change the wait and overnight rations.";
    }

    internal static IEnumerable<string> Opportunities(DestinationView destination)
    {
        if (!Applies(destination)) yield break;
        foreach (var goal in destination.Briefings.Goals.Where(g => g.TargetId != null))
            yield return $"Known objective · {goal.Name}";
        if (destination.CanAuthorizeRelease)
            yield return "A warning reached the inn. Final release requires a separate order in the briefing.";
    }
}
