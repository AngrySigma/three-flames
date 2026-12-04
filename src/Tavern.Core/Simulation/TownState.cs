using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Tavern.Core.Town;

namespace Tavern.Core.Simulation;

public sealed record TownState(
    [property: JsonRequired] int Tick,
    [property: JsonRequired] ulong CampaignSeed,
    [property: JsonRequired] ulong TownRandom,
    [property: JsonRequired] ImmutableSortedDictionary<string, Negotiation> Negotiations)
{
    public static TownState New(ulong seed) => new(0, seed, seed,
        ImmutableSortedDictionary.Create<string, Negotiation>(System.StringComparer.Ordinal));

    public bool IsHired(string id) => Negotiations.TryGetValue(id, out var offer) && offer.Hired;
}
