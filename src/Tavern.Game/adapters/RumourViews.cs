using System.Linq;
using Godot;
using Tavern.Application;

namespace Tavern.Game;

public partial class TownScreen
{
    private int? pendingRumourTick;
    private string? rumourDestination;
    private int rumourIndex;

    // A completed search can have zero hearings. Remember the watch, even if a
    // dawn account or a visitor has to be dealt with before we can display it.
    private void RememberRumours() => pendingRumourTick = view.Time.Tick;

    private void ShowRumourResult()
    {
        if (pendingRumourTick is not int tick) return;
        pendingRumourTick = null;
        var heard = view.Rumours.Where(r => r.Hearing.Tick == tick).ToArray();
        var sheet = OpenDecisionCard(760);
        canCancelDecision = true;

        void Page(int index)
        {
            Clear(sheet);
            bool multiple = heard.Length > 1;
            string title = multiple ? $"Rumours · {index + 1} of {heard.Length}" : "Rumours";
            Heading(sheet, title, Date(tick), paper: true);
            if (heard.Length == 0)
                sheet.AddChild(Text("No news this watch.", 24, Ink));
            else
            {
                var body = DecisionBody(sheet, 440, out var scroll);
                scroll.FocusMode = FocusModeEnum.All;
                if (multiple) body.CustomMinimumSize = new Vector2(0, 300);
                DrawHearing(body, heard[index]);
                Note(sheet, "Filed in the Library under Rumours.", true);
            }

            var nav = new HBoxContainer();
            sheet.AddChild(nav);
            if (multiple)
                ButtonFor(nav, "‹  Previous", () => Page(index - 1), paper: true, disabled: index == 0)
                    .SizeFlagsHorizontal = SizeFlags.ExpandFill;
            var close = ButtonFor(nav, "Close rumours", CloseDecision, paper: true);
            close.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            close.Alignment = HorizontalAlignment.Center;
            if (multiple)
            {
                var next = ButtonFor(nav, "Next  ›", () => Page(index + 1), paper: true, disabled: index == heard.Length - 1);
                next.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                next.Alignment = HorizontalAlignment.Right;
                if (!next.Disabled)
                {
                    next.GrabFocus();
                    return;
                }
            }
            close.GrabFocus();
        }

        Page(0);
    }

    private void OpenRumours(string? destination = null)
    {
        rumourDestination = destination;
        rumourIndex = 0;
        ChooseRoom(Room.Rumours);
    }

    private void DrawRumours()
    {
        var list = Flow(right);
        Heading(list, "Rumours", rumourDestination == null ? "Most recent first" : DestinationName(rumourDestination));
        ButtonFor(list, "Back to Library", () => BackToLibrary(rumourDestination));
        if (rumourDestination != null) ButtonFor(list, "All rumours", () => OpenRumours());

        var heard = view.Rumours.Reverse().Where(r => rumourDestination == null ||
            r.Subject == rumourDestination || RumourLead(r)?.Id == rumourDestination).ToArray();
        if (heard.Length == 0)
        {
            var empty = Sheet("Rumours", close: false);
            Note(empty, rumourDestination == null ? "No rumours heard yet."
                : $"No rumours heard about {DestinationName(rumourDestination)} yet.", true);
            return;
        }

        for (int i = 0; i < heard.Length; i++)
        {
            int index = i;
            var rumour = heard[i];
            string repeat = rumour.Hearing.Repeat ? " · Repeat" : "";
            string label = $"{i + 1}. {RumourSubject(rumour)}\n{Date(rumour.Hearing.Tick)}{repeat}";
            var button = ButtonFor(list, label, () => Change(() => rumourIndex = index), i == rumourIndex);
            button.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        }
        var selected = heard[rumourIndex];
        var sheet = Sheet($"Rumours · {rumourIndex + 1} of {heard.Length}", Date(selected.Hearing.Tick), close: false);
        DrawHearing(sheet, selected);
    }

    // Only the published destinations can supply names. A subject can file a
    // hearing in the right book without putting an approach on the map.
    private DestinationView? RumourLead(RumourView rumour) => view.Destinations.FirstOrDefault(site =>
        site.DungeonKnowledge is { } dungeon && rumour.Grants.Contains(dungeon.ApproachId) &&
            rumour.Grants.Contains(dungeon.EntranceId) ||
        site.SiteKnowledge is { } quarry && rumour.Grants.Contains(quarry.Approach.Id) &&
            rumour.Grants.Contains(quarry.Approach.To) ||
        site.Megadungeon != null && rumour.Grants.Contains(site.Id) &&
            view.RegionalMap.Routes.Any(route => route.DestinationId == site.Id && rumour.Grants.Contains(route.Id)));

    private string RumourSubject(RumourView rumour)
    {
        var site = view.Destinations.FirstOrDefault(d => d.Id == rumour.Subject) ?? RumourLead(rumour);
        if (site != null) return DestinationName(site.Id);
        return rumour.Subject == "sterzing-market" ? "Sterzing market" : "Town gossip";
    }

    private void DrawHearing(Control body, RumourView rumour)
    {
        body.AddChild(Text(RumourSubject(rumour), 26, Ink, title: true));
        Note(body, rumour.Hearing.Repeat ? "Hearsay · Repeat" : "Hearsay · First hearing", true);
        body.AddChild(Text(rumour.Text, 23, Ink));
        body.AddChild(new HSeparator());
        if (RumourLead(rumour) is not { } site)
        {
            Note(body, "No route given.", true);
            return;
        }
        string? entrance = site.DungeonKnowledge?.EntranceName ?? (site.SiteKnowledge == null ? null : "Quarry mouth");
        string road = $"On the map · Route to {DestinationName(site.Id)}";
        RowTitle(body, entrance == null ? road : $"{road} · {entrance}", true);
        bool visited = view.Library.Where(entry => entry.Destination == site.Id)
            .SelectMany(entry => entry.Reports).SelectMany(report => report.Log)
            .Any(o => o is { Action: "ReachedEntrance", Mapped: true });
        Note(body, visited ? "An expedition reported reaching this entrance."
            : "No expedition has reported reaching this entrance.", true);
    }
}
