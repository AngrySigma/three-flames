using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;
using Tavern.Application;

namespace Tavern.Game;

internal sealed record RegionalMapArtwork(Texture2D Texture, RegionalMapArtwork.Geometry Registration)
{
    internal sealed record Geometry(Dictionary<string, float[]> Waypoints,
        Dictionary<string, Connection> Connections, Dictionary<string, Crossing> Crossings);
    internal sealed record Connection(string Kind, float[][] Bends);
    internal sealed record Crossing(float[] Point, string Kind);

    internal static RegionalMapArtwork Load(string name)
    {
        string path = $"res://art/region/{name}";
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        using var source = typeof(RegionalMapArtwork).Assembly.GetManifestResourceStream(name + ".json")
            ?? throw new InvalidDataException($"Missing artwork registration for {name}.");
        var registration = JsonSerializer.Deserialize<Geometry>(source, options)
            ?? throw new InvalidDataException($"Empty artwork registration for {name}.");
        return new(GD.Load<Texture2D>(path + ".png"), registration);
    }
}

internal partial class RegionalMapCanvas(RegionalMapArtwork artwork, RegionalMapView map,
    Font font, RegionalRouteView? selected, bool atlas, string[] candidates) : Control
{
    private static readonly Color Ink = new("#32251e");
    private static readonly Color Parchment = new("#ffedc8");
    private static readonly Color Road = new("#8e512c");
    private static readonly Color Track = new("#4d4d36");
    private static readonly Color Water = new("#235564");
    private static readonly Color Quarry = new("#9c3227");
    private static readonly Color Candidate = new("#6f3a77");
    private static readonly Color Town = new("#a86821");

    internal RegionalMapView Map => map;
    internal Rect2 ImageRectangle
    {
        get
        {
            var native = artwork.Texture.GetSize();
            float scale = Mathf.Min(Size.X / native.X, Size.Y / native.Y);
            var drawn = native * scale;
            return new Rect2((Size - drawn) / 2f, drawn);
        }
    }

    public override void _Ready() => Resized += QueueRedraw;

    public override void _Draw()
    {
        if (Size.X <= 0 || Size.Y <= 0) return;
        var image = ImageRectangle;
        DrawRect(image.Grow(1), Ink);
        DrawTextureRect(artwork.Texture, image, false);
        var registration = artwork.Registration;
        var publicPoints = map.WaypointIds.ToHashSet();
        var destinations = map.Destinations.Where(site => publicPoints.Contains(site.WaypointId)).ToArray();
        var sitePoints = destinations.Select(site => site.WaypointId).ToHashSet();

        foreach (var link in map.Connections)
        {
            if (!registration.Connections.TryGetValue(link.Id, out var trace) ||
                !publicPoints.Contains(link.FromWaypointId) || !publicPoints.Contains(link.ToWaypointId) ||
                !registration.Waypoints.TryGetValue(link.FromWaypointId, out var from) ||
                !registration.Waypoints.TryGetValue(link.ToWaypointId, out var to)) continue;

            // Geometry is stored in the Stage B source order, even when travel runs the other way.
            if (!link.Id.StartsWith(link.FromWaypointId + "--", StringComparison.Ordinal)) (from, to) = (to, from);
            var path = new[] { from }.Concat(trace.Bends).Append(to).Select(Project).ToArray();
            bool closed = link.PassageReport?.Status == RegionalPassageStatus.Closed;
            bool emphasized = selected?.ConnectionIds.Contains(link.Id) == true;
            Color color = closed ? Quarry : trace.Kind switch
            {
                "roads" => Road,
                "low_water" => Water,
                _ => Track
            };
            float width = emphasized ? 3f : trace.Kind == "roads" ? 2.4f : 2f;
            DrawPolyline(path, Parchment, width + 2f, true);
            float dash = atlas
                ? trace.Kind == "low_water" ? 2f : trace.Kind == "tracks" ? 5f : 0f
                : link.Knowledge == RegionalConnectionKnowledge.Rumoured ? 6f : 0f;
            if (dash == 0) DrawPolyline(path, color, width, true);
            else DrawDashes(path, color, width, dash);

            Vector2 crossingPoint = path[path.Length / 2];
            if (link.CrossingId is { } id && registration.Crossings.TryGetValue(id, out var crossing))
            {
                crossingPoint = Project(crossing.Point);
                DrawSymbol(crossingPoint, Water, 5, diamond: crossing.Kind == "ford");
            }
            if (closed) DrawClosure(crossingPoint);
        }

        foreach (string id in map.WaypointIds)
        {
            if (!registration.Waypoints.TryGetValue(id, out var coordinates)) continue;
            var point = Project(coordinates);
            if (id == "sterzing")
            {
                DrawPin(point, Town);
                DrawMapLabel(point, "Sterzing");
            }
            else if (!sitePoints.Contains(id))
            {
                DrawCircle(point, 2.5f, Parchment, true, antialiased: true);
                DrawCircle(point, 1.4f, Ink, true, antialiased: true);
            }
        }
        foreach (var sites in destinations.GroupBy(d => d.WaypointId))
        {
            var site = sites.FirstOrDefault(d => d.Id == selected?.DestinationId) ?? sites.First();
            if (!registration.Waypoints.TryGetValue(site.WaypointId, out var coordinates)) continue;
            var point = Project(coordinates);
            if (candidates.Contains(site.WaypointId)) DrawSymbol(point, Candidate, 6, diamond: true);
            else DrawPin(point, Quarry);
            DrawMapLabel(point, site.Name, 15);
        }
    }

    internal Vector2 Project(float[] coordinates)
    {
        var image = ImageRectangle;
        return image.Position + new Vector2(coordinates[0], coordinates[1]) * (image.Size.X / artwork.Texture.GetWidth());
    }

    private void DrawPin(Vector2 point, Color colour)
    {
        DrawCircle(point, 5.5f, Parchment, true, antialiased: true);
        DrawCircle(point, 4f, colour, true, antialiased: true);
    }

    private void DrawSymbol(Vector2 point, Color colour, float radius, bool diamond)
    {
        Vector2[] Vertices(float r) => diamond
            ? [point + Vector2.Up * r, point + Vector2.Right * r, point + Vector2.Down * r, point + Vector2.Left * r]
            : [point + new Vector2(-r, -r), point + new Vector2(r, -r),
                point + new Vector2(r, r), point + new Vector2(-r, r)];
        DrawColoredPolygon(Vertices(radius + 1.5f), Parchment);
        DrawColoredPolygon(Vertices(radius), colour);
    }

    private void DrawClosure(Vector2 point)
    {
        DrawCircle(point, 9f, Parchment, true, antialiased: true);
        DrawCircle(point, 7f, Quarry, true, antialiased: true);
        var down = new Vector2(3, 3);
        var up = new Vector2(3, -3);
        DrawLine(point - down, point + down, Parchment, 1.6f, true);
        DrawLine(point - up, point + up, Parchment, 1.6f, true);
    }

    private void DrawMapLabel(Vector2 point, string text, int size = 17)
    {
        float width = font.GetStringSize(text, fontSize: size).X;
        var rect = ImageRectangle;
        float x = Mathf.Clamp(point.X + 8, rect.Position.X + 5, rect.End.X - width - 5);
        var baseline = new Vector2(x, point.Y - 8);
        DrawStringOutline(font, baseline, text, fontSize: size, size: 5, modulate: Parchment);
        DrawString(font, baseline, text, fontSize: size, modulate: Ink);
    }

    private void DrawDashes(Vector2[] path, Color color, float width, float dash)
    {
        float remaining = dash;
        bool drawing = true;
        for (int i = 1; i < path.Length; i++)
        {
            var length = path[i - 1].DistanceTo(path[i]);
            var direction = path[i - 1].DirectionTo(path[i]);
            for (float offset = 0; offset < length;)
            {
                float step = Mathf.Min(remaining, length - offset);
                if (drawing)
                    DrawLine(path[i - 1] + direction * offset, path[i - 1] + direction * (offset + step), color, width, true);
                offset += step;
                remaining -= step;
                if (remaining > 0.001f) continue;
                drawing = !drawing;
                remaining = drawing ? dash : 4;
            }
        }
    }
}
