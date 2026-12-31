using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json.Serialization;

namespace Tavern.Core.Town;

public sealed record PersonaLine(string Speaker, string Text);

public sealed record PersonaDialogue(string Id, string Status, string Type, string Trigger, ImmutableArray<PersonaLine> Lines)
{
    [JsonIgnore] public IEnumerable<string> Members => Lines.Select(l => l.Speaker)
        .Where(id => id != "keeper").Distinct().Order(StringComparer.Ordinal);

    private static bool Slug(string id) => !string.IsNullOrEmpty(id) && id.Split('-').All(part =>
        part.Length > 0 && part.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9'));

    internal bool Valid()
    {
        if (!Slug(Id) || Status is not ("approved" or "unfinished") || Lines.IsDefaultOrEmpty ||
            Lines.Any(l => l == null || string.IsNullOrWhiteSpace(l.Text) ||
                l.Speaker != "keeper" && Introductions.Find(l.Speaker) == null) ||
            Lines.Select(l => l.Speaker).Distinct().Count() != 2 ||
            (Type == "pair") != (Members.Count() == 2)) return false;
        return Type switch
        {
            "minor" => Trigger == "any",
            "situational" => Trigger is "morning" or "afternoon" or "evening" or "night",
            "plot" => Trigger is "level-1" or "level-2" or "level-3" or "level-4" or "level-5",
            "pair" => Trigger is "friendship" or "rivalry",
            _ => false
        };
    }
}

public sealed record PersonaBook(int Version, ImmutableArray<PersonaDialogue> Dialogues)
{
    public bool Valid() => Version == 1 && !Dialogues.IsDefaultOrEmpty &&
        Dialogues.All(d => d != null && d.Valid()) &&
        Dialogues.DistinctBy(d => d.Id).Count() == Dialogues.Length &&
        Dialogues.Where(d => d.Type == "pair").GroupBy(d => string.Join("/", d.Members)).All(g => g.Count() == 1);
}
