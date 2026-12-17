using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;
using Tavern.Core.Expeditions;

namespace Tavern.Game;

internal enum DungeonFactKind { Obstacle, Treasure, Feature }
internal sealed record DungeonRoom(string Id, string Name);
internal sealed record DungeonPassage(string From, string To, bool OneWay = false);
internal sealed record DungeonExit(string Room, string Description);
internal sealed record DungeonFact(string Room, DungeonFactKind Kind, string Description);
internal sealed record DungeonNotebook(string Entrance, DungeonRoom[] Rooms, DungeonPassage[] Passages,
    DungeonExit[] Exits, DungeonFact[] Facts);

public partial class TownScreen
{
    private const string DungeonReviewLocation = "@dungeon-map-review";
    private string? examinedDungeonRoom;
    private DungeonReview? dungeonMapReview;
    private int dungeonReviewFrame;

    private sealed record DungeonReview(string Site, DungeonReviewFrame[] Frames);
    private sealed record DungeonReviewFrame(string Label, DungeonNotebook Notebook);

    private static DungeonReview ReadDungeonReview(string path)
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        using var file = System.IO.File.OpenRead(path);
        var review = JsonSerializer.Deserialize<DungeonReview>(file, options);
        if (review is not { Frames.Length: > 0 } || string.IsNullOrWhiteSpace(review.Site) ||
            review.Frames.Any(frame => string.IsNullOrWhiteSpace(frame.Label) || !Valid(frame.Notebook)))
            throw new InvalidDataException("The dungeon map review needs labeled frames with valid room references.");
        return review;

        static bool Valid(DungeonNotebook notebook)
        {
            if (notebook is not { Rooms.Length: > 0, Passages: not null, Exits: not null, Facts: not null } ||
                notebook.Rooms.Any(room => string.IsNullOrWhiteSpace(room.Id) || string.IsNullOrWhiteSpace(room.Name)))
                return false;
            var ids = notebook.Rooms.Select(room => room.Id).ToHashSet(StringComparer.Ordinal);
            return ids.Count == notebook.Rooms.Length && ids.Contains(notebook.Entrance) &&
                notebook.Passages.All(link => link.From != link.To && ids.Contains(link.From) && ids.Contains(link.To)) &&
                notebook.Exits.All(exit => ids.Contains(exit.Room) && !string.IsNullOrWhiteSpace(exit.Description)) &&
                notebook.Facts.All(fact => ids.Contains(fact.Room) && !string.IsNullOrWhiteSpace(fact.Description));
        }
    }

    private void SelectLibraryLocation(string id)
    {
        examinedLocation = id;
        examinedDungeonRoom = null;
    }

    private void DrawDungeonReviewControls(Control catalogue)
    {
        if (dungeonMapReview == null) return;
        ButtonFor(catalogue, "Dungeon map · Review fixture", () => Change(() => SelectLibraryLocation(DungeonReviewLocation)),
            examinedLocation == DungeonReviewLocation);
        if (examinedLocation != DungeonReviewLocation) return;
        var frames = Indented(catalogue);
        for (int i = 0; i < dungeonMapReview.Frames.Length; i++)
        {
            int frame = i;
            ButtonFor(frames, dungeonMapReview.Frames[i].Label, () => Change(() =>
            {
                dungeonReviewFrame = frame;
                examinedDungeonRoom = null;
            }), dungeonReviewFrame == frame);
        }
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
        var passages = knowledge.SurveyedPassages.Select(link => new DungeonPassage(link.From, link.To)).ToArray();
        var facts = new List<DungeonFact>();
        foreach (var tag in knowledge.PublishedTags)
        {
            if (tag.Kind == SiteTagKind.Room) continue;
            var kind = tag switch
            {
                { Kind: SiteTagKind.Creature, Name: "Feral dog" } => DungeonFactKind.Obstacle,
                { Kind: SiteTagKind.Feature, Name: "Loading tray" or "Tally stash" } => DungeonFactKind.Treasure,
                _ => DungeonFactKind.Feature
            };
            string description = tag.Name;
            if (knowledge.ReportedCoinPickups.Contains(tag.Id)) description += " · taken";
            else if (tag.Name == "Feral dog" && knowledge.ReportedClearBay) description += " · bay reported clear";
            else if (tag.Name == "Loading tray" && observations.Any(o => o.Subject == tag.Id && o.Action == "FoundTrayEmpty"))
                description += " · found empty";
            facts.Add(new(tag.LocationId, kind, description));
        }
        foreach (string room in observations.Where(o => o.Action == "HeardDogWarning").Select(o => o.Location).Distinct())
            facts.Add(new(room, DungeonFactKind.Obstacle, "Growling heard from a passage"));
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
            var facts = notebook.Facts.Where(fact => roomName == null || fact.Room == examinedDungeonRoom).ToArray();
            var exits = notebook.Exits.Where(exit => roomName == null || exit.Room == examinedDungeonRoom).ToArray();
            if (facts.Length == 0 && exits.Length == 0) Note(notes, "No further details have reached the tavern.");
            foreach (var (kind, title) in new[]
            {
                (DungeonFactKind.Obstacle, "Reported obstacles"),
                (DungeonFactKind.Treasure, "Treasure leads"),
                (DungeonFactKind.Feature, "Other observations")
            })
            {
                var matching = facts.Where(fact => fact.Kind == kind).ToArray();
                if (matching.Length == 0) continue;
                RowTitle(notes, title);
                foreach (var fact in matching) Note(notes, AtRoom(fact.Room, fact.Description));
            }
            if (exits.Length == 0) return;
            RowTitle(notes, "Unresolved exits");
            foreach (var exit in exits) Note(notes, AtRoom(exit.Room, exit.Description));

            string AtRoom(string id, string description)
            {
                string? label = notebook.Rooms.FirstOrDefault(room => room.Id == id)?.Name;
                return roomName == null && label != null ? $"{label} · {description}" : description;
            }
        }
    }
}
