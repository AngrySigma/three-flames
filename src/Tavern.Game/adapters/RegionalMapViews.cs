using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;
using Tavern.Application;

namespace Tavern.Game;

public partial class TownScreen
{
    private bool regionalMapOpen;
    private string? regionalDestination;
    private int? regionalReviewTick;
    private MapReview? regionalMapReview;
    private RegionalMapArtwork? regionalArtwork;

    private bool RegionalMapVisible => InTown && view.ActiveTownVisit == null &&
        place == Place.Tavern && room == Room.Library && regionalMapOpen;

    private sealed record MapReview(RegionalMapView Atlas, string[] MegadungeonCandidateWaypointIds, ReviewFrame[] ModelMoos);
    private sealed record ReviewFrame(int Tick, string Label, RegionalMapView Map);

    private static MapReview ReadMapReview(string path)
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        using var file = System.IO.File.OpenRead(path);
        var review = JsonSerializer.Deserialize<MapReview>(file, options);
        return review is { Atlas.MapId: "sterzing-basin", ModelMoos.Length: > 0, MegadungeonCandidateWaypointIds: not null }
            ? review : throw new InvalidDataException("This file is missing the Sterzing basin review views.");
    }

    private void OpenRegionalMap(string? destination = null)
    {
        regionalMapOpen = true;
        regionalDestination = destination;
    }

    private void DrawRegionalMap(VBoxContainer menu)
    {
        var frame = regionalMapReview?.ModelMoos.SingleOrDefault(item => item.Tick == regionalReviewTick);
        var map = frame?.Map ?? regionalMapReview?.Atlas ?? view.RegionalMap;
        bool atlas = regionalMapReview != null && frame == null;

        Heading(menu, "Regional map");
        ButtonFor(menu, "Back to Library", () => Change(() => regionalMapOpen = false));

        if (regionalMapReview == null && !map.Destinations.IsEmpty)
        {
            Gap(menu);
            RowTitle(menu, "Destination notes");
            foreach (var site in map.Destinations.OrderBy(site => DestinationName(site.Id)))
                ButtonFor(menu, DestinationName(site.Id), () => Change(() =>
                {
                    regionalMapOpen = false;
                    SelectLibraryLocation(site.Id);
                }), site.Id == regionalDestination);
        }

        if (regionalMapReview is { } review)
        {
            Gap(menu);
            RowTitle(menu, "Review fixture");
            ButtonFor(menu, "Full basin atlas", () => Change(() => regionalReviewTick = null), atlas);
            foreach (var example in review.ModelMoos)
                ButtonFor(menu, $"Moos · {example.Label}", () => Change(() => regionalReviewTick = example.Tick), frame == example);
        }

        Gap(menu);
        RowTitle(menu, "Map key");
        Note(menu, atlas
            ? "Solid · Road     Dashed · Track     Dotted · Low-water path"
            : "Dashed · Rumoured route     Solid · Witnessed route");
        if (map.Connections.Any(link => link.CrossingId != null))
            Note(menu, "Square · Bridge     Diamond · Ford");
        if (atlas)
            Note(menu, "Red · Expedition site     Violet · Candidate entrance");
        if (map.Destinations.IsEmpty)
            Note(menu, "Rumours and expedition accounts can add places and routes to this map.");
        foreach (var link in map.Connections.Where(link => link.PassageReport != null))
        {
            var report = link.PassageReport!;
            var from = MapPlace(link.FromWaypointId);
            var to = MapPlace(link.ToWaypointId);
            RowTitle(menu, $"{from} to {to}");
            Note(menu, $"{report.Status} · observed {Date(report.ObservedTick)}");
            Note(menu, $"Reported {Date(report.ReportedTick)}");
        }

        string MapPlace(string id) => map.Destinations.FirstOrDefault(site => site.WaypointId == id)?.Name
            ?? Words(char.ToUpperInvariant(id[0]) + id[1..]);

        string? detail = atlas ? "Review fixture · Full basin atlas" :
            frame == null ? null : $"Review fixture · Moos · {frame.Label} · {Date(frame.Tick)}";
        var sheet = Sheet("Sterzing basin", detail, close: false);
        if (map.MapId != "sterzing-basin")
        {
            Note(sheet, "The Library has no painting for this map yet.", true);
            return;
        }
        regionalArtwork ??= RegionalMapArtwork.Load("sterzing-basin-schematic");
        var selected = map.Routes.FirstOrDefault(route => route.DestinationId == regionalDestination);
        var chart = new RegionalMapCanvas(regionalArtwork, map, fonts.Heading, selected, atlas,
            atlas ? regionalMapReview!.MegadungeonCandidateWaypointIds : [])
        {
            Name = "RegionalMapCanvas",
            MouseFilter = MouseFilterEnum.Ignore
        };
        var scroll = sheet.GetParent().GetParent<ScrollContainer>();
        sheet.AddChild(chart);
        scroll.Resized += FitHeight;
        Callable.From(FitHeight).CallDeferred();

        void FitHeight()
        {
            if (!GodotObject.IsInstanceValid(scroll) || !scroll.IsInsideTree()) return;
            float header = sheet.GetChildren().OfType<Control>().Where(child => child != chart)
                .Sum(child => child.GetCombinedMinimumSize().Y)
                + sheet.GetThemeConstant("separation") * (sheet.GetChildCount() - 1);
            chart.CustomMinimumSize = new Vector2(0, Mathf.Clamp(scroll.Size.Y - header - 2f, 200f, 605f));
        }
    }
}
