using System;
using System.IO;
using System.Linq;
using System.Text.Json;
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
        // Scripted journeys keep their original party and decline offers between watches.
        if (command is not AnswerIntroduction && game.GetView().Visitor is { } guest)
            Assert.True((await game.CommitAsync(new AnswerIntroduction(command.ExpectedTick, guest.Id, false))).Committed);
        var result = await game.CommitAsync(command);
        Assert.True(result.Committed, result.Error);
    }

    private async Task<GameSession> ReturnFromQuarries(ulong seed, int count, params Personality[] quirks)
    {
        var game = ScriptedCrew.FundedCampaign(seed: seed);
        await Commit(game, new StartRecruitment(0));
        foreach (var a in game.GetView().Applicants.Where(a => a.Person.Level == 1).Take(4))
            await Commit(game, new Offer(0, a.Person.Id, OfferTerms.Improved));
        await Commit(game, new FinishRecruitment(0));
        if (quirks.Length > 0)
        {
            await game.SaveCopyAsync(Save);
            game = ScriptedCrew.WithQuirks(Save, [.. quirks.Select((quirk, i) => ($"recruit-{i + 1}", quirk))]);
        }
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
        var game = ScriptedCrew.FundedCampaign(Save, seed: 37);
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
        root["state"]!["expeditions"]![1]!["random_state"] = 109;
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
        var game = await ReturnFromQuarries(247, 4, Personality.Loyal, Personality.Greedy,
            Personality.Loyal, Personality.Resolute);
        var delve = game.GetDeveloperDungeonDelve(14)!;
        var fight = Assert.Single(delve.Fights, f => f.Id == "ktt-diners");
        Assert.False(fight.Won);
        Assert.True(fight.Opening!.Ambush);
        Assert.Equal(4, fight.EnemyAttacks);
        Assert.Empty(game.GetView().Library.Last().Reports);
        Assert.Empty(game.GetView().Memorial);
    }

    [Theory]
    [InlineData(115UL, 2, false)]
    [InlineData(93UL, 1, true)]
    public async Task PorterCanBeFoughtAndHisSingleBeltSurvivesReload(ulong seed, int timidVotes, bool win)
    {
        var game = await ReturnFromQuarries(seed, 2, Personality.DawnChaser,
            timidVotes == 2 ? Personality.Timid : Personality.DawnChaser, Personality.DawnChaser, Personality.Timid);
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
    public async Task MorningAccountsPreserveVisitorAndReturnButCoverDiscovery()
    {
        var game = await ReturnFromQuarries(4, 1);
        for (int i = 5; i < 8; i++) await Commit(game, new Pass(i));
        game = GameSession.Load(Save);
        var view = game.GetView();
        var sheet = view.DailyAccounts[0];
        Assert.True(sheet.Pending);
        Assert.Equal(view.Library.Single().Reports.Sum(r => r.Settlement.TavernSilver) * 60, sheet.IncomeKreuzer);
        Assert.Equal("visitor:specialist", sheet.MandatoryNotices[0].Id);
        var report = Assert.Single(sheet.MandatoryNotices, n => n.Id.Contains(":report:"));
        Assert.False(report.AcknowledgeTogether);
        Assert.True(Assert.Single(sheet.MandatoryNotices, n => n.Id.EndsWith(":split-block")).AcknowledgeTogether);
        var read = await game.AcknowledgeDailyAccountsAsync(2);
        Assert.Equal(view.Visitor, read.Visitor);
        Assert.Null(read.BlockingNotice);
        game = GameSession.Load(Save);
        await Commit(game, new AnswerIntroduction(8, view.Visitor!.Id, false));
        Assert.Equal(report.Id, game.GetView().BlockingNotice!.Id);
        Assert.Equal("0:inn:inheritance", (await game.AcknowledgeNoticeAsync(report.Id)).BlockingNotice!.Id);
        Assert.Equal("8:inn:raber", (await game.AcknowledgeNoticeAsync("0:inn:inheritance")).BlockingNotice!.Id);
        Assert.Equal(8, GameSession.Load(Save).GetView().Time.Tick);
    }

    [Theory]
    [InlineData("fighter", 4, 0)]
    [InlineData("scholar", 1555, 1)]
    public async Task AcceptanceAfterReloadPersistsNamedScores(string id, int seed, int allowance)
    {
        var game = GameSession.NewBundledCampaign(Save, (ulong)seed);
        for (int tick = 0; tick < 4; tick++) await Commit(game, new Pass(tick));
        // Supply just the scheduled request. Qualification is a separate campaign rule.
        var file = JsonNode.Parse(File.ReadAllText(Save))!;
        file["state"]!["introductions"] = new JsonObject
        {
            ["waiting"] = new JsonArray(), ["shown"] = new JsonArray(id), ["current"] = id, ["last_morning"] = 4
        };
        File.WriteAllText(Save, file.ToJsonString());
        game = GameSession.Load(Save);
        Assert.Equal(id, game.GetView().Visitor!.Id);
        await Commit(game, new AnswerIntroduction(4, id, true));
        var hire = Assert.Single(GameSession.Load(Save).GetView().Roster);
        Assert.Equal(id, hire.Person.Id);
        Assert.Equal(allowance, hire.RetainerAllowance);
        Assert.Equal(id == "fighter" ? new AbilityScores(16, 10, 13, 12, 14, 8) :
            new AbilityScores(8, 16, 13, 14, 10, 12), hire.Person.Abilities);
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
        var queued = Assert.Single(game.GetView().Notices, n => n.Important && n.Id.Contains(":report:"));
        Assert.Null(game.GetView().BlockingNotice);
        Assert.Null((await game.AcknowledgeNoticeAsync(queued.Id)).BlockingNotice);
        Assert.NotNull(game.Validate(new Pass(8)));
        Assert.NotNull(game.Validate(new StartRecruitment(8)));
        Assert.NotNull(game.Validate(new AnswerIntroduction(8, "cleric", true)));
        long cash = game.GetView().TreasuryKreuzer;
        var hire = new AnswerIntroduction(8, visitor.Id, true);
        await Commit(game, hire);
        game = GameSession.Load(Save);
        Assert.Equal(8, game.GetView().Time.Tick);
        var volunteer = Assert.Single(game.GetView().Roster, h => h.Person.Name == visitor.Name && h.Person.AuthoredPersona);
        Assert.True(volunteer.Volunteer);
        Assert.Equal(new AbilityScores(10, 14, 8, 16, 12, 13), volunteer.Person.Abilities);
        Assert.Equal(2, volunteer.RetainerAllowance);
        Assert.Equal(2, volunteer.Person.SkillIncreases[SpecialistSkill.Tinkering]);
        Assert.Equal(1, volunteer.Person.SkillIncreases[SpecialistSkill.Search]);
        Assert.Equal(1, volunteer.Person.SkillIncreases[SpecialistSkill.Stealth]);
        Assert.Equal(queued, game.GetView().BlockingNotice);
        Assert.DoesNotContain(game.GetView().Notices, n => n.Important && n.Id.Contains("answered:"));
        Assert.Equal(cash, game.GetView().TreasuryKreuzer);
        Assert.Null(volunteer.PaidThroughTick);
        Assert.Equal(HirePay.FullShare, volunteer.Pay);
        Assert.Equal(0, volunteer.WagesPaid);
        Assert.Null(game.GetView().Visitor);
        Assert.NotNull(game.Validate(hire));
    }

    [Fact]
    public async Task OlderUnansweredRequestResumesNextMorningWithoutBlockingTheAfternoon()
    {
        var game = await ReturnFromQuarries(4, 1);
        for (int tick = 5; tick < 8; tick++) await Commit(game, new Pass(tick));
        var pending = JsonNode.Parse(File.ReadAllText(Save))!["state"]!["introductions"]!;
        var decline = new AnswerIntroduction(8, "specialist", false);
        await Commit(game, decline);
        await Commit(game, new Pass(8));

        // Older versions allowed the keeper to leave the morning request unanswered.
        var afternoon = JsonNode.Parse(File.ReadAllText(Save))!;
        afternoon["state"]!["introductions"] = pending.DeepClone();
        File.WriteAllText(Save, afternoon.ToJsonString());
        game = GameSession.Load(Save);
        for (int tick = 9; tick < 12; tick++)
        {
            Assert.Null(game.GetView().Visitor);
            Assert.NotNull(game.Validate(decline with { ExpectedTick = tick }));
            await Commit(game, new Pass(tick));
        }
        game = GameSession.Load(Save);
        Assert.Equal("specialist", game.GetView().Visitor!.Id);
        Assert.False((await game.CommitAsync(new Pass(12))).Committed);
        Assert.Equal(12, game.GetView().Time.Tick);
        await Commit(game, decline with { ExpectedTick = 12 });
        Assert.Null(GameSession.Load(Save).GetView().Visitor);
    }

    [Fact]
    public async Task OlderPrepaidVolunteerKeepsTheOriginalExpenseAndLosesTheRenewalDate()
    {
        var game = await ReturnFromQuarries(4, 1);
        for (int tick = 5; tick < 8; tick++) await Commit(game, new Pass(tick));
        await Commit(game, new AnswerIntroduction(8, "specialist", true));
        long before = game.GetView().TreasuryKreuzer;
        var old = JsonNode.Parse(File.ReadAllText(Save))!;
        var state = old["state"]!;
        state["negotiations"]!["specialist"]!["paid_through_tick"] = 36;
        // Accepted volunteers in older saves keep their original fixture scores and seeded training.
        var legacy = TownFixtures.FindApplicant("specialist", 4)!;
        var profile = state["applicant_profiles"]!["specialist"]!;
        profile["abilities"] = JsonSerializer.SerializeToNode(legacy.Abilities,
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower });
        profile["skill_increases"] = JsonSerializer.SerializeToNode(legacy.SkillIncreases);
        state["town_costs_kreuzer"] = state["town_costs_kreuzer"]!.GetValue<long>() + 60;
        File.WriteAllText(Save, old.ToJsonString());

        game = GameSession.Load(Save);
        Assert.Equal(before - 60, game.GetView().TreasuryKreuzer);
        var specialist = Assert.Single(game.GetView().Roster, h => h.Volunteer);
        Assert.Equal(legacy.Abilities, specialist.Person.Abilities);
        Assert.Equal(legacy.SkillIncreases.ToArray(), specialist.Person.SkillIncreases.ToArray());
        Assert.Equal(1, specialist.RetainerAllowance);
        Assert.Null(specialist.PaidThroughTick);
        await Commit(game, new Pass(8));
        Assert.Null(JsonNode.Parse(File.ReadAllText(Save))!["state"]!["negotiations"]!["specialist"]!["paid_through_tick"]);
    }

    [Fact]
    public async Task FirstConfirmedDeathQueuesTheBrewerAutomaticallyBehindOtherVisitors()
    {
        var game = await ReturnFromQuarries(88, 2, Personality.DawnChaser, Personality.Curious,
            Personality.Greedy, Personality.DawnChaser);
        Assert.Single(game.GetView().Memorial);
        Assert.Single(game.GetView().Notices, n => n.Important && n.Title == "Death confirmed");
        Assert.Null(game.GetView().Visitor);
        var funeral = Assert.Single(game.GetView().Notices, n => n.Title == "A place left empty");
        Assert.Contains(game.GetView().Memorial.Single().Person.Name, funeral.Text);
        Assert.DoesNotContain(game.GetView().Roster, h => h.Volunteer);
        for (int i = 9; i < 12; i++) await Commit(game, new Pass(i));
        game = GameSession.Load(Save);
        // The first report qualified Lorenzo before the second qualified Katryne and Mogens.
        foreach (var (morning, guest) in new[] { (12, "scholar"), (16, "fighter") })
        {
            Assert.Equal(guest, game.GetView().Visitor!.Id);
            await Commit(game, new AnswerIntroduction(morning, guest, false));
            game = GameSession.Load(Save);
            for (int i = morning; i < morning + 4; i++)
            {
                Assert.Null(game.GetView().Visitor);
                await Commit(game, new Pass(i));
            }
            game = GameSession.Load(Save);
        }
        Assert.Equal("cleric", game.GetView().Visitor!.Id);
        Assert.NotNull(game.Validate(new AnswerIntroduction(20, "fighter", true)));
        await Commit(game, new AnswerIntroduction(20, "cleric", true));
        Assert.Null(game.GetView().Visitor);
        for (int tick = 20; tick < 48; tick++)
        {
            foreach (var due in game.GetView().ContractsDue)
            {
                Assert.NotEqual("cleric", due.MemberId);
                await Commit(game, new ResolveContract(tick, due.MemberId, false));
            }
            await Commit(game, new Pass(tick));
            Assert.Null(game.GetView().Visitor);
        }
        game = GameSession.Load(Save);
        var view = game.GetView();
        Assert.Equal(48, view.Time.Tick);
        Assert.Single(view.Notices, n => n.Title == "A place left empty");
        var brewer = Assert.Single(view.Roster, h => h.Volunteer);
        Assert.Equal(new AbilityScores(12, 10, 16, 8, 14, 13), brewer.Person.Abilities);
        Assert.Equal(2, brewer.RetainerAllowance);
        Assert.Null(brewer.PaidThroughTick);
        Assert.Equal(0, brewer.WagesPaid);
        var draft = new PartyDraft(["cleric"], []);
        var preview = game.PreviewParty(draft, "thuins-old-quarry");
        Assert.Null(preview.Error);
        Assert.Empty(preview.ContractExtensions);
        Assert.Equal(0, preview.CostKreuzer);
        await Commit(game, new StartExpeditionPreparation(48));
        await Commit(game, new Dispatch(48, draft, "thuins-old-quarry", ExpeditionOrder.Explore));
        var away = GameSession.Load(Save).GetView();
        var sent = Assert.Single(away.Roster, h => h.Person.Id == "cleric");
        Assert.True(sent.Volunteer);
        Assert.Null(sent.PaidThroughTick);
        Assert.Equal(0, sent.WagesPaid);
        Assert.Contains("cleric", away.Library.Last().Roster);
        Assert.Single(away.Notices, n => n.Title == "A place left empty");
    }
}
