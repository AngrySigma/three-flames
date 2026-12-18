using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Tavern.Application;
using Tavern.Core.Expeditions;

namespace Tavern.Game;

internal enum NotebookFactKind { Obstacle, Treasure, Rescue, Feature }
internal sealed record DungeonRoom(string Id, string Name);
internal sealed record DungeonPassage(string Id, string From, string To, bool OneWay = false, int? Feet = null);
internal sealed record DungeonExit(string Room, string Description, ReportReference? Report = null, int? ObservedTick = null);
internal sealed record DungeonFact(string Location, NotebookFactKind Kind, string Description,
    ReportReference? Report = null, int? ObservedTick = null, int? SearchDeparture = null);
internal sealed record DungeonNotebook(string Entrance, DungeonRoom[] Rooms, DungeonPassage[] Passages,
    DungeonExit[] Exits, DungeonFact[] Facts);

public partial class TownScreen
{
    private string? examinedDungeonRoom;

    private void SelectLibraryLocation(string id)
    {
        examinedLocation = id;
        examinedDungeonRoom = null;
    }

    private DungeonNotebook PublishedNotebook(DungeonKnowledgeView map)
    {
        var rooms = map.Rooms.Select(room => new DungeonRoom(room.Id, room.Name))
            .Prepend(new(map.EntranceId, map.EntranceName)).DistinctBy(room => room.Id).ToArray();
        var known = rooms.Select(room => room.Id).ToHashSet();
        var passages = map.Passages.Where(link => known.Contains(link.From) && known.Contains(link.To))
            .Select(link => new DungeonPassage(link.Id, link.From, link.To, link.OneWay, link.Feet)).ToArray();
        var exits = map.UnresolvedExits.Where(exit => known.Contains(exit.OriginRoom))
            .Select(exit => new DungeonExit(exit.OriginRoom, WitnessText(exit.Text, exit.Report, exit.ObservedTick, exit.OriginRoom),
                exit.Report, exit.ObservedTick)).ToArray();
        var facts = new List<DungeonFact>();
        foreach (var fact in map.Facts)
        {
            var kind = fact.Kind switch
            {
                DungeonFactKind.Obstacle => NotebookFactKind.Obstacle,
                DungeonFactKind.TreasureLead => NotebookFactKind.Treasure,
                _ => NotebookFactKind.Feature
            };
            string description = WitnessText(fact.Text, fact.Report, fact.ObservedTick, fact.Location);
            if (fact.Cleared) description += " · reported cleared";
            facts.Add(new(fact.Location, kind, description, fact.Report, fact.ObservedTick));
        }
        foreach (var find in map.Finds)
        {
            string status = find.Spent ? "spent" : find.Collected ? "taken" : "reported present";
            string value = find.Silver > 0 ? $" · {find.Silver} silver" : "";
            facts.Add(new(find.Room, NotebookFactKind.Treasure, $"{find.Name}{value} · {status}", find.Report, find.ObservedTick));
        }
        foreach (var rescue in map.Rescues)
            facts.Add(new(rescue.WitnessLocation, NotebookFactKind.Rescue,
                $"{NameOf(rescue.PersonId)} · last seen here · departed {Date(rescue.OriginDepartureTick)}",
                SearchDeparture: rescue.OriginDepartureTick));
        return new(map.EntranceId, rooms, passages, exits, facts.ToArray());
    }

    private string WitnessText(string text, ReportReference report, int tick, string location)
    {
        if (!text.Contains('{')) return text;
        var entry = view.Library.FirstOrDefault(item => item.DepartureTick == report.DepartureTick);
        var account = entry != null && report.ReportIndex >= 0 && report.ReportIndex < entry.Reports.Length
            ? entry.Reports[report.ReportIndex] : null;
        var observation = account?.Log.FirstOrDefault(item => item.Tick == tick && item.Location == location && item.DungeonText == text);
        string Person(string? id, string fallback) => view.Roster.FirstOrDefault(hire => hire.Person.Id == id) is { } known
            ? DisplayName(known.Person) : fallback;
        return text.Replace("{actor}", Person(observation?.Actor, "One of us"))
            .Replace("{person}", Person(observation?.Subject, "one of the missing"));
    }

    private static DungeonNotebook ThuinsNotebook(QuarrySiteKnowledge knowledge, IReadOnlyList<Observation> observations)
    {
        var publishedRooms = knowledge.PublishedTags.Where(tag => tag.Kind == SiteTagKind.Room)
            .ToDictionary(tag => tag.Id, tag => tag.Name);
        string mouth = knowledge.Approach.To;
        var rooms = knowledge.SurveyedPassages.SelectMany(link => new[] { link.From, link.To })
            .Concat(publishedRooms.Keys).Prepend(mouth).Distinct()
            .Select(id => new DungeonRoom(id, id == mouth ? "Quarry mouth" : publishedRooms.GetValueOrDefault(id, Words(id))))
            .ToArray();
        var passages = knowledge.SurveyedPassages.Select(link => new DungeonPassage(link.Id, link.From, link.To)).ToArray();
        var facts = new List<DungeonFact>();
        foreach (var tag in knowledge.PublishedTags)
        {
            if (tag.Kind == SiteTagKind.Room) continue;
            var kind = tag switch
            {
                { Kind: SiteTagKind.Creature, Name: "Feral dog" } => NotebookFactKind.Obstacle,
                { Kind: SiteTagKind.Feature, Name: "Loading tray" or "Tally stash" } => NotebookFactKind.Treasure,
                _ => NotebookFactKind.Feature
            };
            string description = tag.Name;
            if (knowledge.ReportedCoinPickups.Contains(tag.Id)) description += " · taken";
            else if (tag.Name == "Feral dog" && knowledge.ReportedClearBay) description += " · bay reported clear";
            else if (tag.Name == "Loading tray" && observations.Any(o => o.Subject == tag.Id && o.Action == "FoundTrayEmpty"))
                description += " · found empty";
            facts.Add(new(tag.LocationId, kind, description));
        }
        foreach (string room in observations.Where(o => o.Action == "HeardDogWarning").Select(o => o.Location).Distinct())
            facts.Add(new(room, NotebookFactKind.Obstacle, "Growling heard from a passage"));
        return new(mouth, rooms, passages, [], facts.ToArray());
    }

    private void DrawDungeonNotebook(Control sheet, Control catalogue, DungeonNotebook notebook)
    {
        RowTitle(sheet, "Dungeon map", true);
        Note(sheet, notebook.Passages.Length == 0 ? "No underground passages have been reported." :
            "Solid · Surveyed passage", true);
        if (notebook.Exits.Length > 0) Note(sheet, "Dashed · Reported exit, destination unknown", true);
        if (notebook.Passages.Any(link => link.OneWay)) Note(sheet, "Arrow · Reported one-way passage", true);

        var notes = Column(9);
        catalogue.AddChild(notes);
        var buttons = new Dictionary<string, Button>();
        var chart = new DungeonNotebookCanvas(notebook, fonts.Body) { Name = "DungeonNotebookCanvas" };
        sheet.AddChild(chart);
        foreach (var mapRoom in notebook.Rooms)
        {
            string id = mapRoom.Id;
            var roomButton = ActionButton(mapRoom.Name, paper: true);
            roomButton.Alignment = HorizontalAlignment.Center;
            roomButton.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            roomButton.TooltipText = mapRoom.Name;
            roomButton.ToggleMode = true;
            roomButton.Pressed += () => SelectRoom(examinedDungeonRoom == id ? null : id);
            buttons.Add(id, roomButton);
            chart.PlaceRoom(id, roomButton);
        }
        SelectRoom(examinedDungeonRoom);

        void SelectRoom(string? roomId)
        {
            examinedDungeonRoom = notebook.Rooms.Any(room => room.Id == roomId) ? roomId : null;
            foreach (var (id, button) in buttons) button.SetPressedNoSignal(id == examinedDungeonRoom);
            Clear(notes);
            Gap(notes);
            string? roomName = notebook.Rooms.FirstOrDefault(room => room.Id == examinedDungeonRoom)?.Name;
            Heading(notes, roomName ?? "Site notes");
            if (roomName != null) ButtonFor(notes, "All site notes", () => SelectRoom(null));
            var links = notebook.Passages.Where(link => examinedDungeonRoom == link.From || examinedDungeonRoom == link.To).ToArray();
            var facts = notebook.Facts.Where(fact => roomName == null || fact.Location == examinedDungeonRoom ||
                links.Any(link => link.Id == fact.Location)).ToArray();
            var exits = notebook.Exits.Where(exit => roomName == null || exit.Room == examinedDungeonRoom).ToArray();
            if (facts.Length == 0 && exits.Length == 0) Note(notes, "No further details have reached the tavern.");
            var measured = links.Where(link => link.Feet.HasValue).ToArray();
            if (measured.Length > 0)
            {
                RowTitle(notes, "Surveyed connections");
                foreach (var link in measured)
                    Note(notes, $"{PlaceName(link.From)} {(link.OneWay ? "→" : "↔")} {PlaceName(link.To)} · {link.Feet} ft");
            }
            foreach (var (kind, title) in new[]
            {
                (NotebookFactKind.Obstacle, "Reported obstacles"),
                (NotebookFactKind.Treasure, "Treasure leads"),
                (NotebookFactKind.Rescue, "Rescue leads"),
                (NotebookFactKind.Feature, "Other observations")
            })
            {
                var matching = facts.Where(fact => fact.Kind == kind).ToArray();
                if (matching.Length == 0) continue;
                RowTitle(notes, title);
                foreach (var fact in matching) WitnessNote(fact.Location, fact.Description, fact.Report, fact.ObservedTick);
                foreach (int tick in matching.Select(fact => fact.SearchDeparture).OfType<int>().Distinct()
                    .Where(view.SearchableDepartures.Contains))
                    ButtonFor(notes, $"Prepare search · {Date(tick)} · 1 watch", async () => await OpenDraft(tick));
            }
            if (exits.Length == 0) return;
            RowTitle(notes, "Unresolved exits");
            foreach (var exit in exits) WitnessNote(exit.Room, exit.Description, exit.Report, exit.ObservedTick);

            string PlaceName(string id)
            {
                if (notebook.Rooms.FirstOrDefault(room => room.Id == id) is { } known) return known.Name;
                if (notebook.Passages.FirstOrDefault(link => link.Id == id) is { } passage)
                    return $"{PlaceName(passage.From)} – {PlaceName(passage.To)}";
                return "Uncharted location";
            }

            void WitnessNote(string location, string description, ReportReference? report, int? tick)
            {
                string text = location == examinedDungeonRoom ? description : $"{PlaceName(location)} · {description}";
                var label = Text(text, 16, Muted);
                if (report != null && tick.HasValue)
                {
                    label.TooltipText = $"Observed {Date(tick.Value)}\nDeparture {Date(report.DepartureTick)} · Account {report.ReportIndex + 1}";
                    label.MouseFilter = MouseFilterEnum.Pass;
                }
                notes.AddChild(label);
            }
        }
    }
}
