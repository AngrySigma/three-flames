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

    // Combat and study scenarios require a specific group of casters. A targeted
    // search now produces at most one wizard, so supply this party as a fixture.
    private async Task<GameSession> CasterFixture()
    {
        var game = GameSession.NewBundledCampaign(Save, seed: 37);
        await Commit(game, new StartRecruitment(0));
        var root = JsonNode.Parse(File.ReadAllText(Save))!;
        var profiles = root["state"]!["applicant_profiles"]!;
        var options = new System.Text.Json.JsonSerializerOptions
            { PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.SnakeCaseLower };
        var mage = TownFixtures.Applicants.Single(p => p.Class == "Magic-User");
        foreach (var applicant in game.GetView().Applicants)
        {
            var person = applicant.Person;
            var caster = person with
            {
                Class = mage.Class, Role = mage.Role, SkillIncreases = mage.SkillIncreases,
                Equipped = [mage.Equipped.Single() with { Id = person.Id + "-book" }],
                Spellbook = person.Id == "recruit-4" ? ["Magic Missile", "Light"] : ["Light", "Identify"]
            };
            profiles[person.Id] = System.Text.Json.JsonSerializer.SerializeToNode(caster, options);
        }
        File.WriteAllText(Save, root.ToJsonString());
        game = GameSession.Load(Save);
        foreach (var a in game.GetView().Applicants)
            await Commit(game, new Offer(0, a.Person.Id, OfferTerms.Improved));
        await Commit(game, new FinishRecruitment(0));
        return game;
    }

    [Fact]
    public async Task StudyNeedsNightAndMorningAndTheWitnessedMissileSpendsOneSlot()
    {
        var game = await CasterFixture();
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
    public async Task ExperiencedCastersCanBreakTheHouseholdAndLeaveExactlyOnePrizeAtEachSeat()
    {
        // A combat fixture, independent of how long it takes to reach level six.
        // Move the real admission scene to the first edge, favour the assault and
        // supply four rested veterans. Keep the published enemy stats and AI.
        var game = await CasterFixture();
        var ids = game.GetView().Roster.Select(m => m.Person.Id).ToArray();
        async Task DispatchTo(int tick, string destination)
        {
            await Commit(game, new StartExpeditionPreparation(tick));
            await Commit(game, new Dispatch(tick, new PartyDraft([.. ids], ["lantern"]), destination, ExpeditionOrder.Explore));
            await Commit(game, new Pass(tick + 1));
        }
        await DispatchTo(1, "thuins-old-quarry");
        await Commit(game, new Pass(3));
        await Commit(game, new Pass(4));
        var root = JsonNode.Parse(File.ReadAllText(Save))!;
        var state = root["state"]!;
        var report = state["expeditions"]![0]!["entry"]!["reports"]![0]!;
        foreach (var award in report["settlement"]!["awards"]!.AsArray())
        {
            award!["level_after"] = 6;
            award["experience_after"] = 36000;
        }
        foreach (var member in report["returned"]!.AsArray())
        {
            var health = member!["health"]!;
            health["stamina"] = 10;
            health["max_stamina"] = 10;
            health["wounds"] = 6;
            health["max_wounds"] = 6;
            string id = member["id"]!.ToString();
            state["applicant_profiles"]![id]!["spellbook"] = new JsonArray("Magic Missile");
            state["prepared_spells"]![id] = "Magic Missile";
        }
        var site = state["dungeon"]!;
        site["triggers"]!.AsArray().Single(t => t!["id"]!.ToString() == "ktt-supper-admission")!["location"] = "ktt-e01";
        site["stages"]!.AsArray().Single(s => s!["id"]!.ToString() == "ktt-ask-cover")!["options"]!.AsArray()
            .Single(o => o!["id"]!.ToString() == "attack-household")!["weight"] = 1000;
        File.WriteAllText(Save, root.ToJsonString());
        game = GameSession.Load(Save);
        await DispatchTo(5, "ktt-old-quarry");
        root = JsonNode.Parse(File.ReadAllText(Save))!;
        root["state"]!["expeditions"]![1]!["random_state"] = 868;
        File.WriteAllText(Save, root.ToJsonString());
        game = GameSession.Load(Save);
        await Commit(game, new Pass(7));
        var delve = GameSession.Load(Save).GetDeveloperDungeonDelve(6)!;
        var fight = Assert.Single(delve.Fights, f => f.Id == "ktt-diners");
        Assert.True(fight.Won);
        Assert.Equal(0, fight.WoundsRemaining);
        foreach (var diner in new[] { "paulla", "lucan", "aelia", "gaius" })
            Assert.Contains($"ktt-{diner}-fallen", delve.World.Flags);
        foreach (var prize in new[] { "wager", "pins", "gifts" })
            Assert.True(Assert.Single(delve.World.Objects, item => item.Id == $"ktt-hall-{prize}").Exposed);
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
