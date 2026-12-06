using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Tavern.Application;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class HolyWaterTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("holy-water-");
    private string Save => Path.Combine(directory.FullName, "town.json");
    public void Dispose() => directory.Delete(true);

    private async Task<GameSession> HireCleric(HolyWaterConditions? conditions = null)
    {
        var session = GameSession.New(Save, holyWater: conditions, quarryContact: new(GoblinWeapons.Melee));
        await session.CommitAsync(new StartRecruitment(0));
        Assert.Equal(TownOutcome.Hired, (await session.CommitAsync(new Offer(0, "cleric", OfferTerms.Improved))).Outcome);
        await session.CommitAsync(new FinishRecruitment(0));
        return session;
    }

    private static async Task<TavernView> PassTo(GameSession session, int tick)
    {
        for (int i = session.GetView().Time.Tick; i < tick; i++)
            Assert.True((await session.CommitAsync(new Pass(i))).Committed);
        return session.GetView();
    }

    private static HolyWaterRitual Ritual(TavernView view) => Assert.IsType<HolyWaterRitual>(view.Roster.Single().HolyWater);

    [Fact]
    public async Task NineBasinCastingsThenOneVialCastingSurviveReloadAndPacking()
    {
        var game = await HireCleric();
        for (int casting = 1; casting <= 9; casting++)
        {
            int tick = casting * 4;
            Assert.Equal(casting - 1, Ritual(await PassTo(game, tick - 1)).BasinCastings);
            var view = await PassTo(game, tick);
            Assert.Equal(casting, Ritual(view).BasinCastings);
            Assert.Equal(tick, Ritual(view).LastBasinTick);
            Assert.Null(Ritual(view).VialBlessedTick);
            Assert.DoesNotContain(HolyWaterRitual.FinishedVial, view.Stock);
        }
        string copy = Path.Combine(directory.FullName, "day-nine.json");
        await game.SaveCopyAsync(copy);
        var replay = GameSession.Load(copy);
        foreach (var branch in new[] { game, replay })
        {
            await PassTo(branch, 39);
            var draft = new PartyDraft(["cleric"], ["holy-water"]);
            Assert.Null(branch.PreviewParty(draft).Party);
            var result = await branch.CommitAsync(new Dispatch(39, draft));
            Assert.False(result.Committed);
            var finished = await PassTo(branch, 40);
            Assert.Equal(40, Ritual(finished).VialBlessedTick);
            Assert.Single(finished.Stock.Where(i => i == HolyWaterRitual.FinishedVial));
            Assert.Equal(0L, finished.TreasurySilver);
            Assert.Equal(0L, finished.Roster.Single().PersonalSilver);
            Assert.False((await branch.CommitAsync(new Pass(39))).Committed);
            Assert.Equal(TownOutcome.Dispatched, (await branch.CommitAsync(new Dispatch(40, draft))).Outcome);
            Assert.DoesNotContain(HolyWaterRitual.FinishedVial, branch.GetView().Stock);
        }
        Assert.Equal(File.ReadAllBytes(Save), File.ReadAllBytes(copy));
        var home = await PassTo(GameSession.Load(copy), 80);
        Assert.Single(home.Stock.Where(i => i == HolyWaterRitual.FinishedVial));
        Assert.Equal(40, Ritual(home).VialBlessedTick);
    }

    [Fact]
    public async Task MissingFifthMorningErasesTheFirstFourCastings()
    {
        var game = await HireCleric();
        Assert.Equal(4, Ritual(await PassTo(game, 16)).BasinCastings);
        Assert.True((await game.CommitAsync(new Dispatch(16, new(["cleric"], [])))).Committed);
        Assert.Equal(4, Ritual(await PassTo(game, 19)).BasinCastings);
        var missed = await PassTo(game, 20);
        Assert.Equal(Whereabouts.Away, missed.Roster.Single().Status);
        Assert.Equal(0, Ritual(missed).BasinCastings);
        Assert.Null(Ritual(missed).LastBasinTick);
        game = GameSession.Load(Save);
        Assert.Equal(1, Ritual(await PassTo(game, 24)).BasinCastings);
        var originalDeadline = await PassTo(game, 40);
        Assert.Equal(5, Ritual(originalDeadline).BasinCastings);
        Assert.DoesNotContain(HolyWaterRitual.FinishedVial, originalDeadline.Stock);
        Assert.Equal(9, Ritual(await PassTo(game, 56)).BasinCastings);
        Assert.Equal(60, Ritual(await PassTo(game, 60)).VialBlessedTick);
    }

    [Theory]
    [InlineData(false, true, true, true)]
    [InlineData(true, false, true, true)]
    [InlineData(true, true, false, true)]
    [InlineData(true, true, true, false)]
    public async Task EachRitualPrerequisiteMatters(bool bless, bool sacred, bool basin, bool vial)
    {
        var game = await HireCleric(new("cleric", Watch.Evening, bless, sacred, basin, vial));
        var ninth = await PassTo(game, 34);
        Assert.Equal(vial ? 0 : 9, Ritual(ninth).BasinCastings);
        var tenth = await PassTo(GameSession.Load(Save), 38);
        Assert.Equal(0, Ritual(tenth).BasinCastings);
        Assert.Null(Ritual(tenth).VialBlessedTick);
        Assert.DoesNotContain(HolyWaterRitual.FinishedVial, tenth.Stock);
    }

    [Fact]
    public async Task OlderTownBeginsWithNoRetroactiveCastingsAndRejectsAnEarlyVial()
    {
        var game = await HireCleric();
        await PassTo(game, 36);
        var save = JsonNode.Parse(File.ReadAllText(Save))!;
        save["save_version"] = 12;
        save["rules_version"] = "research-funding-1";
        save["content_version"] = "quarry-fixtures-7";
        save["state"]!.AsObject().Remove("holy_water");
        File.WriteAllText(Save, save.ToJsonString());
        game = GameSession.Load(Save);
        Assert.Equal(0, Ritual(game.GetView()).BasinCastings);
        Assert.Equal(1, Ritual(await PassTo(game, 40)).BasinCastings);
        save = JsonNode.Parse(File.ReadAllText(Save))!;
        save["state"]!["holy_water"]!["vial_blessed_tick"] = 40;
        File.WriteAllText(Save, save.ToJsonString());
        Assert.Throws<InvalidDataException>(() => GameSession.Load(Save));
        Assert.Throws<ArgumentOutOfRangeException>(() => GameSession.New(holyWater: new("fighter")));
    }
}
