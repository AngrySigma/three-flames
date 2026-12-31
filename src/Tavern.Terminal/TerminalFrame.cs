using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Tavern.Terminal;

internal sealed class TerminalFrame(int width, int height)
{
    internal const string Emphasis = "\u001b[1;33m";
    internal const string Selected = "\u001b[30;46m";
    internal const string Dim = "\u001b[2m";
    private const string Italic = "\u001b[3m";
    private const string Reset = "\u001b[0m";
    internal static string Italicize(string text) => Stylize(text, Italic);

    private readonly List<string> rows = [];
    internal int Width { get; } = Math.Max(1, width - 1);
    internal int Count => rows.Count;

    internal static (int Width, int Height) Size() =>
        (Math.Max(1, Console.WindowWidth), Math.Max(1, Console.WindowHeight));

    internal void Add(string text, string style = "") =>
        rows.Add(Stylize(Clip(Clean(text), Width), style));

    private static string Stylize(string text, string style) => style.Length == 0 ? text : style + text + Reset;

    internal (int Offset, int PageRows) AddBody(List<string> list, int selected, bool focused, List<string> details,
        int offset, int budget)
    {
        if (budget <= 0) return (offset, 0);

        bool columns = list.Count > 0 && Width >= 78;
        int gutter = columns ? Math.Min(33, Width / 3) : 0;
        int maxListRows = columns ? budget : Math.Max(1, budget / 3);
        int listRows = Math.Min(list.Count, maxListRows);
        int listStart = VisibleStart(selected, list.Count, listRows);
        int detailRows = columns ? budget : budget - listRows;
        int detailWidth = columns ? Width - gutter - 3 : Width;
        var wrapped = Wrap(details, detailWidth).ToList();
        bool scrollable = wrapped.Count > detailRows && detailRows >= 2;
        if (scrollable) detailRows--;
        offset = Math.Clamp(offset, 0, Math.Max(0, wrapped.Count - detailRows));
        var visibleDetails = wrapped.Skip(offset).Take(detailRows).ToList();
        if (scrollable)
        {
            string range = $"{offset + 1}–{offset + visibleDetails.Count} of {wrapped.Count} · PgUp/PgDn";
            visibleDetails.Add(Clip(range, detailWidth));
        }

        if (columns)
        {
            int shown = Math.Max(listRows, visibleDetails.Count);
            for (int i = 0; i < shown; i++)
            {
                string left = i < listRows ? Clip(Clean(list[listStart + i]), gutter).PadRight(gutter) : new string(' ', gutter);
                if (focused && i < listRows && listStart + i == selected)
                    left = Stylize(left, Selected);
                string right = i < visibleDetails.Count ? visibleDetails[i] : "";
                rows.Add(left + Stylize(" │ ", Dim) + right);
            }
        }
        else
        {
            for (int i = listStart; i < listStart + listRows; i++)
                Add(list[i], focused && i == selected ? Selected : "");
            rows.AddRange(visibleDetails);
        }
        return (offset, detailRows);
    }

    internal static int VisibleStart(int selection, int total, int visible) =>
        Math.Clamp(selection - visible + 1, 0, Math.Max(0, total - visible));

    // Measure plain text, then style each visible row independently, including after scrolling.
    internal static IEnumerable<string> Wrap(IEnumerable<string> lines, int width)
    {
        foreach (string line in lines)
        {
            bool italic = line.StartsWith(Italic, StringComparison.Ordinal) && line.EndsWith(Reset, StringComparison.Ordinal);
            string current = Clean(italic ? line[Italic.Length..^Reset.Length] : line);
            while (current.Length > width)
            {
                int space = current.LastIndexOf(' ', width);
                int end = space > 0 && !string.IsNullOrWhiteSpace(current[..space]) ? space : width;
                yield return Stylize(current[..end].TrimEnd(), italic ? Italic : "");
                current = current[end..].TrimStart();
            }
            yield return Stylize(current, italic ? Italic : "");
        }
    }

    internal static string Clean(string text) => new(text.Where(c => !char.IsControl(c)).ToArray());
    private static string Clip(string line, int width) => line.Length <= width ? line : line[..(width - 1)] + "…";

    internal void Paint()
    {
        var buffer = new StringBuilder("\u001b[H\u001b[2J");
        for (int i = 0; i < Math.Min(height, rows.Count); i++)
        {
            buffer.Append(rows[i]).Append("\u001b[K");
            if (i + 1 < height) buffer.Append("\r\n");
        }
        Console.Write(buffer);
    }
}
