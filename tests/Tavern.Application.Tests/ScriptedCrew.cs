using System.IO;
using System.Text.Json.Nodes;
using Tavern.Core.Town;

namespace Tavern.Application.Tests;

// Keep a scenario's route and combat dice independent of the growing personality pool.
internal static class ScriptedCrew
{
    // Keep the original direction draws for seeded Beneath travel and combat replays.
    internal static GameSession BeforeCastle(string path, ulong seed, bool bundled = true)
    {
        if (bundled) GameSession.NewBundledCampaign(path, seed);
        else GameSession.NewCampaign(Path.Combine(System.AppContext.BaseDirectory, "content"), path, seed);
        var root = JsonNode.Parse(File.ReadAllText(path))!;
        root["save_version"] = 30;
        root["rules_version"] = "beneath-sterzing-1";
        root["content_version"] = "beneath-sterzing-1";
        root["state"]!.AsObject().Remove("reifenstein");
        File.WriteAllText(path, root.ToJsonString());
        return GameSession.Load(path);
    }

    // Four improved offers plus supplies exceed the ordinary campaign purse.
    internal static GameSession FundedCampaign(string? savePath = null, ulong seed = 4) =>
        GameSession.NewCampaign(Path.Combine(System.AppContext.BaseDirectory, "content"), savePath, seed, fundedMarket: true);

    internal static GameSession WithQuirks(string path, params (string Id, Personality Quirk)[] crew)
    {
        var root = JsonNode.Parse(File.ReadAllText(path))!;
        var traits = root["state"]!["personalities"]!;
        foreach (var (id, quirk) in crew) traits[id] = (int)quirk;
        File.WriteAllText(path, root.ToJsonString());
        return GameSession.Load(path);
    }

    // These trips take place outside the morning watch. Only the supplied exceptions vote.
    internal static GameSession LaterWatch(string path, Personality second = Personality.DawnChaser,
        Personality fourth = Personality.DawnChaser) =>
        WithQuirks(path, ("recruit-1", Personality.DawnChaser), ("recruit-2", second),
            ("recruit-3", Personality.DawnChaser), ("recruit-4", fourth));
}
