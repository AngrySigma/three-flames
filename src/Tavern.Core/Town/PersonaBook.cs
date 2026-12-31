using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json.Serialization;

namespace Tavern.Core.Town;

public sealed record PersonaLine(string Speaker, string Text);
public sealed record PersonaChoice(string Text, ImmutableArray<PersonaLine> Lines);

public sealed record PersonaDialogue(string Id, string Status, string Type, string Trigger, ImmutableArray<PersonaLine> Lines)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<PersonaChoice> Choices { get; init; }

    internal IEnumerable<string> Members => Lines.Select(l => l.Speaker)
        .Where(id => id is not ("keeper" or "narrator")).Distinct().Order(StringComparer.Ordinal);

    public bool Accepts(string? reply) => Choices.IsDefault ? reply == null : Choices.Any(c => c.Text == reply);

    public IEnumerable<PersonaLine> Heard(string? reply)
    {
        if (reply == null) return Lines;
        var choice = Choices.Single(c => c.Text == reply);
        return Lines.Append(new PersonaLine("keeper", choice.Text)).Concat(choice.Lines);
    }

    private static bool Slug(string id) => !string.IsNullOrEmpty(id) && id.Split('-').All(part =>
        part.Length > 0 && part.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9'));

    internal bool Valid(int version)
    {
        if (!Slug(Id) || Status is not ("approved" or "unfinished") || Lines.IsDefaultOrEmpty ||
            Lines.Any(l => l == null || string.IsNullOrWhiteSpace(l.Text) ||
                l.Speaker != "keeper" && !(version == 2 && l.Speaker == "narrator") &&
                Introductions.Find(l.Speaker) == null)) return false;
        var speakers = Lines.Select(l => l.Speaker).Where(id => id != "narrator").ToHashSet();
        if (speakers.Count != 2 || (Type == "pair") == speakers.Contains("keeper")) return false;
        if (!Choices.IsDefault && (version != 2 || Type == "pair" || Choices.Length < 2 ||
            Choices.Any(c => c == null || string.IsNullOrWhiteSpace(c.Text) || c.Lines.IsDefaultOrEmpty ||
                c.Lines.Any(l => l == null || string.IsNullOrWhiteSpace(l.Text) ||
                    l.Speaker != "narrator" && !speakers.Contains(l.Speaker))) ||
            Choices.DistinctBy(c => c.Text.Trim()).Count() != Choices.Length)) return false;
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
    public bool Valid() => Version is 1 or 2 && !Dialogues.IsDefaultOrEmpty &&
        Dialogues.All(d => d != null && d.Valid(Version)) &&
        Dialogues.DistinctBy(d => d.Id).Count() == Dialogues.Length &&
        Dialogues.Where(d => d.Type == "pair").GroupBy(d => string.Join("/", d.Members)).All(g => g.Count() == 1);
}
