using System;
using System.Linq;
using Godot;
using Tavern.Application;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;

namespace Tavern.Game;

public partial class TownScreen
{
    private const string CastleId = CastleForecast.SiteId;
    private const string CastleRoad = "Sterzing via the parish and Reifenstein foot · 2 watches each way";

    private void DrawCastleOrders(Control sheet, DestinationView site)
    {
        var current = draftBriefing ?? new ExpeditionBriefing(ExpeditionGoal.Explore);
        RowTitle(sheet, "Entry watch", true);
        ButtonFor(sheet, "Enter on arrival", () => Change(() => draftBriefing = current with { EntryWatch = null }),
            current.EntryWatch == null, paper: true);
        var watches = BriefingRow(sheet);
        foreach (var watch in Enum.GetValues<Watch>())
            ButtonFor(watches, watch.ToString(), () => Change(() => draftBriefing = current with { EntryWatch = watch }),
                current.EntryWatch == watch, paper: true).SizeFlagsHorizontal = SizeFlags.ExpandFill;

        if (site.CanAuthorizeRelease)
        {
            RowTitle(sheet, "The warning brought home", true);
            if (current.AuthorizeRelease)
            {
                ButtonFor(sheet, "Withdraw authorization", () => Change(() =>
                    draftBriefing = current with { AuthorizeRelease = false }), paper: true);
                return;
            }
            Note(sheet, "Authorizing the final release replaces other objectives for this expedition alone.", true);
            ButtonFor(sheet, "Authorize final release", () => Change(() =>
                draftBriefing = new ExpeditionBriefing(ExpeditionGoal.Explore, Caution: current.Caution)
                {
                    EntryWatch = current.EntryWatch, AuthorizeRelease = true
                }), paper: true);
        }
        DrawBriefingChoices(sheet, site.Briefings);
    }

    private void DrawCastlePlan(Control panel, int departure, ExpeditionBriefing? briefing, long? bookedReturn = null)
    {
        bool paper = bookedReturn.HasValue;
        var forecast = CastleForecast.For(departure, briefing?.EntryWatch);
        RowTitle(panel, $"Entry order · {briefing?.EntryWatch?.ToString() ?? "On arrival"}", paper);
        if (briefing?.AuthorizeRelease == true) RowTitle(panel, "Final release authorized for this expedition", paper);
        Note(panel, CastleRoad, paper);
        RowTitle(panel, paper ? "Forecast at departure" : "Travel forecast", paper);
        if (!paper) Note(panel, $"Depart · {Date(departure)}", paper);
        Note(panel, $"Arrive · {Date((int)forecast.ArrivalTick)}", paper);
        string wait = forecast.WaitWatches == 1 ? "1 watch" : $"{forecast.WaitWatches} watches";
        string food = forecast.CampRationsPerPerson == 1 ? "1 ration" : $"{forecast.CampRationsPerPerson} rations";
        Note(panel, $"Camp outside · {wait} · {food} each", paper);
        Note(panel, $"Enter · {Date((int)forecast.EntryTick)} · 1 watch inside", paper);
        Note(panel, $"Home · {Date((int)(bookedReturn ?? forecast.ReturnTick))}", paper);
        if (!paper && briefing?.EntryWatch != null)
            Note(panel, "Road delays may change the wait and overnight rations.");
    }

    private void DrawCastleApproach(Control sheet, DestinationView site)
    {
        Note(sheet, CastleRoad, true);
        ButtonFor(sheet, "Prepare via Reifenstein · 1 watch", async () => await OpenDraft(destination: site.Id), paper: true);
        foreach (var goal in site.Briefings.Goals.Where(g => g.TargetId != null))
            Note(sheet, $"Reported opportunity · {goal.Name}", true);
        if (site.CanAuthorizeRelease)
            Note(sheet, "A warning reached the inn. Final release requires a separate order on a later expedition.", true);
    }
}
