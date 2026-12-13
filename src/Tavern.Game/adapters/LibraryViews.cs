using System.Collections.Generic;
using System.Linq;
using Godot;
using Tavern.Core.Expeditions;

namespace Tavern.Game;

public partial class TownScreen
{
    private static IEnumerable<string> KnowledgeTags(Observation observation)
    {
        if (observation.Mapped) yield return observation.Location;
        if (observation.BriefingTag is { } tag && (!observation.Mapped || tag != observation.Location))
            yield return tag;
        else if (CreatureTag(observation) is { } creature) yield return creature;
    }

    private static string? CreatureTag(Observation observation) => observation.Action switch
    {
        "DogSlain" or "DogBroke" => observation.BriefingTag,
        "WolfAmbush" => "wolves",
        "SawGoblinBows" => "goblins",
        "MetWanderingScouts" => "wandering-scouts",
        _ => null
    };

    private IEnumerable<string> NewKnowledge(LibraryEntry entry, int index)
    {
        var current = entry.Reports[index];
        var earlier = from departure in view.Library
                      where departure.Destination == entry.Destination
                      from published in departure.Reports.Select((report, i) => (report, i))
                      where (published.report.ReturnTick, departure.DepartureTick, published.i)
                          .CompareTo((current.ReturnTick, entry.DepartureTick, index)) < 0
                      from observation in published.report.Log
                      from tag in KnowledgeTags(observation)
                      select tag;
        var knownAtStart = view.Destinations.FirstOrDefault(destination => destination.Id == entry.Destination)?.SiteKnowledge;
        var briefing = knownAtStart != null ? new[] { knownAtStart.Approach.Id, knownAtStart.Approach.To } :
            entry.Destination == SmallSite.Id ? new[] { SmallSite.Entrance } : [];
        return current.Log.SelectMany(KnowledgeTags).Except(earlier).Except(briefing);
    }

    private void DrawLibrary()
    {
        var catalogue = Flow(right);
        Heading(catalogue, "Library");
        var destinations = view.Destinations.Select(destination => destination.Id).ToHashSet();
        foreach (var id in view.Library.Select(entry => entry.Destination)) destinations.Add(id);
        foreach (string id in destinations.OrderBy(DestinationName))
            ButtonFor(catalogue, DestinationName(id), () => Change(() => examinedLocation = id), examinedLocation == id);

        var landmarks = view.KnownLocations.Where(id => !destinations.Contains(id)).OrderBy(id => id).ToArray();
        if (landmarks.Length > 0)
        {
            Gap(catalogue);
            RowTitle(catalogue, "Recorded places");
            foreach (string id in landmarks)
                ButtonFor(catalogue, Words(id), () => Change(() => examinedLocation = id), examinedLocation == id);
        }

        if (examinedLocation is not { } selected)
        {
            var empty = Sheet("Library", close: false);
            Note(empty, "Choose a destination or recorded place.", true);
            return;
        }

        bool isDestination = destinations.Contains(selected);
        var sheet = Sheet(isDestination ? DestinationName(selected) : Words(selected));
        var metadata = view.Destinations.FirstOrDefault(destination => destination.Id == selected);
        var observations = view.Library.Where(entry => !isDestination || entry.Destination == selected)
            .SelectMany(entry => entry.Reports).SelectMany(report => report.Log)
            .Where(observation => isDestination || observation.Location == selected).ToArray();
        if (metadata?.SiteKnowledge is { } map)
        {
            DrawPublishedTags(sheet, map.PublishedTags);
            Section("Features and leads", metadata.KnownTags.Except(map.PublishedTags.Select(tag => tag.Id)).Select(tag => Words(tag)));
            Gap(sheet);
            RowTitle(sheet, "Approach sketch", true);
            if (map.Mouth.Map == "sterzing-stage-a") DrawRegionalApproach(sheet, map.Mouth, DestinationName(selected));
            Note(sheet, $"{Words(map.Approach.From)}   ─────────   {Words(map.Approach.To)}", true);

            if (!map.SurveyedPassages.IsEmpty)
            {
                RowTitle(sheet, "Surveyed passages", true);
                string RoomName(string id) =>
                    map.PublishedTags.FirstOrDefault(tag => tag.Kind == SiteTagKind.Room && tag.Id == id)?.Name ?? Words(id);
                foreach (var passage in map.SurveyedPassages)
                    Note(sheet, $"{RoomName(passage.From)} ↔ {RoomName(passage.To)}", true);
            }
            return;
        }

        var publishedAtLocation = view.Destinations.SelectMany(destination => destination.SiteKnowledge?.PublishedTags ?? [])
            .Where(tag => tag.LocationId == selected).ToArray();
        if (publishedAtLocation.Length > 0)
        {
            DrawPublishedTags(sheet, publishedAtLocation);
            return;
        }

        var creatures = observations.Select(CreatureTag).OfType<string>().Distinct().ToArray();
        var mapped = observations.Where(observation => observation.Mapped)
            .Select(observation => observation.Location).Distinct().ToArray();
        IEnumerable<string> startingTags = metadata?.KnownTags ?? [];
        var features = observations.SelectMany(KnowledgeTags).Concat(startingTags).Except(mapped).Except(creatures).ToArray();
        Section("Known creatures", creatures.Select(tag => Words(tag)));
        Section("Mapped places", mapped.Select(tag => Words(tag)));
        Section("Features and leads", features.Select(tag => Words(tag)));
        if (observations.Length == 0 && features.Length == 0)
            Note(sheet, "No expedition knowledge recorded here yet.", true);

        void Section(string title, IEnumerable<string> tags)
        {
            var entries = tags.ToArray();
            if (entries.Length == 0) return;
            RowTitle(sheet, title, true);
            Note(sheet, string.Join(" · ", entries), true);
        }
    }

    private void DrawPublishedTags(Control sheet, IEnumerable<PublishedSiteTag> tags)
    {
        foreach (var (kind, title) in new[]
        {
            (SiteTagKind.Creature, "Known creatures"),
            (SiteTagKind.Room, "Surveyed rooms"),
            (SiteTagKind.Feature, "Recorded features")
        })
        {
            var names = tags.Where(tag => tag.Kind == kind).Select(tag => tag.Name).Distinct().ToArray();
            if (names.Length == 0) continue;
            RowTitle(sheet, title, true);
            Note(sheet, string.Join(" · ", names), true);
        }
    }

    private void DrawRegionalApproach(Control sheet, MapAnchor anchor, string name)
    {
        var frame = new Control { CustomMinimumSize = new Vector2(0, 372) };
        sheet.AddChild(frame);
        var terrain = Illustration("regional-terrain");
        Full(frame, terrain);
        var town = MapDot(frame, new Color("#fbdd93"));
        var destination = MapDot(frame, new Color("#dc6250"));
        void PlaceDots()
        {
            var native = terrain.Texture.GetSize();
            float scale = Mathf.Min(terrain.Size.X / native.X, terrain.Size.Y / native.Y);
            var drawn = native * scale;
            var origin = (terrain.Size - drawn) / 2f;
            town.Position = origin + drawn * new Vector2(861.35f / 1769f, 709.95f / 1388f) - town.Size / 2f;
            destination.Position = origin + drawn * new Vector2(anchor.X / (float)anchor.Width, anchor.Y / (float)anchor.Height)
                - destination.Size / 2f;
        }
        terrain.Resized += PlaceDots;
        PlaceDots();
        Note(sheet, $"Gold · Sterzing   /   Red · {name}", true);
    }

    private static Panel MapDot(Control parent, Color colour)
    {
        var dot = new Panel { Size = new Vector2(7, 7), MouseFilter = MouseFilterEnum.Ignore };
        dot.AddThemeStyleboxOverride("panel", Frame(colour, Ink, 1, 4));
        parent.AddChild(dot);
        return dot;
    }
}
