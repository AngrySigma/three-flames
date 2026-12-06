using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace Tavern.Core.Simulation;

public sealed record TaggedSource(string Id, ImmutableArray<string> Tags);

// Build from the active sources at the decision boundary. Multiple requests can
// inspect the same character or tool without consuming it.
public sealed class ActionTags(ImmutableArray<TaggedSource> sources)
{
    // All tags in this query must belong to the same source.
    public TagMatches With(string tag, params string[] otherTags) =>
        new(sources.Where(s => s.Tags.Contains(tag) && otherTags.All(t => s.Tags.Contains(t))).Select(s => s.Id));
}

public sealed class TagMatches
{
    public ImmutableArray<string> Sources { get; }
    internal TagMatches(IEnumerable<string> ids) =>
        Sources = ids.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToImmutableArray();

    // Different sources can satisfy the two sides. Keep the evidence for all
    // successful alternatives, including when both branches of an OR match.
    public TagMatches And(TagMatches other) =>
        Sources.IsEmpty || other.Sources.IsEmpty ? new([]) : Or(other);

    public TagMatches Or(TagMatches other) => new(Sources.Concat(other.Sources));

    public ImmutableArray<ActionContribution> Each(string request, int weight) =>
        Sources.Select(id => new ActionContribution(id, weight) { Match = new(request, [id]) }).ToImmutableArray();

    // The request owns this ticket. Individual credit within a combined match is open.
    public ImmutableArray<ActionContribution> Once(string request, int weight) =>
        Sources.IsEmpty ? [] : [new(request, weight) { Match = new(request, Sources) }];
}
