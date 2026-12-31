using System.Text.Json;
using System.Text.Json.Serialization;
using Tavern.Core.Expeditions;

var options = new JsonSerializerOptions
{
    PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
};
var site = JsonSerializer.Deserialize<DungeonSite>(File.ReadAllText(args.Single()), options)!;
if (!site.IsValid()) throw new InvalidDataException("Invalid castle pack");
var first = site.Edges[0];
if ((site with { Edges = site.Edges.SetItem(0, first with { To = "missing" }) }).IsValid())
    throw new InvalidDataException("Accepted unknown endpoint");
if ((site with { Edges = site.Edges.SetItem(0, first with { Freight = "unsupported" }) }).IsValid())
    throw new InvalidDataException("Accepted unknown freight rule");
var saved = JsonSerializer.Deserialize<DungeonSite>(JsonSerializer.Serialize(site, options), options)!;
if (!saved.IsValid() || !site.Pickups.SequenceEqual(saved.Pickups) || !site.Edges.SequenceEqual(saved.Edges))
    throw new InvalidDataException("Site failed round trip");
Console.WriteLine($"{site.Id} valid, {site.Stages.Length} stages, {site.Pickups.Sum(p => p.Silver)} fixed silver. Negative controls passed.");

var gear = site.Pickups.Where(p => p.Kind == "equipment").ToArray();
if (!gear.All(site.IsTaskItem) || gear.Any(p => p.Silver != 0) ||
    site.Pickups.Count(p => p.Silver > 0) != 39 || site.Pickups.Sum(p => p.Silver) != 20000)
    throw new InvalidDataException("Task objects or treasure ledger diverged");
var permits = new Dictionary<string, string>
{
    ["rf-08-49"] = "rf-leaf-down",
    ["rf-30-34"] = "rf-deck-repaired",
    ["rf-24-58"] = "rf-lift-repaired",
    ["rf-46-47"] = "rf-pump-primed"
};
var empty = new HashSet<string>();
var ready = permits.Values.ToHashSet();
foreach (var edge in site.Edges)
{
    if (permits.TryGetValue(edge.Id, out var setup))
    {
        if (!edge.AllowsFreight(ready) || edge.AllowsFreight(ready.Except([setup]).ToHashSet()))
            throw new InvalidDataException($"Freight setup {setup}");
    }
    else if (edge.AllowsFreight(empty) != (edge.Freight == "free") ||
             edge.AllowsFreight(ready) != (edge.Freight == "free"))
        throw new InvalidDataException($"Unexpected freight exception {edge.Id}");
}
Console.WriteLine($"Checked {site.Edges.Length} freight rules and {gear.Length} task objects.");
