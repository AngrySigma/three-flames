using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Tavern.Core.Town;

namespace Tavern.Application;

public sealed record TalkTo(int ExpectedTick, string MemberId) : TownCommand(ExpectedTick);
public sealed record SpendWatchTogether(int ExpectedTick, string MemberId) : TownCommand(ExpectedTick);

public sealed record PersonaView(string MemberId, string Name, int Level, bool CanTalk,
    bool CanSpendWatch, string Benefit);
public sealed record PersonaLineView(string Speaker, string Name, string Text);
public sealed record PersonaSceneView(string Id, string Type, string Trigger, string Status, int Tick,
    string Effect, ImmutableArray<PersonaLineView> Lines);

internal static class PersonaContent
{
    internal const string Path = "dialogue/personas.json";

    public const string Benefit = "+1 to all d20 saving throws";

    public static ImmutableArray<PersonaSceneView> History(PersonaJournal? journal)
    {
        if (journal == null || journal.History.IsEmpty) return [];
        var scenes = journal.Book.Dialogues.ToDictionary(d => d.Id);
        return [.. journal.History.Select(receipt =>
        {
            var scene = scenes[receipt.Id];
            string effect = scene.Trigger switch
            {
                "friendship" => "Friendship · Together, +1 retreat weight when either is wounded or exhausted.",
                "rivalry" => "Rivalry · Together, +1 hold weight when both are fit.",
                "level-5" => "Relationship level 5 · " + Benefit,
                _ when scene.Type == "plot" => $"Relationship level {scene.Trigger[^1]}",
                _ => ""
            };
            return new PersonaSceneView(scene.Id, scene.Type, scene.Trigger, scene.Status, receipt.Tick, effect,
                [.. scene.Lines.Select(l => new PersonaLineView(l.Speaker,
                    l.Speaker == "keeper" ? "Elsbeth Leitner" : Introductions.Find(l.Speaker)!.Name, l.Text))]);
        })];
    }

    public static PersonaBook Read(Stream stream)
    {
        using (stream)
        try
        {
            using var document = JsonDocument.Parse(stream);
            if (!UniqueFields(document.RootElement))
                throw new InvalidDataException("Repeated field in persona dialogue.");
            var book = document.RootElement.Deserialize<PersonaBook>(new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
                UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
            });
            return book != null && book.Valid() ? book : throw new InvalidDataException("Invalid persona dialogue.");
        }
        catch (JsonException error)
        {
            throw new InvalidDataException("Invalid persona dialogue.", error);
        }
    }

    private static bool UniqueFields(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Array) return element.EnumerateArray().All(UniqueFields);
        if (element.ValueKind != JsonValueKind.Object) return true;
        var seen = new HashSet<string>();
        return element.EnumerateObject().All(p => seen.Add(p.Name) && UniqueFields(p.Value));
    }
}
