using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using Tavern.Core.Content;
using Tavern.Core.Town;

namespace Tavern.Application;

internal static class InnOpening
{
    // Trial dates. The titles of the calls are short labels for the keeper's history.
    private sealed record Scene(int EarliestTick, string Suffix, string Title, string Text)
    {
        public KeeperEvent At(int tick) => KeeperInbox.Entry(tick, "inn:" + Suffix, Title, Text, true);
    }

    private sealed record Notice(string Title, string[] Lines);
    private sealed record Exchange(string Speech, string Reply);
    private sealed record Visit(string Title, Exchange[] Exchanges, string Closing);

    private static readonly Scene[] Scenes = LoadScenes();

    private static Scene[] LoadScenes()
    {
        (int Tick, string Id)[] order =
            [(0, "inheritance"), (5, "raber"), (13, "paracelsus"), (18, "play-one"), (34, "play-two")];
        const string directory = "dialogue/opening";
        var assembly = typeof(InnOpening).Assembly;
        var extra = GameData.Files(directory, assembly).Except(order.Select(s => $"{directory}/{s.Id}.json")).FirstOrDefault();
        if (extra != null) throw new InvalidDataException($"Unscheduled scene in content/{extra}.");

        return order.Select(scene =>
        {
            var path = $"{directory}/{scene.Id}.json";
            if (scene.Id == "raber")
            {
                var visit = GameData.Read<Visit>(path, assembly);
                if (!ValidLine(visit.Title) || !ValidLine(visit.Closing) || visit.Exchanges is not { Length: > 0 } ||
                    visit.Exchanges.Any(e => e == null || !ValidLine(e.Speech) || !ValidLine(e.Reply)))
                    throw new InvalidDataException($"content/{path} needs a title, speech/reply pairs and a closing line.");
                // Save a complete transcript so later edits cannot rewrite a delivered visit.
                var lines = visit.Exchanges.SelectMany(e => new[] { $"{visit.Title} — {e.Speech}", $"Elsbeth — {e.Reply}" })
                    .Append($"{visit.Title} — {visit.Closing}");
                return new Scene(scene.Tick, scene.Id, visit.Title, string.Join('\n', lines));
            }

            var notice = GameData.Read<Notice>(path, assembly);
            if (!ValidLine(notice.Title) || notice.Lines is not { Length: > 0 } ||
                !ValidLine(notice.Lines[0]) || !ValidLine(notice.Lines[^1]) ||
                notice.Lines.Any(line => line != "" && !ValidLine(line)))
                throw new InvalidDataException($"content/{path} needs a title and lines, with blank lines only between paragraphs.");
            return new Scene(scene.Tick, scene.Id, notice.Title, string.Join('\n', notice.Lines));
        }).ToArray();
    }

    private static bool ValidLine(string line) =>
        !string.IsNullOrWhiteSpace(line) && line == line.Trim() && line.IndexOfAny(['\r', '\n']) < 0;

    public static KeeperEvent Welcome => Scenes[0].At(0);

    public static bool IsScene(KeeperEvent entry) => entry.Id.StartsWith($"{entry.Tick}:inn:", StringComparison.Ordinal);

    public static bool Complete(KeeperEvent scene) =>
        !scene.AwaitingAcknowledgement && scene.Id.EndsWith(":inn:" + Scenes[^1].Suffix, StringComparison.Ordinal);

    // The last delivered scene is the cursor. Legacy games and the world news
    // preview have no welcome, so neither loading nor advancing can opt them in.
    public static void Schedule(ImmutableArray<KeeperEvent>.Builder events, int tick)
    {
        var last = events.LastOrDefault(IsScene);
        if (last == null || last.AwaitingAcknowledgement) return;
        int previous = Array.FindIndex(Scenes, scene => last.Id.EndsWith(":" + scene.Suffix, StringComparison.Ordinal));
        if (previous >= 0 && previous + 1 < Scenes.Length && tick >= Scenes[previous + 1].EarliestTick)
            events.Add(Scenes[previous + 1].At(tick));
    }
}
