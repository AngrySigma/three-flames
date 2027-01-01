using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Tavern.Core.Expeditions;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class OilLightingTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("oil-lighting-");
    public void Dispose() => folder.Delete(true);

    [Theory]
    [InlineData(2, 0, 0, 0)]
    [InlineData(0, 1, 0, 0)]
    [InlineData(1, 0, 1, 6)]
    [InlineData(2, 1, 0, 24)]
    [InlineData(1, 1, 1, 25)]
    [InlineData(1, 2, 1, 25)]
    public async Task TwentyFifthTurnNeedsFreshFuelOrAnotherLight(int lamps, int oil, int torches, int lit)
    {
        // A fixed job at the threshold takes 21 active turns plus four rests.
        string pack = Path.Combine(folder.FullName, "pointcrawl.json");
        var site = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "pointcrawl-shallow.json")))!;
        site["triggers"]!.AsArray().Add(JsonNode.Parse("""
            {"id":"long-job","location":"ktt-mouth","activation":"entry","requires_light":false,
             "stage":"job-1","cue":{"id":"job-cue","text":"Work at the entrance."}}
            """));
        for (int step = 1; step <= 4; step++)
        {
            var result = step == 4 ? JsonNode.Parse("""{"effects":[{"kind":"withdraw","id":"home"}]}""")
                : new JsonObject { ["effects"] = new JsonArray(), ["next"] = $"job-{step + 1}" };
            site["stages"]!.AsArray().Add(new JsonObject
            {
                ["id"] = $"job-{step}",
                ["options"] = new JsonArray(new JsonObject
                {
                    ["id"] = $"work-{step}", ["weight"] = 1, ["turns"] = step == 4 ? 3 : 6, ["result"] = result
                })
            });
        }
        File.WriteAllText(pack, site.ToJsonString());
        string save = Path.Combine(folder.FullName, "town.json");
        var game = GameSession.NewWithContent(pack, save, seed: 4);
        await Commit(new GatherRumours(0));
        await Commit(new StartRecruitment(1));
        await Commit(new Offer(1, "fighter", OfferTerms.Improved));
        await Commit(new FinishRecruitment(1));
        await Commit(new StartExpeditionPreparation(2));
        SupplyQuantity[] kit = [new("lantern", lamps), new("lamp-oil", oil), new("torch", torches)];
        var party = new PartyDraft(["fighter"], []) { SupplyQuantities = [.. kit.Where(i => i.Quantity > 0)] };
        await Commit(new Dispatch(2, party, "keep-them-at-table", ExpeditionOrder.Explore));
        for (int i = 3; i < 6; i++) await Commit(new Pass(i));
        game = GameSession.Load(save);
        var turns = game.GetDeveloperDungeonDelve(3)!.Turns;
        Assert.Equal(25, turns.Length);
        Assert.All(turns.Take(lit), turn => Assert.NotNull(turn.LightSource));
        Assert.All(turns.Skip(lit), turn => Assert.Null(turn.LightSource));
        var report = Assert.Single(game.GetView().Library.Single().Reports);
        var spent = report.Log.Where(o => o.Action is "LitLantern" or "RefuelLantern").ToArray();
        Assert.Equal(lamps == 0 ? 0 : oil, spent.Length);
        if (oil == 2)
        {
            Assert.Equal(new[] { "LitLantern", "RefuelLantern" }, spent.Select(o => o.Action));
            Assert.Equal(2, spent.Select(o => o.Subject).Distinct().Count());
            Assert.Equal(23, turns[^1].LightRemaining);
        }
        var returned = report.Returned.SelectMany(m => m.Supplies).Select(PlaytestEconomy.SupplyKind).ToArray();
        Assert.Equal(lamps, returned.Count(id => id == "lantern"));
        Assert.Equal(oil - spent.Length, returned.Count(id => id == "lamp-oil"));
        Assert.Equal(oil == 2 ? torches : 0, returned.Count(id => id == "torch"));

        async Task Commit(TownCommand command)
        {
            var result = await game.CommitAsync(command);
            Assert.True(result.Committed, result.Error);
        }
    }
}
