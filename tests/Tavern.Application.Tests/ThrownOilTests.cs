using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Tavern.Core.Expeditions;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class ThrownOilTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("oil-fight-");
    private const string Choice = "DungeonFight:oil";

    [Theory]
    [InlineData(31, 0, 4, "scorched")]
    [InlineData(4, 0, 0, "wide")]
    [InlineData(36, 2, 0, "armour")]
    public async Task BurningFlaskReplacesAnAttackAndIsSpentEvenOnFailure(int seed, int armour, int damage, string outcome)
    {
        var game = await Fight(seed, "torch", 1, armour);
        var decision = Assert.Single(game.GetDeveloperDecisions(3), d => d.Context == Choice).Selection;
        Assert.Equal("ThrowOil", decision.Action);
        Assert.True(decision.IsValidReplay());
        var fight = Assert.Single(game.GetDeveloperDungeonDelve(3)!.Fights);
        Assert.Equal(damage, fight.RangedDamage);
        if (damage > 0) Assert.Equal(0, fight.EnemyAttacks);
        else Assert.True(fight.EnemyAttacks > 0);
        var report = Assert.Single(Assert.Single(game.GetView().Library).Reports);
        var release = Assert.Single(report.Log, o => o.Subject == "lamp-oil");
        Assert.Equal("DungeonReport", release.Action);
        Assert.Equal("fighter", release.Actor);
        Assert.Equal(damage, release.Value);
        Assert.Contains(outcome, release.DungeonText);
        Assert.DoesNotContain("lamp-oil", report.Returned.SelectMany(m => m.Supplies));
        Assert.DoesNotContain(game.GetView().Stock, item => item.SupplyId == "lamp-oil");
    }

    [Theory]
    [InlineData(2, 1)]
    [InlineData(3, 2)]
    [InlineData(4, 2)]
    public async Task LastRefillIsDiscouragedAndMoreFlasksDoNotAddVotes(int packed, int weight)
    {
        var game = await Fight(15, "lantern", packed);
        var decision = Assert.Single(game.GetDeveloperDecisions(3), d => d.Context == Choice).Selection;
        Assert.Equal("Save", decision.Action);
        Assert.Equal(weight, Assert.Single(decision.EligibleActions, a => a.Id == "ThrowOil").AdjustedWeight);
        var report = Assert.Single(Assert.Single(game.GetView().Library).Reports);
        var lit = Assert.Single(report.Log, o => o.Action == "LitLantern");
        var returned = report.Returned.SelectMany(m => m.Supplies).ToArray();
        Assert.DoesNotContain(lit.Subject, returned);
        Assert.Equal(packed - 1, returned.Count(id => PlaytestEconomy.SupplyKind(id) == "lamp-oil"));
    }

    [Theory]
    [InlineData(31, "lantern")] // the only flask was poured
    [InlineData(31, null)] // no flame
    [InlineData(2161, "torch")] // ambushed
    public async Task NoOpeningOrMissingKitSkipsTheVote(int seed, string? light)
    {
        var game = await Fight(seed, light, 1);
        Assert.Single(game.GetDeveloperDungeonDelve(3)!.Fights);
        Assert.DoesNotContain(game.GetDeveloperDecisions(3), d => d.Context == Choice);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(6, false)]
    public async Task RefillNeededForLoadedReturnIsNotOffered(int delay, bool eligible)
    {
        var game = await Fight(15, "lantern", 2, delay: delay);
        var visit = game.GetDeveloperDungeonDelve(3)!;
        Assert.Single(visit.Fights);
        Assert.Equal(eligible, game.GetDeveloperDecisions(3).Any(d => d.Context == Choice));
        if (!eligible) Assert.Contains(visit.Turns, t => t.Action == "approach-den" && t.LightRemaining is > 0 and < 8);
    }

    // Isolate a single ordinary missile target. Only the fighter
    // can act, so any opening ranged damage must have come from burning oil.
    private async Task<GameSession> Fight(int seed, string? light, int count, int armour = 0, int? delay = null)
    {
        var pack = Path.Combine(directory.FullName, "pointcrawl.json");
        var save = Path.Combine(directory.FullName, "save.json");
        var site = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "pointcrawl-shallow.json")))!;
        site["opponents"] = JsonNode.Parse($$"""
            [{"id":"ktt-fox","name":"the fox","hit_dice":1,"stamina":0,"wounds":4,
              "defence":0,"armour":{{armour}},"damage_die":4,"morale":2,"opening_feet":20}]
            """);
        site["triggers"]!.AsArray().Add(JsonNode.Parse("""
            {"id":"fox-contact","location":"ktt-mouth","activation":"entry","requires_light":false,
             "stage":"fox-stage","cue":{"id":"fox-cue","text":"The fox guarded the den."}}
            """));
        site["stages"]!.AsArray().Add(JsonNode.Parse("""
            {"id":"fox-stage","options":[{"id":"approach-den","weight":1,"turns":0,
             "check":{"kind":"combat","subject":"ktt-fox","noisy":false},
             "result":{"effects":[{"kind":"withdraw","id":"home"}]},
             "failure":{"effects":[{"kind":"withdraw","id":"home"}]}}]}
            """));
        if (delay != null)
        {
            site["edges"]![0]!["feet"] = 900;
            site["triggers"]!.AsArray().Last()!["location"] = "ktt-dare-stair";
            site["stages"]!.AsArray().Last()!["options"]![0]!["turns"] = delay.Value;
        }
        File.WriteAllText(pack, site.ToJsonString());
        var game = GameSession.NewWithContent(pack, seed: (ulong)seed);
        await Commit(new GatherRumours(0));
        await Commit(new StartRecruitment(1));
        await Commit(new Offer(1, "fighter", OfferTerms.Improved));
        await Commit(new FinishRecruitment(1));
        await Commit(new StartExpeditionPreparation(2));
        var party = new PartyDraft(["fighter"], light == null ? [] : [light])
            { SupplyQuantities = [new("lamp-oil", count)] };
        await Commit(new Dispatch(2, party, "keep-them-at-table", ExpeditionOrder.Explore));
        for (int tick = 3; tick < 6; tick++) await Commit(new Pass(tick));
        await game.SaveCopyAsync(save);
        return GameSession.Load(save);

        async Task Commit(TownCommand command)
        {
            var result = await game.CommitAsync(command);
            Assert.True(result.Committed, result.Error);
        }
    }

    public void Dispose() => directory.Delete(true);
}
