using System.Text.Json.Nodes;
using Tavern.Application.Tests;

// Replay the same pre-depth, pre-castle campaigns as MegadungeonTests.LegacyTown.
// Keep the original routes reproducible without changing current campaign generation.
foreach (var (name, seed) in new[] { ("adit", 47UL), ("reed", 10UL) })
{
    string path = Path.Combine(args.Single(), name + ".json");
    if (File.Exists(path)) throw new IOException($"Expected a fresh fixture path at {path}.");
    ScriptedCrew.BeforeCastle(path, seed);
    var doc = JsonNode.Parse(File.ReadAllText(path))!;
    // Two packs of nine watches of light and eight rations. Preserve the
    // original fixture's dates, carrying load and recruitment rolls.
    var supplies = doc["state"]!["purchased_supplies"]!.AsArray();
    foreach (var (kind, count) in new[] { ("torch", 18), ("rations", 16) })
        for (int n = 1; n <= count; n++) supplies.Add(n == 1 ? kind : $"{kind}@{n}");
    var site = doc["state"]!["beneath"]!;
    int[] rates = [4, 8, 8, 24, 19, 30, 40];
    int i = 0;
    foreach (var room in site["rooms"]!.AsArray())
    {
        foreach (string key in new[] { "sections", "surface", "depth" }) room!.AsObject().Remove(key);
        room!["find_rate"] = rates[i++];
    }
    int[] prizes = [72, 145, 95, 840, 235, 460, 560, 3200];
    i = 0;
    foreach (var pickup in site["pickups"]!.AsArray()) pickup!["silver"] = prizes[i++];
    site["opponents"] = new JsonArray();
    site["triggers"]!.AsArray().Single(t => (string)t!["id"]! == "blue-eye")!["requires"]!["set"] = new JsonArray();
    File.WriteAllText(path, doc.ToJsonString());
}
