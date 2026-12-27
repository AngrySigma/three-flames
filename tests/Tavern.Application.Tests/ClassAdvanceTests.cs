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

    private async Task<GameSession> Recruit(string id, ResearchConditions? research = null, ulong seed = 1555)
    {
        var game = GameSession.New(Save, seed, research);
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
    private async Task<GameSession> Homeward(GameSession game, string id, int haul, ulong random, Condition? injury = null, int book = 0)
    {
        int tick = game.GetView().Time.Tick;
        var dispatched = await game.CommitAsync(new Dispatch(tick, new PartyDraft([id], [])) { Confirmed = true });
        Assert.Equal(TownOutcome.Dispatched, dispatched.Outcome);
        var json = JsonNode.Parse(File.ReadAllText(Save))!;
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
        var state = json["state"]!.Deserialize<TownState>(options)!;
        var trip = state.Expeditions.Last();
        var group = trip.Main!;
        var member = group.Members.Single();
        var loot = member.Loot.Add(new($"coins-{tick}", LootKind.Coins, haul));
        if (book > 0) loot = loot.Add(new($"book-{tick}", LootKind.Book, book));
        group = group with { Activity = Activity.HomewardRoad, WatchesLeft = 1,
            Members = [member with { Health = injury ?? member.Health, Loot = loot }] };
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
        var grants = new System.Collections.Generic.HashSet<string>();
        for (int level = 2; level <= 6; level++)
        {
            int threshold = levelTwoXp << (level - 2);
            game = await Homeward(game, id, threshold - xp, random: 5, injury: health);
            int tick = game.GetView().Time.Tick;
            var report = (await game.CommitAsync(new Pass(tick))).View.Library.Last().Reports.Single();
            var award = Assert.Single(report.Settlement.Awards);
            Assert.Equal((threshold, level), (award.ExperienceAfter, award.LevelAfter));
            if (id == "scholar")
            {
                Assert.NotNull(award.ResearchSubject);
                Assert.Equal((level + 1) / 2, WizardResearch.SpellLevel(award.ResearchSubject));
                Assert.DoesNotContain(award.ResearchSubject, game.GetView().Roster.Single().Person.Spellbook);
                Assert.True(grants.Add(award.ResearchSubject));
            }
            else Assert.Null(award.ResearchSubject);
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

    [Theory]
    [InlineData("scholar", true)]
    [InlineData("cleric", true)]
    [InlineData("fighter", false)]
    [InlineData("specialist", false)]
    public async Task CashPayoutsCarryAcrossReturnsForResearchClasses(string id, bool tracksBalance)
    {
        var game = await Recruit(id, seed: 6520);
        game = await Homeward(game, id, 40, random: 5);
        var first = (await game.CommitAsync(new Pass(2))).View;
        Assert.Equal(10, first.Library.Single().Reports.Single().Settlement.Awards.Single().Silver);
        Assert.Equal(tracksBalance ? 10L : (long?)null, first.Roster.Single().PersonalSilver);

        // The Wizard's book contributes XP and library strength to the free grant.
        // Only the 80 coins enter the second cash split.
        game = await Homeward(GameSession.Load(Save), id, 80, random: 5, book: id == "scholar" ? 2130 : 0);
        await game.CommitAsync(new Pass(4));
        string copy = Path.Combine(directory.FullName, "balances.json");
        await game.SaveCopyAsync(copy);
        game = GameSession.Load(copy);
        var retry = await game.CommitAsync(new Pass(4));
        Assert.False(retry.Committed);
        var view = retry.View;
        Assert.Equal(new[] { 10, 20 }, view.Library.Select(e => e.Reports.Single().Settlement.Awards.Single().Silver));
        var hire = view.Roster.Single();
        Assert.Equal(tracksBalance ? 30L : (long?)null, hire.PersonalSilver);
        if (id == "scholar")
        {
            var study = Assert.Single(hire.Research);
            Assert.Equal((ResearchStatus.InProgress, 7), (study.Status, study.CommittedDays));
            Assert.DoesNotContain(study.Subject, hire.Person.Spellbook);
            int end = study.StartTick + 4 * study.CommittedDays;
            for (int tick = view.Time.Tick; tick < end; tick++)
                Assert.True((await game.CommitAsync(new Pass(tick))).Committed);
            var finished = GameSession.Load(copy).GetView();
            hire = finished.Roster.Single();
            Assert.Equal(ResearchStatus.Learned, hire.Research.Single().Status);
            Assert.Contains(study.Subject, hire.Person.Spellbook);
            Assert.Equal(30L, hire.PersonalSilver);
            Assert.Equal(view.TreasurySilver, finished.TreasurySilver);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PaidCommitmentWaitsForItsFullPriceAndChargesTheWizardOnce(bool interrupt)
    {
        const string subject = "Shield";
        var game = await Recruit("scholar", new(1000, new(subject, 100)), seed: 6520);
        game = await Homeward(game, "scholar", 396, 5);
        var poor = (await game.CommitAsync(new Pass(2))).View;
        var hire = Assert.Single(poor.Roster);
        var plan = Assert.IsType<ResearchPlan>(hire.PendingResearch);
        Assert.Equal(new ResearchPlan(subject, 7, 100), plan);
        Assert.Equal((99L, 297L), (hire.PersonalSilver!.Value, poor.TreasurySilver));
        for (int tick = 3; tick < 7; tick++)
        {
            hire = (await game.CommitAsync(new Pass(tick))).View.Roster.Single();
            Assert.Equal(plan, hire.PendingResearch);
            Assert.Empty(hire.Research);
            Assert.Equal(99L, hire.PersonalSilver);
        }
        Assert.Null(JsonNode.Parse(File.ReadAllText(Save))!["state"]!["research_random"]);
        game = await Homeward(GameSession.Load(Save), "scholar", 4, 5);
        string copy = Path.Combine(directory.FullName, "before-funding.json");
        await game.SaveCopyAsync(copy);
        foreach (var branch in new[] { game, GameSession.Load(copy) })
        {
            var funded = (await branch.CommitAsync(new Pass(8))).View;
            hire = funded.Roster.Single();
            Assert.Null(hire.PendingResearch);
            var paid = Assert.Single(hire.Research);
            Assert.Equal((subject, 9, 7, 100), (paid.Subject, paid.StartTick, paid.CommittedDays, paid.CostSilver));
            Assert.Equal((0L, 300L), (hire.PersonalSilver!.Value, funded.TreasurySilver));
            Assert.False((await branch.CommitAsync(new Pass(8))).Committed);
            if (interrupt)
            {
                var depart = await branch.CommitAsync(new Dispatch(9, new PartyDraft(["scholar"], [])) { Confirmed = true });
                Assert.True(depart.Committed);
                Assert.Equal(ResearchStatus.Interrupted, depart.View.Roster.Single().Research.Single().Status);
            }
            else
            {
                for (int tick = 9; tick < 37; tick++) await branch.CommitAsync(new Pass(tick));
                hire = branch.GetView().Roster.Single();
                Assert.Contains(subject, hire.Person.Spellbook);
                Assert.Equal(ResearchStatus.Learned, hire.Research.Single().Status);
            }
        }
        Assert.Equal(File.ReadAllBytes(Save), File.ReadAllBytes(copy));
        Assert.Equal(0L, GameSession.Load(copy).GetView().Roster.Single().PersonalSilver);
    }

    [Fact]
    public async Task PaidResearchAfterThreeDaysCanContinueOrBeForfeitedOnDispatch()
    {
        const string subject = "Shield";
        var game = await Recruit("scholar", new(1000, new(subject, 100)), seed: 6520);
        game = await Homeward(game, "scholar", 800, 5);
        for (int tick = 2; tick < 15; tick++) await game.CommitAsync(new Pass(tick));
        var draft = new PartyDraft(["scholar"], []);
        var original = Assert.Single(game.GetView().Roster.Single().Research);
        Assert.Equal((3, 7, 100), (original.StartTick, original.CommittedDays, original.CostSilver));

        string copy = Path.Combine(directory.FullName, "cancel-draft.json");
        await game.SaveCopyAsync(copy);
        var cancel = GameSession.Load(copy);
        var preview = cancel.PreviewParty(draft);
        Assert.NotNull(preview.Party);
        Assert.Equal(12, Assert.Single(preview.ResearchInterruptions).WatchesLost);
        Assert.False((await cancel.CommitAsync(new Dispatch(14, draft))).Committed);
        await cancel.SaveCopyAsync(copy);
        Assert.Equal(File.ReadAllBytes(Save), File.ReadAllBytes(copy));
        for (int tick = 15; tick < 31; tick++) await cancel.CommitAsync(new Pass(tick));
        var undisturbed = GameSession.Load(copy).GetView().Roster.Single();
        Assert.Equal(original with { Status = ResearchStatus.Learned, EndTick = 31 }, Assert.Single(undisturbed.Research));
        Assert.Contains(subject, undisturbed.Person.Spellbook);
        Assert.Equal(100L, undisturbed.PersonalSilver);

        game = await Homeward(game, "scholar", 0, 5);
        var away = game.GetView().Roster.Single();
        var interrupted = original with { Status = ResearchStatus.Interrupted, EndTick = 15 };
        Assert.Equal(interrupted, Assert.Single(away.Research));
        Assert.Equal(100L, away.PersonalSilver);
        var returned = (await game.CommitAsync(new Pass(16))).View.Roster.Single();
        Assert.Equal(0L, returned.PersonalSilver);
        var fresh = new ResearchPeriod("scholar", subject, 17, 7, ResearchStatus.InProgress, null) { CostSilver = 100 };
        Assert.Equal(new[] { interrupted, fresh }, returned.Research.ToArray());
        Assert.Equal(0, Assert.Single(game.PreviewParty(draft).ResearchInterruptions).WatchesLost);
        for (int tick = 17; tick < 44; tick++) await game.CommitAsync(new Pass(tick));
        Assert.DoesNotContain(subject, game.GetView().Roster.Single().Person.Spellbook);
        await game.CommitAsync(new Pass(44));
        var finished = GameSession.Load(Save).GetView().Roster.Single();
        Assert.Equal(new[] { interrupted, fresh with { Status = ResearchStatus.Learned, EndTick = 45 } }, finished.Research.ToArray());
        Assert.Contains(subject, finished.Person.Spellbook);
        Assert.Equal(0L, finished.PersonalSilver);
    }

    [Fact]
    public async Task FinishingPreparationLeavesPaidResearchAloneAndDispatchBuysOnlyOnConfirmation()
    {
        var game = await Homeward(await Recruit("scholar", new(1000, new("Shield", 100)), seed: 6520), "scholar", 800, 5);
        for (int tick = 2; tick < 15; tick++) await game.CommitAsync(new Pass(tick));
        var source = JsonNode.Parse(File.ReadAllText(Save))!;
        source["state"]!["first_playable"] = true;
        source["state"]!["negotiations"]!["scholar"]!["paid_through_tick"] = 18;
        File.WriteAllText(Save, source.ToJsonString());

        game = GameSession.Load(Save);
        var start = game.GetView();
        var scholar = Assert.Single(start.Roster);
        var research = Assert.Single(scholar.Research);
        Assert.Equal((15, 3, 7, 100), (start.Time.Tick, research.StartTick, research.CommittedDays, research.CostSilver));
        Assert.True((await game.CommitAsync(new StartExpeditionPreparation(15))).Committed);
        string copy = Path.Combine(directory.FullName, "paid-research-draft.json");
        await game.SaveCopyAsync(copy);
        var draft = new PartyDraft(["scholar"], ["rope"]);
        var quote = game.PreviewParty(draft, SmallSite.Id);
        Assert.Equal(new ResearchInterruption("scholar", "Shield", 12) { SilverAlreadySpent = 100 }, Assert.Single(quote.ResearchInterruptions));
        Assert.Equal(180, Assert.Single(quote.Purchases).PriceKreuzer);
        Assert.Equal(new ContractExtension("scholar", 50), Assert.Single(quote.ContractExtensions));
        Assert.Equal(19, quote.ExpectedReturnTick);

        var cancel = await GameSession.Load(copy).CommitAsync(new FinishExpeditionPreparation(15));
        Assert.Equal((16, TownActivity.Town), (cancel.View.Time.Tick, cancel.View.Activity));
        Assert.Equal(start.TreasuryKreuzer, cancel.View.TreasuryKreuzer);
        Assert.Empty(cancel.View.Stock);
        Assert.Equal(start.Library.Length, cancel.View.Library.Length);
        var continued = Assert.Single(cancel.View.Roster);
        Assert.Equal(scholar.PaidThroughTick, continued.PaidThroughTick);
        Assert.Equal(scholar.PersonalSilver, continued.PersonalSilver);
        Assert.Equal(research, Assert.Single(continued.Research));

        Assert.False((await game.CommitAsync(new Dispatch(15, new([], []), SmallSite.Id))).Committed);
        var request = new Dispatch(15, draft, SmallSite.Id);
        var before = File.ReadAllBytes(Save);
        var warning = await game.CommitAsync(request);
        Assert.False(warning.Committed);
        Assert.Contains("Shield", warning.Confirmation);
        Assert.Contains("12 watches", warning.Confirmation);
        Assert.Contains("100 Sechser", warning.Confirmation);
        Assert.Equal(before, File.ReadAllBytes(Save));
        while (game.GetView().BlockingNotice is { } prior)
            await game.AcknowledgeNoticeAsync(prior.Id);
        var dispatch = await game.CommitAsync(request with { Confirmed = true });
        Assert.Equal(TownOutcome.Dispatched, dispatch.Outcome);
        Assert.Equal("Research interrupted", dispatch.View.BlockingNotice!.Title);
        Assert.Contains("12 watches", dispatch.View.BlockingNotice.Text);
        Assert.Contains("100 Sechser", dispatch.View.BlockingNotice.Text);
        Assert.Equal((16, TownActivity.Town), (dispatch.View.Time.Tick, dispatch.View.Activity));
        Assert.Equal(start.TreasuryKreuzer - 3180, dispatch.View.TreasuryKreuzer);
        Assert.Equal("rope", Assert.Single(Assert.Single(dispatch.View.Library.Last().DispatchPacking).SupplyIds));
        var departed = Assert.Single(GameSession.Load(Save).GetView().Roster);
        Assert.Equal(46, departed.PaidThroughTick);
        Assert.Equal(scholar.PersonalSilver, departed.PersonalSilver);
        Assert.Equal(research with { Status = ResearchStatus.Interrupted, EndTick = 15 }, Assert.Single(departed.Research));
    }

    [Fact]
    public async Task UnfundedPaidPlanAllowsFreeAdvancementResearchWithAnEmptyPurse()
    {
        var game = await Recruit("scholar", new(0, new("Shield", 100)), seed: 6520);
        game = await Homeward(game, "scholar", 0, random: 5, book: 2250);
        var arrival = (await game.CommitAsync(new Pass(2))).View;
        var hire = arrival.Roster.Single();
        Assert.Equal(0L, hire.PersonalSilver);
        var study = Assert.Single(hire.Research);
        Assert.Equal(ResearchStatus.InProgress, study.Status);
        Assert.Equal(arrival.Library.Single().Reports.Single().Settlement.Awards.Single().ResearchSubject, study.Subject);
        Assert.Equal(0, study.CostSilver);
        int end = study.StartTick + 4 * study.CommittedDays;
        game = GameSession.Load(Save);
        for (int tick = 3; tick < end; tick++) await game.CommitAsync(new Pass(tick));
        hire = GameSession.Load(Save).GetView().Roster.Single();
        Assert.Equal(0L, hire.PersonalSilver);
        Assert.Equal(ResearchStatus.Learned, hire.Research.Single().Status);
        Assert.Contains(study.Subject, hire.Person.Spellbook);
        Assert.Equal(0, hire.Research.Single().CostSilver);
    }

    [Theory]
    [InlineData("Shield", 0)]
    [InlineData("Shield", -5)]
    [InlineData("Unknown spell", 100)]
    public void InvalidPaidProjectIsRejectedBeforeWritingASave(string subject, int fee)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => GameSession.New(Save, research: new(1000, new(subject, fee))));
        Assert.False(File.Exists(Save));
    }

    [Fact]
    public async Task EarlierFreeResearchSaveResumesWithZeroCost()
    {
        var game = await Recruit("scholar", new(1000), seed: 6520);
        game = await Homeward(game, "scholar", 0, random: 5, book: 2250);
        await game.CommitAsync(new Pass(2));
        var json = JsonNode.Parse(File.ReadAllText(Save))!;
        json["save_version"] = 11;
        json["rules_version"] = "journal-recovery-1";
        json["content_version"] = "quarry-fixtures-7";
        var state = json["state"]!.AsObject();
        state.Remove("holy_water");
        state.Remove("pending_research");
        state["research_conditions"]!.AsObject().Remove("paid_project");
        state["research"]![0]!["period"]!.AsObject().Remove("cost_silver");
        File.WriteAllText(Save, json.ToJsonString());

        game = GameSession.Load(Save);
        for (int tick = 3; tick < 31; tick++) await game.CommitAsync(new Pass(tick));
        var wizard = GameSession.Load(Save).GetView().Roster.Single();
        var period = Assert.Single(wizard.Research);
        Assert.Equal((ResearchStatus.Learned, 0), (period.Status, period.CostSilver));
        Assert.Contains(period.Subject, wizard.Person.Spellbook);
        Assert.Equal(0L, wizard.PersonalSilver);
    }

    [Theory]
    [InlineData(900, 100, 6520, 7, true)]
    [InlineData(900, 100, 400, 6, false)]
    [InlineData(1000, 0, 127, 8, true)]
    [InlineData(999, 0, 1212, 7, false)]
    [InlineData(0, 0, 834, 14, false)]
    [InlineData(0, 0, 6520, 15, true)]
    public async Task WizardResearchResolvesAtTheEndOfHerOwnCommitment(
        int startingLibrary, int recoveredBook, int seed, int days, bool learns)
    {
        // Each campaign gives a private total of 8. The separate planning stream
        // selects the commitment. Seed 6520 runs both examples with the same Wizard.
        var game = await Recruit("scholar", startingLibrary == 0 ? null : new(startingLibrary), seed: (ulong)seed);
        var originalBook = game.GetView().Roster.Single().Person.Spellbook;
        Assert.Equal(2, originalBook.Distinct().Count());
        game = await Homeward(game, "scholar", 2250 - recoveredBook, 5, book: recoveredBook);
        var arrival = (await game.CommitAsync(new Pass(2))).View;
        string subject = arrival.Library.Single().Reports.Single().Settlement.Awards.Single().ResearchSubject!;
        var scholar = arrival.Roster.Single();
        var period = Assert.Single(scholar.Research);
        Assert.Equal((subject, days, 3, ResearchStatus.InProgress), (period.Subject, period.CommittedDays, period.StartTick, period.Status));
        Assert.DoesNotContain(subject, originalBook);
        Assert.Equal(originalBook.ToArray(), scholar.Person.Spellbook.ToArray());
        Assert.Equal(startingLibrary + recoveredBook, arrival.ResearchLibrarySilver);
        var savedAttempt = JsonNode.Parse(File.ReadAllText(Save))!["state"]!["research"]![0]!;
        Assert.Equal(arrival.ResearchLibrarySilver >= 1000 ? 7 : 15, savedAttempt["required_days"]!.GetValue<int>());
        Assert.DoesNotContain("RequiredDays", JsonSerializer.Serialize(arrival), StringComparison.OrdinalIgnoreCase);
        int end = 3 + days * 4;
        for (int tick = 3; tick < end - 1; tick++)
        {
            await game.CommitAsync(new Pass(tick));
            Assert.Equal(ResearchStatus.InProgress, game.GetView().Roster.Single().Research.Single().Status);
            Assert.DoesNotContain(subject, game.GetView().Roster.Single().Person.Spellbook);
        }
        string branchPath = Path.Combine(directory.FullName, "research-replay.json");
        await game.SaveCopyAsync(branchPath);
        foreach (var branch in new[] { game, GameSession.Load(branchPath) })
        {
            var result = (await branch.CommitAsync(new Pass(end - 1))).View;
            var hire = result.Roster.Single();
            var finished = hire.Research.Single();
            Assert.Equal(end, finished.EndTick);
            Assert.Equal(learns ? ResearchStatus.Learned : ResearchStatus.TooShort, finished.Status);
            Assert.Equal(learns ? originalBook.Add(subject).ToArray() : originalBook.ToArray(), hire.Person.Spellbook.ToArray());
            Assert.Equal(scholar.PersonalSilver, hire.PersonalSilver);
            Assert.Equal(arrival.TreasurySilver, result.TreasurySilver);
            var following = (await branch.CommitAsync(new Pass(end))).View.Roster.Single();
            Assert.Equal(hire.Person.Spellbook.ToArray(), following.Person.Spellbook.ToArray());
            if (!learns)
            {
                Assert.Equal(2, following.Research.Length);
                var retry = following.Research.Last();
                Assert.Equal((subject, end + 1, ResearchStatus.InProgress), (retry.Subject, retry.StartTick, retry.Status));
            }
        }
        Assert.Equal(File.ReadAllBytes(Save), File.ReadAllBytes(branchPath));
        Assert.Equal(learns, GameSession.Load(Save).GetView().Roster.Single().Person.Spellbook.Contains(subject));
    }

    [Theory]
    [InlineData(5, "Faerie Fire")]
    [InlineData(6, "Spider Climb")]
    public async Task WizardStartsHerUnknownSubjectWithTheRecoveredLibrary(int tripSeed, string expected)
    {
        var game = await Recruit("scholar", seed: 4);
        game = await Homeward(game, "scholar", 1250, (ulong)tripSeed, book: 1000);
        var arrival = (await game.CommitAsync(new Pass(2))).View;
        Assert.Equal(expected, arrival.Library.Single().Reports.Single().Settlement.Awards.Single().ResearchSubject);
        var scholar = arrival.Roster.Single();
        Assert.Equal(new[] { "Identify", "Sleep" }, scholar.Person.Spellbook.ToArray());
        var period = Assert.Single(scholar.Research);
        Assert.Equal((expected, 3, 5), (period.Subject, period.StartTick, period.CommittedDays));
        Assert.Equal(1000, arrival.ResearchLibrarySilver);
        Assert.Equal(period, Assert.Single(GameSession.Load(Save).GetView().Roster.Single().Research));
    }

    [Fact]
    public async Task DispatchInterruptsFreeResearchAndTheNextAttemptStartsFresh()
    {
        var game = await Recruit("scholar", new(1000), seed: 6520);
        game = await Homeward(game, "scholar", 2250, 5);
        var arrival = (await game.CommitAsync(new Pass(2))).View;
        string subject = arrival.Roster.Single().Research.Single().Subject;
        var rejected = await game.CommitAsync(new CommitResearchPeriod(3, "scholar", 7));
        Assert.False(rejected.Committed);
        for (int tick = 3; tick < 15; tick++) await game.CommitAsync(new Pass(tick));
        Assert.Equal(12, Assert.Single(game.PreviewParty(new(["scholar"], [])).ResearchInterruptions).WatchesLost);
        Assert.Equal(ResearchStatus.InProgress, game.GetView().Roster.Single().Research.Single().Status);
        game = await Homeward(game, "scholar", 1, 5);
        var interrupted = Assert.Single(game.GetView().Roster.Single().Research);
        Assert.Equal((ResearchStatus.Interrupted, (int?)15), (interrupted.Status, interrupted.EndTick));
        Assert.False((await game.CommitAsync(new CommitResearchPeriod(16, "scholar", 20))).Committed);
        var returned = (await game.CommitAsync(new Pass(16))).View.Roster.Single();
        Assert.Equal(2, returned.Research.Length);
        var resumed = returned.Research.Last();
        Assert.Equal((subject, 17, 7), (resumed.Subject, resumed.StartTick, resumed.CommittedDays));
        for (int tick = 17; tick < 45; tick++) await game.CommitAsync(new Pass(tick));
        var final = GameSession.Load(Save).GetView().Roster.Single();
        Assert.Equal(ResearchStatus.Learned, final.Research.Last().Status);
        Assert.Contains(subject, final.Person.Spellbook);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task VersionFiveGrantsResumeWithoutRewritingCommittedPeriods(bool alreadyStudying)
    {
        var game = await Recruit("scholar", new(1000), seed: 6520);
        game = await Homeward(game, "scholar", 2250, 5);
        var arrival = (await game.CommitAsync(new Pass(2))).View;
        string subject = arrival.Roster.Single().Research.Single().Subject;
        var json = JsonNode.Parse(File.ReadAllText(Save))!;
        json["save_version"] = 5;
        json["rules_version"] = "wizard-research-1";
        json["content_version"] = "quarry-fixtures-4";
        var state = json["state"]!.AsObject();
        state.Remove("research_plan_random");
        state["research_conditions"]!["committed_days"] = alreadyStudying ? 8 : null;
        if (alreadyStudying) state["research"]![0]!["period"]!["committed_days"] = 8;
        else
        {
            state["research"]!.AsArray().Clear();
            state["research_random"] = null;
        }
        File.WriteAllText(Save, json.ToJsonString());

        game = GameSession.Load(Save);
        var overrideAttempt = await game.CommitAsync(new CommitResearchPeriod(3, "scholar", 20));
        Assert.False(overrideAttempt.Committed);
        var next = (await game.CommitAsync(new Pass(3))).View;
        var study = next.Roster.Single().Research.Single();
        Assert.Equal((subject, alreadyStudying ? 3 : 4, alreadyStudying ? 8 : 7),
            (study.Subject, study.StartTick, study.CommittedDays));
        int end = study.StartTick + 4 * study.CommittedDays;
        for (int tick = 4; tick < end; tick++) await game.CommitAsync(new Pass(tick));
        Assert.Contains(subject, GameSession.Load(Save).GetView().Roster.Single().Person.Spellbook);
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
        Assert.Equal(24, JsonNode.Parse(File.ReadAllText(Save))!["save_version"]!.GetValue<int>());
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
