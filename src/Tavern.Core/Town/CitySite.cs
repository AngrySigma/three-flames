using System.Collections.Immutable;
using System.Linq;

namespace Tavern.Core.Town;

public sealed record CitySite(string Id, string Name, int WatchCost)
{
    public static ImmutableArray<CitySite> Sterzing { get; } =
    [
        new("tavern", "The Three Flames", 0),
        new("market", "Market", 1),
        new("doctor", "Doctor", 1),
        new("smithy", "Smithy", 1),
        new("armory", "Armory", 1),
        new(Rathaus.SiteId, "Rathaus", 1),
        new("builders-yard", "Builders’ yard", 1),
        new("book-dealer", "Book dealer", 1),
        new("graveyard", "Graveyard", 0)
    ];

    public static CitySite? Find(string? id) => Sterzing.FirstOrDefault(site => site.Id == id);
}
