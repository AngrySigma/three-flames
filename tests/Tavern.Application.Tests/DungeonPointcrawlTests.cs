using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Tavern.Application;
using Tavern.Core.Expeditions;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class DungeonPointcrawlTests : IDisposable
{
    private const string Destination = "keep-them-at-table";
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("pointcrawl-");
    private static readonly string Fixture = Path.Combine(AppContext.BaseDirectory, "Fixtures", "pointcrawl-shallow.json");
    private static readonly string[] Roster = ["fighter", "cleric", "archer", "specialist"];

    [Fact]
    public async Task DispatchPublishesOnlyReturnedDiscoveriesAndNeverPaysForTheParcelTwice()
    {
        string pack = Path.Combine(directory.FullName, "content.json");
        string save = Path.Combine(directory.FullName, "game.json");
        string copy = Path.Combine(directory.FullName, "copy.json");
        File.Copy(Fixture, pack);
        var game = GameSession.NewWithContent(pack, save, seed: 4);
        var draft = new PartyDraft([.. Roster], ["torch"]);
        Assert.False((await game.CommitAsync(Send(0, draft))).Committed);
        File.Delete(pack);
        game = GameSession.Load(save);
        await Commit(game, new GatherRumours(0));
        Assert.Empty(Knowledge(game).Rooms);
        Assert.Empty(Knowledge(game).Passages);
        Assert.Empty(Knowledge(game).Finds);
        await Hire(game, 1);
        await Commit(game, new StartExpeditionPreparation(2));
        await Commit(game, Send(2, draft));
        await PassTo(game, 4);
        Assert.Null(game.GetDeveloperDungeonDelve(3));
        await game.SaveCopyAsync(copy);

        foreach (var replay in new[] { game, GameSession.Load(copy) })
        {
            await PassTo(replay, 5);
            Assert.Empty(Knowledge(replay).Finds);
            Assert.Empty(Knowledge(replay).Passages);
            Assert.Empty(Assert.Single(replay.GetView().Library).Reports);
            var delve = replay.GetDeveloperDungeonDelve(3)!;
            Assert.Equal(new[] { "move", "take", "move" }, delve.Turns.Select(t => t.Action));
            Assert.Equal(new[] { 5, 4, 3 }, delve.Turns.Select(t => t.LightRemaining));
            Assert.All(delve.Turns, t => Assert.True(t.EncounterCheck));
            await PassTo(replay, 6);
            Assert.Equal("ktt-e01", Assert.Single(Knowledge(replay).Passages).Id);
            Assert.Equal("ktt-horses-stair", Assert.Single(Knowledge(replay).Finds).Id);
            var report = Assert.Single(Assert.Single(replay.GetView().Library).Reports);
            Assert.Equal((112, 48), (report.TreasureSilver, report.Settlement.TavernSilver));
            Assert.All(report.Settlement.Awards, a => Assert.Equal((1m, 16, 28), (a.Shares, a.Silver, a.TreasureXp)));
            Assert.NotNull(JournalProse.Render(replay.GetView(), new(3, 0)));
        }
        Assert.Equal(File.ReadAllBytes(save), File.ReadAllBytes(copy));

        game = GameSession.Load(save);
        await Commit(game, new StartExpeditionPreparation(6));
        await Commit(game, Send(6, new([.. Roster], ["lantern"])));
        await PassTo(game, 10);
        var second = game.GetDeveloperDungeonDelve(7)!;
        Assert.Equal(3, second.World.Objects.Single(o => o.Id == "ktt-horses-stair").Claim);
        Assert.DoesNotContain(game.GetView().Library[1].Reports.SelectMany(r => r.Returned).SelectMany(m => m.Loot),
            item => item.Id == "ktt-horses-stair");
    }

    [Theory]
    [InlineData("\"to\": \"ktt-dare-stair\"", "\"to\": \"missing-room\"")]
    [InlineData("\"id\": \"ktt-e02\"", "\"id\": \"ktt-e01\"")]
    [InlineData("\"stage\": \"ktt-search-seam\"", "\"stage\": \"absent-stage\"")]
    [InlineData("\"failure\": { \"effects\"", "\"failure\": { \"next\": \"ktt-search-seam\", \"effects\"")]
    public void RejectsInconsistentGraphsBeforeMakingASave(string original, string invalid)
    {
        string pack = Path.Combine(directory.FullName, "bad.json");
        string save = Path.Combine(directory.FullName, "game.json");
        File.WriteAllText(pack, File.ReadAllText(Fixture).Replace(original, invalid));
        Assert.Throws<InvalidDataException>(() => GameSession.NewWithContent(pack, save));
        Assert.False(File.Exists(save));
    }

    private static DungeonKnowledgeView Knowledge(GameSession game) =>
        game.GetView().Destinations.Single(d => d.Id == Destination).DungeonKnowledge!;

    private static Dispatch Send(int tick, PartyDraft draft) => new(tick, draft, Destination, ExpeditionOrder.Explore)
        { Briefing = new(ExpeditionGoal.GetTheGold) };

    private static async Task Hire(GameSession game, int tick)
    {
        await Commit(game, new StartRecruitment(tick));
        foreach (string member in Roster)
            Assert.Equal(TownOutcome.Hired, (await Commit(game, new Offer(tick, member, OfferTerms.Improved))).Outcome);
        await Commit(game, new FinishRecruitment(tick));
    }

    private static async Task PassTo(GameSession game, int tick)
    {
        while (game.GetView().Time.Tick < tick) await Commit(game, new Pass(game.GetView().Time.Tick));
    }

    private static async Task<CommandResult> Commit(GameSession game, TownCommand command)
    {
        var result = await game.CommitAsync(command);
        Assert.True(result.Committed, result.Error);
        return result;
    }

    public void Dispose() => directory.Delete(true);
}
