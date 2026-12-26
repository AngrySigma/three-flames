using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Text.Json.Nodes;
using Tavern.Application;
using Tavern.Core.Expeditions;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class TavernSceneTests : IDisposable
{
    private readonly DirectoryInfo dir = Directory.CreateTempSubdirectory("tavern-scenes-");
    private string Save => Path.Combine(dir.FullName, "game.json");
    public void Dispose() => dir.Delete(true);

    private static async Task Commit(GameSession game, TownCommand command)
    {
        var result = await game.CommitAsync(command);
        Assert.True(result.Committed, result.Error);
    }

    private async Task<GameSession> ReturnFromQuarries(ulong seed, int count)
    {
        var game = GameSession.NewBundledCampaign(seed: seed);
        await Commit(game, new StartRecruitment(0));
        foreach (var a in game.GetView().Applicants.Where(a => a.Person.Level == 1).Take(4))
            await Commit(game, new Offer(0, a.Person.Id, OfferTerms.Improved));
        await Commit(game, new FinishRecruitment(0));
        for (int visit = 0; visit < count; visit++)
        {
            var view = game.GetView();
            int tick = view.Time.Tick;
            var ids = view.Roster.Where(h => h.Status == Whereabouts.InTown && h.Condition?.Mobile == true)
                .Select(h => h.Person.Id);
            await Commit(game, new StartExpeditionPreparation(tick));
            await Commit(game, new Dispatch(tick, new PartyDraft([.. ids], ["lantern"]),
                visit == 0 ? "thuins-old-quarry" : "ktt-old-quarry", ExpeditionOrder.Explore));
            for (int i = 1; i <= 3; i++) await Commit(game, new Pass(tick + i));
        }
        await game.SaveCopyAsync(Save);
        return GameSession.Load(Save);
    }

    [Fact]
    public async Task StudyNeedsNightAndMorningAndTheWitnessedMissileSpendsOneSlot()
    {
        var game = GameSession.NewBundledCampaign(Save, seed: 37);
        await Commit(game, new StartRecruitment(0, "Magic-User"));
        foreach (var a in game.GetView().Applicants)
            await Commit(game, new Offer(0, a.Person.Id, OfferTerms.Improved));
        await Commit(game, new FinishRecruitment(0));
        JsonNode? Prepared() => JsonNode.Parse(File.ReadAllText(Save))!["state"]!["prepared_spells"]!["recruit-4"];
        for (int tick = 1; tick < 4; tick++) await Commit(game, new Pass(tick));
        Assert.Null(Prepared());
        await Commit(game, new Pass(4));
        Assert.Equal("Magic Missile", Prepared()!.ToString());
        game = GameSession.Load(Save);
        var ids = game.GetView().Roster.Select(m => m.Person.Id);
        await Commit(game, new StartExpeditionPreparation(5));
        await Commit(game, new Dispatch(5, new PartyDraft([.. ids], ["lantern"]), "thuins-old-quarry", ExpeditionOrder.Explore));
        for (int tick = 6; tick < 9; tick++) await Commit(game, new Pass(tick));
        game = GameSession.Load(Save);
        var cast = Assert.Single(game.GetView().Library.Single().Reports.SelectMany(r => r.Log),
            o => o.Action == "CastMagicMissile" && o.Actor == "recruit-4");
        Assert.InRange(cast.Value!.Value, 1, 3);
        Assert.Null(Prepared());
        for (int tick = 9; tick < 13; tick++) await Commit(game, new Pass(tick));
        Assert.NotNull(Prepared());
    }

    [Fact]
    public async Task UnwitnessedHouseholdFightLeavesNoAccountInTown()
    {
        var game = await ReturnFromQuarries(112, 4);
        var delve = game.GetDeveloperDungeonDelve(14)!;
        var fight = Assert.Single(delve.Fights, f => f.Id == "ktt-diners");
        Assert.False(fight.Won);
        Assert.True(fight.Opening!.Ambush);
        Assert.Equal(4, fight.EnemyAttacks);
        Assert.Empty(game.GetView().Library.Last().Reports);
        Assert.Empty(game.GetView().Memorial);
    }

    [Theory]
    [InlineData(87UL, false)]
    [InlineData(93UL, true)]
    public async Task PorterCanBeFoughtAndHisSingleBeltSurvivesReload(ulong seed, bool win)
    {
        var game = await ReturnFromQuarries(seed, 2);
        var delve = game.GetDeveloperDungeonDelve(6)!;
        var fight = Assert.Single(delve.Fights, f => f.Id == "ktt-bale-carrier");
        Assert.Equal(win, fight.Won);
        Assert.Equal(win, delve.World.Flags.Contains("ktt-porter-broken"));
        Assert.Equal(!win, delve.World.Flags.Contains("ktt-porter-hostile"));
        Assert.Equal(fight.WoundsRemaining, Assert.Single(delve.World.Opponents,
            o => o.Id == fight.Id).Remaining);
        Assert.Single(delve.World.Objects, item => item.Id == "ktt-porter-belt");
        Assert.Single(delve.World.Objects, item => item.Id == "ktt-porter-sack");
        Assert.DoesNotContain(delve.Transfers, t => t.ItemId == "ktt-porter-sack");
        Assert.Contains(game.GetDeveloperDecisions(6), d => d.Selection.Action == "strike-the-clasp");
    }

    [Fact]
    public void SameWatchQualificationsKeepTheirOrderAndNeverRepeat()
    {
        var queue = new Introductions().Qualify(true, true, 3, 1, false);
        Assert.Null(queue.OpenMorning(3).Current);
        foreach (var (tick, id) in new[] { (4, "specialist"), (8, "fighter"), (12, "scholar") })
        {
            queue = queue.OpenMorning(tick);
            Assert.Equal(id, queue.Current);
            queue = queue with { Current = null };
            queue = queue.Qualify(true, true, 3, 1, false).OpenMorning(tick);
            Assert.Null(queue.Current);
        }
        Assert.Empty(queue.Waiting);
    }

    [Fact]
    public async Task JulianaWaitsForMorningAndJoinsWithoutARecruitmentCall()
    {
        var game = await ReturnFromQuarries(4, 1);
        Assert.Null(game.GetView().Visitor);
        for (int i = 5; i < 8; i++) await Commit(game, new Pass(i));
        game = GameSession.Load(Save);
        var visitor = game.GetView().Visitor!;
        Assert.Equal("Juliana Schlosser", visitor.Name);
        var hire = new AnswerIntroduction(8, visitor.Id, true);
        await Commit(game, hire);
        game = GameSession.Load(Save);
        Assert.Equal(8, game.GetView().Time.Tick);
        Assert.Single(game.GetView().Roster, h => h.Person.Name == visitor.Name && h.Person.AuthoredPersona);
        Assert.Null(game.GetView().Visitor);
        Assert.NotNull(game.Validate(hire));
    }

    [Fact]
    public async Task FirstFuneralNeedsAWitnessAndCanOnlyHappenOnce()
    {
        Assert.NotNull(GameSession.NewBundledCampaign().Validate(new HoldFuneral(0)));
        var game = await ReturnFromQuarries(93, 2);
        Assert.Single(game.GetView().Memorial);
        Assert.True(game.GetView().CanHoldFuneral);
        await Commit(game, new AnswerIntroduction(9, "specialist", false));
        await Commit(game, new HoldFuneral(9));
        game = GameSession.Load(Save);
        Assert.Equal(10, game.GetView().Time.Tick);
        Assert.NotNull(game.Validate(new HoldFuneral(10)));
        for (int i = 10; i < 12; i++) await Commit(game, new Pass(i));
        game = GameSession.Load(Save);
        Assert.Equal("fighter", game.GetView().Visitor!.Id);
        await Commit(game, new AnswerIntroduction(12, "fighter", false));
        Assert.Null(GameSession.Load(Save).GetView().Visitor);
        for (int i = 12; i < 16; i++) await Commit(game, new Pass(i));
        Assert.Equal("cleric", GameSession.Load(Save).GetView().Visitor!.Id);
        Assert.Contains(game.GetView().Notices, n => n.Title == "A place left empty");
    }
}
