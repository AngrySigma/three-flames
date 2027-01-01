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
        var site = view.Destinations.FirstOrDefault(destination => destination.Id == entry.Destination);
        // A trip through either entrance can supply the tavern's first account
        // of a region. Compare only with reports already delivered at that time.
        var earlier = from departure in view.Library
                      where site?.Megadungeon != null ? IsRegionEntrance(departure.Destination)
                          : departure.Destination == entry.Destination
                      from published in departure.Reports.Select((report, i) => (report, i))
                      where (published.report.ReturnTick, departure.DepartureTick, published.i)
                          .CompareTo((current.ReturnTick, entry.DepartureTick, index)) < 0
                      from observation in published.report.Log
                      select observation;
        if (site?.Megadungeon is { } regions)
        {
            var known = earlier.Where(o => o.Mapped).Select(o => o.Location).ToHashSet();
            return current.Log.Where(o => o.Mapped && !known.Contains(o.Location))
                .Select(o => regions.Regions.FirstOrDefault(region => region.Id == o.Location)?.Name)
                .OfType<string>().Distinct();
        }
        if (site?.DungeonKnowledge != null)
        {
            var oldObservations = earlier.Select(WitnessKey).ToHashSet();
            return current.Log.Where(item => item.DungeonText != null && item.Action is
                    "DungeonRoomMapped" or "DungeonPassageMapped" or "DungeonCue" or "DungeonPickupSeen" or "DungeonReport")
                .Where(item => item.Subject is not ("rf-camp" or "rf-entry") && oldObservations.Add(WitnessKey(item)))
                .Select(item => WitnessText(item.DungeonText!, new(entry.DepartureTick, index), item.Tick, item.Location))
                .Distinct();
        }
        var knownAtStart = site?.SiteKnowledge;
        var briefing = knownAtStart != null ? new[] { knownAtStart.Approach.Id, knownAtStart.Approach.To } :
            entry.Destination == SmallSite.Id ? new[] { SmallSite.Entrance } : [];
        return current.Log.SelectMany(KnowledgeTags).Except(earlier.SelectMany(KnowledgeTags)).Except(briefing).Select(Words);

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

        ButtonFor(catalogue, "All journals", () => OpenJournal());
        if (examinedLocation == null) ButtonFor(catalogue, "Rumours", () => OpenRumours());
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
        // The regional map and entrance sheets already cover these identifiers.
        // Keep passage and road keys out of the list of standalone places.
        chartPlaces.UnionWith(view.Destinations.Where(site => site.Megadungeon != null).SelectMany(site => site.KnownTags));
        chartPlaces.UnionWith(view.Library.Where(entry => IsRegionEntrance(entry.Destination))
            .SelectMany(entry => entry.Reports).SelectMany(report => report.Log)
            .Where(item => item.Mapped).Select(item => item.Location));
        chartPlaces.UnionWith(view.RegionalMap.Connections.Select(connection => connection.Id));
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
            Note(empty, "Browse journals and rumours, or choose a map, destination or recorded place.", true);
            return;
        }

        bool isDestination = destinations.Contains(selected);
        var sheet = Sheet(isDestination ? DestinationName(selected) : Words(selected));
        if (isDestination)
        {
            ButtonFor(sheet, "Journals", () => OpenJournal(selected), paper: true);
            ButtonFor(sheet, "Rumours", () => OpenRumours(selected), paper: true);
        }
        var metadata = view.Destinations.FirstOrDefault(destination => destination.Id == selected);
        if (metadata?.Megadungeon is { } regions)
        {
            DrawRegionEntrance(sheet, regions);
            ButtonFor(sheet, $"Prepare via {metadata.Name} · 1 watch",
                async () => await OpenDraft(destination: selected), paper: true);
            if (view.RegionalMap.Destinations.Any(site => site.Id == selected))
                ButtonFor(sheet, "Open regional map", () => Change(() => OpenRegionalMap(selected)), paper: true);
            DrawRegionRoutes(sheet, regions);
            var reports = view.Library.Reverse().Where(e => !e.Reports.IsEmpty && IsRegionEntrance(e.Destination)).ToArray();
            if (reports.Length > 0) RowTitle(sheet, "Expedition accounts", true);
            foreach (var entry in reports)
                ButtonFor(sheet, $"{DestinationName(entry.Destination)} · {Date(entry.DepartureTick)}",
                    () => OpenJournal(entry.Destination, entry.DepartureTick), paper: true);
            return;
        }
        if (metadata?.DungeonKnowledge is { } dungeon)
        {
            if (metadata.Id == CastleId) DrawCastleApproach(sheet, metadata);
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

    private bool IsRegionEntrance(string id) =>
        view.Destinations.Any(site => site.Id == id && site.Megadungeon != null);

    private void DrawRegionEntrance(Control sheet, MegadungeonView map)
    {
        RowTitle(sheet, "Beneath Sterzing", true);
        var entrance = map.Regions.FirstOrDefault(region => region.Id == map.EntranceRegionId);
        Note(sheet, entrance == null ? "No one has reported where this entrance leads."
            : $"First region · {entrance.Name}", true);
    }

    private void DrawRegionRoutes(Control sheet, MegadungeonView map)
    {
        if (map.Regions.IsEmpty) return;
        Gap(sheet);
        RowTitle(sheet, "Reported regions", true);
        Note(sheet, string.Join(" · ", map.Regions.Select(region => region.Name)), true);
        var names = map.Regions.ToDictionary(region => region.Id, region => region.Name);
        if (map.Routes.IsEmpty) return;
        RowTitle(sheet, "Reported routes", true);
        foreach (var route in map.Routes)
        {
            if (!names.TryGetValue(route.From, out var from) || !names.TryGetValue(route.To, out var to)) continue;
            string duration = route.TravelWatches == 1 ? "1 watch" : $"{route.TravelWatches} watches";
            Note(sheet, $"{from} — {to} · {duration}", true);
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
