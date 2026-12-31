using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Tavern.Core.Simulation;

namespace Tavern.Core.Town;

// Persisted bits. Append new values without reassigning existing ones.
[Flags]
public enum Personality
{
    None = 0, Curious = 1, Loyal = 2, Greedy = 4, Timid = 8, Resolute = 16,
    Zoophobia = 1 << 5, NightOwl = 1 << 6, Photomania = 1 << 7, AfraidOfTheDark = 1 << 8,
    DawnChaser = 1 << 9, AnimalFriend = 1 << 10, GraveDread = 1 << 11, Strongarm = 1 << 12,
    LightTouch = 1 << 13, Rummager = 1 << 14, LightPacker = 1 << 15, Peacemaker = 1 << 16,
    Pugnacious = 1 << 17, Generous = 1 << 18, Gregarious = 1 << 19, Taciturn = 1 << 20,
    Superstitious = 1 << 21, SureFooted = 1 << 22, Vertigo = 1 << 23, Hasty = 1 << 24,
    Thrifty = 1 << 25, Methodical = 1 << 26, ShieldHugger = 1 << 27
}

public static class PersonalChoices
{
    private static readonly Personality[] Traits = Enum.GetValues<Personality>().Where(t => t != Personality.None).ToArray();
    private static readonly Personality Known = Traits.Aggregate((a, b) => a | b);
    public static bool Valid(Personality traits) =>
        (traits & ~Known) == 0 && BitOperations.PopCount((uint)traits) <= 4;

    private sealed record Preference(Personality Trait, string[] Actions, string[]? Contexts, bool? Lit, Watch? Watch);
    private static readonly ILookup<string, Preference> ByAction = ReadPreferences();

    private static ILookup<string, Preference> ReadPreferences()
    {
        using var stream = typeof(PersonalChoices).Assembly.GetManifestResourceStream("quirks.json")
            ?? throw new InvalidOperationException("Missing quirk definitions.");
        var rules = JsonSerializer.Deserialize<Preference[]>(stream, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
        });
        if (rules == null || !rules.Select(r => r.Trait).Order().SequenceEqual(Traits) ||
            rules.Any(r => r.Actions is not { Length: > 0 } || r.Actions.Any(string.IsNullOrWhiteSpace) ||
                r.Actions.Distinct().Count() != r.Actions.Length || r.Contexts is { Length: 0 }))
            throw new InvalidOperationException("Each quirk needs one rule and distinct action names.");
        return rules.OrderBy(r => r.Trait).SelectMany(r => r.Actions.Select(action => (action, r)))
            .ToLookup(pair => pair.action, pair => pair.r, StringComparer.Ordinal);
    }

    // Stable across loads, progression and renaming. Never consume a campaign die.
    public static Personality For(TownState town, string id)
    {
        if (town.Personalities.TryGetValue(id, out var saved) && saved != Personality.None) return saved;
        ulong seed = town.CampaignSeed ^ 0x484142495453UL;
        foreach (char c in id) seed = unchecked((seed ^ c) * 1099511628211UL);
        var dice = new Dice(seed);
        return Traits[dice.Roll(Traits.Length) - 1];
    }

    public static ImmutableSortedDictionary<string, Personality> Assign(TownState town, IEnumerable<string> ids)
    {
        var result = town.Personalities.WithComparers(StringComparer.Ordinal).ToBuilder();
        foreach (var id in ids) result[id] = For(town, id);
        return result.ToImmutable();
    }

    // Match verbs without losing the identity of the object or spell in the decision trace.
    private static string ActionKey(string id, string? context)
    {
        if (context == "ExpeditionSpell") return id == "Save" ? "Save" : "Cast";
        if (id.StartsWith("furnishing:", StringComparison.Ordinal)) return id[(id.LastIndexOf(':') + 1)..];
        int split = id.IndexOf(':');
        return split > 0 && id[..split] is "take" or "journal" or "identify" ? id[..split] : id;
    }

    public static ImmutableArray<WeightedAction> Weigh(ImmutableArray<WeightedAction> choices,
        IEnumerable<string> participants, TownState town, string? context = null, bool? lit = null,
        Func<string, IEnumerable<string>>? additionalActions = null)
    {
        if (choices.Count(a => a.AdjustedWeight > 0) < 2) return choices;
        var people = participants.Distinct().Select(id => (Id: id, Tags: For(town, id))).ToArray();
        if (people.Length == 0) return choices;
        var watch = new TownClock(town.Tick).Watch;
        return [.. choices.Select(Influence)];

        WeightedAction Influence(WeightedAction choice)
        {
            if (choice.AdjustedWeight == 0) return choice;
            var rules = ByAction[ActionKey(choice.Id, context)];
            if (additionalActions != null)
                rules = rules.Concat(additionalActions(choice.Id).SelectMany(key => ByAction[key])).Distinct();
            foreach (var rule in rules)
            {
                if (rule.Watch.HasValue && rule.Watch != watch || rule.Lit.HasValue && rule.Lit != lit ||
                    rule.Contexts != null && !rule.Contexts.Contains(context)) continue;
                foreach (var person in people)
                    if ((person.Tags & rule.Trait) != 0)
                        choice = choice with { Contributions = choice.Contributions.Add(new($"Trait:{person.Id}:{rule.Trait}", 1)) };
            }
            return choice;
        }
    }
}
