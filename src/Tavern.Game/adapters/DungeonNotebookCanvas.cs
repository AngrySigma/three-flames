using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Tavern.Game;

internal sealed partial class DungeonNotebookCanvas : Control
{
    private const float Margin = 15f;
    private const float RoomHeight = 48f;
    private const float RowHeight = 98f;
    private static readonly Color Line = new("#74543a");
    private static readonly Color Exit = new("#96673d");
    private readonly DungeonNotebook notebook;
    private readonly Font font;
    private readonly IReadOnlyList<string[]> layers;
    private readonly Dictionary<string, Button> buttons = new();
    private readonly Dictionary<string, Rect2> rooms = new();

    public DungeonNotebookCanvas(DungeonNotebook notebook, Font font)
    {
        this.notebook = notebook;
        this.font = font;
        layers = ChartLayers(notebook);
        MouseFilter = MouseFilterEnum.Ignore;
        Resized += Arrange;
    }

    public override void _Ready() => Arrange();

    public void PlaceRoom(string id, Button button)
    {
        buttons.Add(id, button);
        AddChild(button);
        Arrange();
    }

    private void Arrange()
    {
        if (Size.X <= Margin * 2f) return;
        float width = Size.X - Margin * 2f;
        int columns = Math.Clamp((int)(width / 130f), 1, 4);
        int row = 0;
        rooms.Clear();
        foreach (var layer in layers)
        foreach (var ids in layer.Chunk(columns))
        {
            float slot = width / ids.Length;
            float cardWidth = MathF.Min(slot - 10f, 162f);
            for (int i = 0; i < ids.Length; i++)
            {
                var area = new Rect2(Margin + slot * (i + 0.5f) - cardWidth / 2f, Margin + row * RowHeight, cardWidth, RoomHeight);
                rooms.Add(ids[i], area);
                if (!buttons.TryGetValue(ids[i], out var button)) continue;
                button.Position = area.Position;
                button.Size = area.Size;
            }
            row++;
        }
        float end = rooms.Values.Max(area => area.End.Y);
        float footer = notebook.Exits.Any(exit => rooms[exit.Room].End.Y == end) ? 39f : Margin;
        CustomMinimumSize = new Vector2(0f, end + footer);
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (rooms.Count == 0) return;
        var background = new Rect2(Vector2.Zero, Size);
        DrawRect(background, new Color("#dec49a"));
        DrawRect(background.Grow(-0.5f), new Color("#b69a72"), filled: false);

        foreach (var links in notebook.Passages.GroupBy(link => string.CompareOrdinal(link.From, link.To) < 0
            ? (link.From, link.To) : (link.To, link.From)))
        {
            var parallel = links.ToArray();
            for (int i = 0; i < parallel.Length; i++)
            {
                float step = MathF.Min(12f, 30f / Math.Max(1, parallel.Length - 1));
                DrawPassage(parallel[i], (i - (parallel.Length - 1) / 2f) * step);
            }
        }

        foreach (var exits in notebook.Exits.GroupBy(exit => exit.Room))
        {
            var room = rooms[exits.Key];
            int count = exits.Count();
            for (int i = 0; i < count; i++)
            {
                var start = new Vector2(room.Position.X + room.Size.X * (i + 1) / (count + 1), room.End.Y);
                var end = start + new Vector2(0f, 23f);
                DrawDashedLine(start, end, Exit, 2f, 4f, true);
                DrawCircle(end, 8f, new Color("#dec49a"), true, antialiased: true);
                DrawArc(end, 8f, 0f, Mathf.Tau, 22, Exit, 1f, true);
                DrawString(font, end + new Vector2(-4f, 5f), "?", fontSize: 15, modulate: Line);
            }
        }
    }

    private void DrawPassage(DungeonPassage passage, float offset)
    {
        var from = rooms[passage.From];
        var to = rooms[passage.To];
        if (from.Position.Y == to.Position.Y)
        {
            bool rightward = from.Position.X < to.Position.X;
            var start = new Vector2(rightward ? from.End.X : from.Position.X, from.GetCenter().Y + offset);
            var end = new Vector2(rightward ? to.Position.X : to.End.X, to.GetCenter().Y + offset);
            DrawLine(start, end, Line, 2.2f, true);
            if (passage.OneWay) Arrow(start.Lerp(end, 0.65f), (end - start).Normalized());
            return;
        }
        bool downward = from.Position.Y < to.Position.Y;
        var a = new Vector2(from.GetCenter().X + offset, downward ? from.End.Y : from.Position.Y);
        var b = new Vector2(to.GetCenter().X + offset, downward ? to.Position.Y : to.End.Y);
        float bend = (a.Y + b.Y) / 2f + offset;
        DrawPolyline([a, new(a.X, bend), new(b.X, bend), b], Line, 2.2f, true);
        if (passage.OneWay) Arrow(new(b.X, b.Y + (downward ? -9f : 9f)), downward ? Vector2.Down : Vector2.Up);
    }

    private void Arrow(Vector2 at, Vector2 along)
    {
        var side = along.Orthogonal();
        DrawColoredPolygon([at + 6f * along, at - 5f * along + 4f * side, at - 5f * along - 4f * side], Line);
    }

    private static List<string[]> ChartLayers(DungeonNotebook notebook)
    {
        var neighbours = notebook.Passages.SelectMany(link => new[] { (link.From, link.To), (link.To, link.From) })
            .ToLookup(pair => pair.Item1, pair => pair.Item2);
        var unplaced = notebook.Rooms.Select(room => room.Id).ToHashSet(StringComparer.Ordinal);
        var layers = new List<string[]>();
        foreach (string start in notebook.Rooms.Select(room => room.Id).Prepend(notebook.Entrance))
        {
            if (!unplaced.Remove(start)) continue;
            string[] waiting = [start];
            while (waiting.Length > 0)
            {
                layers.Add(waiting);
                waiting = waiting.SelectMany(room => neighbours[room]).Where(unplaced.Remove).ToArray();
            }
        }
        return layers;
    }
}
