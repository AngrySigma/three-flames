using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using Tavern.Core.Content;
using Tavern.Core.Expeditions;

namespace Tavern.Core.Town;

public sealed record CitySite(string Id, string Name, [property: JsonRequired] int WatchCost)
{
    private const string Path = "world/city-sites.json";
    public static ImmutableArray<CitySite> Sterzing { get; } = ReadSites(GameData.Read<ImmutableArray<CitySite>>(Path));

    public static CitySite? Find(string? id) => Sterzing.FirstOrDefault(site => site.Id == id);

    internal static ImmutableArray<CitySite> ReadSites(ImmutableArray<CitySite> sites)
    {
        foreach (var site in sites)
            if (site == null || !DungeonSite.ValidId(site.Id) || string.IsNullOrWhiteSpace(site.Name) ||
                site.WatchCost is not (0 or 1))
                throw new InvalidDataException($"{Path} '{site?.Id}' needs an ID, a name and a watch cost of 0 or 1.");
        if (sites.Select(site => site.Id).Distinct().Count() != sites.Length ||
            !sites.Any(site => site.Id == "tavern" && site.WatchCost == 0) ||
            !sites.Any(site => site.Id == Rathaus.SiteId && site.WatchCost == 1))
            throw new InvalidDataException($"{Path} requires distinct sites, a free tavern and a one-watch Rathaus.");
        return sites;
    }
}
