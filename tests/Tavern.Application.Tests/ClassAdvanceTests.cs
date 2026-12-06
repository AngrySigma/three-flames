using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Tavern.Application;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class ClassAdvanceTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("class-advances-");
    private string Save => Path.Combine(directory.FullName, "game.json");
    public void Dispose() => directory.Delete(true);

    private async Task<GameSession> Recruit(string id)
    {
        var game = GameSession.New(Save, seed: 1555);
        var opening = (await game.CommitAsync(new StartRecruitment(0))).View;
        var applicant = opening.Applicants.Single(a => a.Person.Id == id).Person;
        game = GameSession.Load(Save);
        var offer = await game.CommitAsync(new Offer(0, id, OfferTerms.Improved));
        Assert.Equal(TownOutcome.Hired, offer.Outcome);
        Assert.Equal(applicant.SkillIncreases.ToArray(), Assert.Single(offer.View.Roster).Person.SkillIncreases.ToArray());
        await game.CommitAsync(new FinishRecruitment(0));
        return game;
    }

    // Dispatch normally, then supply a controlled final travel watch, haul, and
    // expedition RNG. Settlement still runs through the public Pass boundary.
    private async Task<GameSession> Homeward(GameSession game, string id, int haul, ulong random, Condition? injury = null)
    {
        int tick = game.GetView().Time.Tick;
        var dispatched = await game.CommitAsync(new Dispatch(tick, new PartyDraft([id], [])));
        Assert.Equal(TownOutcome.Dispatched, dispatched.Outcome);
        var json = JsonNode.Parse(File.ReadAllText(Save))!;
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
        var state = json["state"]!.Deserialize<TownState>(options)!;
        var trip = state.Expeditions.Last();
        var group = trip.Main!;
        var member = group.Members.Single();
        group = group with { Activity = Activity.HomewardRoad, WatchesLeft = 1,
            Members = [member with { Health = injury ?? member.Health, Loot = [new($"coins-{tick}", LootKind.Coins, haul)] }] };
        state = state with { Expeditions = state.Expeditions.SetItem(state.Expeditions.Length - 1,
            trip with { Main = group, RandomState = random }) };
        json["state"] = JsonSerializer.SerializeToNode(state, options);
        File.WriteAllText(Save, json.ToJsonString());
        return GameSession.Load(Save);
    }

    [Theory]
    [InlineData("fighter", 2000, 6, 7, 2, 4, 6)]
    [InlineData("specialist", 1500, 3, 6, 3, 5)]
    [InlineData("scholar", 2250, 2, 5, 4)]
    [InlineData("cleric", 1750, 3, 6, 3, 5)]
    public async Task InjuredAdventurerKeepsBothDeficitsThroughEachClassTable(
        string id, int levelTwoXp, int die, int baseWounds, params int[] woundLevels)
    {
        var game = await Recruit(id);
        var initial = Assert.Single(game.GetView().Roster).Condition!;
        Assert.Equal(baseWounds, initial.MaxWounds);
        Assert.InRange(initial.MaxStamina, 1, die);

        var health = new Condition(baseWounds - 2, baseWounds, 2, 7, true);
        int xp = 0;
        for (int level = 2; level <= 6; level++)
        {
            int threshold = levelTwoXp << (level - 2);
            game = await Homeward(game, id, threshold - xp, random: 5, injury: health);
            int tick = game.GetView().Time.Tick;
            var report = (await game.CommitAsync(new Pass(tick))).View.Library.Last().Reports.Single();
            var award = Assert.Single(report.Settlement.Awards);
            Assert.Equal((threshold, level), (award.ExperienceAfter, award.LevelAfter));
            var after = Assert.Single(report.Returned).Health;
            var dice = new Dice(5);
            int gain = dice.Roll(die);
            int wounds = woundLevels.Contains(level) ? 1 : 0;
            Assert.Equal((health.Stamina + gain, health.MaxStamina + gain), (after.Stamina, after.MaxStamina));
            Assert.Equal((health.Wounds + wounds, health.MaxWounds + wounds), (after.Wounds, after.MaxWounds));
            if (id == "fighter" && level == 2) Assert.Equal((5, 10, 6, 8), (after.Stamina, after.MaxStamina, after.Wounds, after.MaxWounds));
            game = GameSession.Load(Save);
            Assert.Equal(after, Assert.Single(game.GetView().Roster).Condition);
            xp = threshold;
            health = after;
        }
    }

    [Fact]
    public async Task VersionThreeReceiptsKeepTheirAwardsAndUpgradeOnCommit()
    {
        var game = await Homeward(await Recruit("fighter"), "fighter", 2000, random: 5);
        var arrival = await game.CommitAsync(new Pass(2));
        var json = JsonNode.Parse(File.ReadAllText(Save))!;
        json["save_version"] = 3;
        json["rules_version"] = "settlement-1";
        json["content_version"] = "quarry-fixtures-2";
        var award = json["state"]!["expeditions"]![0]!["entry"]!["reports"]![0]!["settlement"]!["awards"]![0]!.AsObject();
        award.Remove("skill_increases");
        File.WriteAllText(Save, json.ToJsonString());

        game = GameSession.Load(Save);
        Assert.Equal(JsonSerializer.Serialize(arrival.View), JsonSerializer.Serialize(game.GetView()));
        await game.CommitAsync(new Pass(3));
        Assert.Equal(4, JsonNode.Parse(File.ReadAllText(Save))!["save_version"]!.GetValue<int>());
    }

    [Fact]
    public async Task SpecialistWeightsCarryFromRecruitmentAndChangeAfterEachPoint()
    {
        var game = await Recruit("specialist");
        var initial = game.GetView().Roster.Single().Person.SkillIncreases;
        Assert.Equal(3, initial[SpecialistSkill.SneakAttack]);
        Assert.Equal(1, initial[SpecialistSkill.Stealth]);
        Assert.Equal(4, initial.Values.Sum());

        game = await Homeward(game, "specialist", 1499, random: 232);
        var first = await game.CommitAsync(new Pass(2));
        Assert.Equal(initial.ToArray(), first.View.Roster.Single().Person.SkillIncreases.ToArray());

        game = await Homeward(game, "specialist", 1, random: 232);
        string copy = Path.Combine(directory.FullName, "replay.json");
        await game.SaveCopyAsync(copy);
        var replay = GameSession.Load(copy);
        foreach (var branch in new[] { game, replay })
        {
            var arrival = await branch.CommitAsync(new Pass(4));
            var receipt = arrival.View.Library.Last().Reports.Single().Settlement.Awards.Single();
            // After the Stamina roll, 8 of 14 and 10 of 15 both select Stealth.
            // The first point extends its interval from [8,9] to [8,10].
            Assert.Equal((1500, 2), (receipt.ExperienceAfter, receipt.LevelAfter));
            Assert.Equal(initial.SetItem(SpecialistSkill.Stealth, 3).ToArray(), receipt.SkillIncreases.ToArray());
            Assert.Equal(receipt.SkillIncreases.ToArray(), branch.PreviewParty(new(["specialist"], [])).Party!
                .Formation.Single().Member.SkillIncreases.ToArray());
        }
        Assert.Equal(File.ReadAllBytes(Save), File.ReadAllBytes(copy));
        game = GameSession.Load(Save);
        Assert.Equal(3, game.GetView().Roster.Single().Person.SkillIncreases[SpecialistSkill.Stealth]);
        var next = (await game.CommitAsync(new StartRecruitment(5))).View.Applicants.Single(a => a.Person.Id == "specialist@2");
        Assert.Equal(4, next.Person.SkillIncreases.Values.Sum());
    }
}
