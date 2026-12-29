using System.Collections.Generic;
using System.Linq;
using Godot;
using Tavern.Application;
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
        if (view.Destinations.FirstOrDefault(destination => destination.Id == entry.Destination)?.DungeonKnowledge != null)
        {
            var oldObservations = view.Library.Where(departure => departure.Destination == entry.Destination)
                .SelectMany(departure => departure.Reports.Select((report, i) => (departure, report, i)))
                .Where(item => (item.report.ReturnTick, item.departure.DepartureTick, item.i)
                    .CompareTo((current.ReturnTick, entry.DepartureTick, index)) < 0)
                .SelectMany(item => item.report.Log).Select(WitnessKey).ToHashSet();
            return current.Log.Where(item => item.DungeonText != null && item.Action is
                    "DungeonRoomMapped" or "DungeonPassageMapped" or "DungeonCue" or "DungeonPickupSeen" or "DungeonReport")
                .Where(item => oldObservations.Add(WitnessKey(item)))
                .Select(item => WitnessText(item.DungeonText!, new(entry.DepartureTick, index), item.Tick, item.Location))
                .Distinct();
        }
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
        return current.Log.SelectMany(KnowledgeTags).Except(earlier).Except(briefing).Select(Words);

        static (string Action, string? Subject, string Location, string? Text) WitnessKey(Observation item) =>
            (item.Action, item.Subject, item.Location, item.DungeonText);
    }

    private void DrawLibrary()
    {
        var catalogue = Flow(right);
        Heading(catalogue, "Library");
        Note(catalogue, $"Research value · {MoneyText.FromSechser(view.ResearchLibrarySilver)}");
        if (view.Services is { } services)
            foreach (var book in services.Offers.Where(q => q.Offer.ResearchValue > 0 && q.OrderedTick != null))
                Note(catalogue, $"{book.Offer.Name} · +{MoneyText.FromSechser(book.Offer.ResearchValue)}");

        ButtonFor(catalogue, "Regional map", () => Change(() => OpenRegionalMap()));
        var destinations = view.Destinations.Select(destination => destination.Id).ToHashSet();
        foreach (var id in view.Library.Select(entry => entry.Destination)) destinations.Add(id);
        foreach (string id in destinations.OrderBy(DestinationName))
            ButtonFor(catalogue, DestinationName(id), () => Change(() => SelectLibraryLocation(id)), examinedLocation == id);

        var chartPlaces = view.Destinations.Select(destination => destination.SiteKnowledge).OfType<QuarrySiteKnowledge>()
            .SelectMany(map => map.PublishedTags.Where(tag => tag.Kind == SiteTagKind.Room).Select(tag => tag.Id)
                .Prepend(map.Approach.To).Prepend(map.Approach.Id)).ToHashSet();
        foreach (var graph in view.Destinations.Select(destination => destination.DungeonKnowledge).OfType<Tavern.Application.DungeonKnowledgeView>())
            chartPlaces.UnionWith(graph.Rooms.Select(room => room.Id).Concat(graph.Passages.Select(link => link.Id))
                .Concat(graph.CueIds).Append(graph.EntranceId).Append(graph.ApproachId));
        var landmarks = view.KnownLocations.Where(id => !destinations.Contains(id) && !chartPlaces.Contains(id))
            .OrderBy(id => id).ToArray();
        if (landmarks.Length > 0)
        {
            Gap(catalogue);
            RowTitle(catalogue, "Recorded places");
            foreach (string id in landmarks)
                ButtonFor(catalogue, Words(id), () => Change(() => SelectLibraryLocation(id)), examinedLocation == id);
        }

        if (examinedLocation is not { } selected)
        {
            var empty = Sheet("Library", close: false);
            Note(empty, "Choose a map, destination or recorded place.", true);
            return;
        }

        bool isDestination = destinations.Contains(selected);
        var sheet = Sheet(isDestination ? DestinationName(selected) : Words(selected));
        var metadata = view.Destinations.FirstOrDefault(destination => destination.Id == selected);
        if (metadata?.DungeonKnowledge is { } dungeon)
        {
            if (view.RegionalMap.Destinations.Any(site => site.Id == selected))
                ButtonFor(sheet, "Open regional map", () => Change(() => OpenRegionalMap(selected)), paper: true);
            DrawDungeonNotebook(sheet, catalogue, PublishedNotebook(dungeon));
            return;
        }
        var observations = view.Library.Where(entry => !isDestination || entry.Destination == selected)
            .SelectMany(entry => entry.Reports).SelectMany(report => report.Log)
            .Where(observation => isDestination || observation.Location == selected).ToArray();
        if (metadata?.SiteKnowledge is { } map)
        {
            DrawDungeonNotebook(sheet, catalogue, ThuinsNotebook(map, observations));
            Gap(sheet);
            RowTitle(sheet, "Approach sketch", true);
            if (view.RegionalMap.Destinations.Any(site => site.Id == selected))
                ButtonFor(sheet, "Open regional map", () => Change(() => OpenRegionalMap(selected)), paper: true);
            Note(sheet, $"{Words(map.Approach.From)}   ─────────   {Words(map.Approach.To)}", true);
            Section("Other recorded features", metadata.KnownTags.Except(map.PublishedTags.Select(tag => tag.Id))
                .Where(id => id != map.Approach.Id && id != map.Approach.To).Select(tag => Words(tag)));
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
}
