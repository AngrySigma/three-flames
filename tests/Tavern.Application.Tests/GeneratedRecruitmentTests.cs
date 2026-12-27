using System;
using System.Collections.Immutable;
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

public sealed class GeneratedRecruitmentTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("generated-recruitment-");
    private string Save => Path.Combine(directory.FullName, "town.json");
    private string Copy => Path.Combine(directory.FullName, "copy.json");
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    [Fact]
    public async Task ThirdPortraitsUseSupportedVariantsAndStaminaIsRolledPerIdentity()
    {
        var game = GameSession.New(Save, seed: 4, generatedRecruitment: true);
        await Commit(game, new StartRecruitment(0), TownOutcome.SearchStarted);
        var template = game.GetView().Applicants.First(a => a.Person.Class == "Fighter").Person;
        var rolls = Enumerable.Range(1, 12).Select(n => Condition.Initial(
            template with { Id = GeneratedRecruitment.CohortId(template.Id, n) }, 4, generatedRecruitment: true).Stamina).ToArray();
        Assert.True(rolls.Distinct().Count() > 1);
        Assert.Equal(rolls[0], GameSession.Load(Save).GetView().Applicants
            .Single(a => a.Person.Id == template.Id).StartingCondition!.Stamina);
        Assert.Equal(2, GeneratedRecruitment.PortraitCount(HireKind.Infantry, RecruitPortraitVariant.Female));
        Assert.Equal(3, GeneratedRecruitment.PortraitCount(HireKind.Marksman, RecruitPortraitVariant.Female));
        Assert.Equal(3, GeneratedRecruitment.PortraitCount(HireKind.Polearm, RecruitPortraitVariant.Female));
        for (int tick = 0; tick < 12; tick++)
        {
            if (game.GetView().Applicants.Any(a => a.Person.PortraitIndex == 3)) break;
            await Commit(game, new FinishRecruitment(tick), TownOutcome.SearchFinished);
            await Commit(game, new StartRecruitment(tick + 1), TownOutcome.SearchStarted);
        }
        Assert.Contains(GameSession.Load(Save).GetView().Applicants, a =>
            a.Person.PortraitIndex == 3 && a.Person.PortraitVariant == RecruitPortraitVariant.Female);
    }

    [Fact]
    public void AllClassRankingsAndBothDrawsMatchTheDesignTable()
    {
        // Each row follows the CSV's second- and third-ability order for one highest ability.
        string[] table =
        [
            "MF FM FM MF CF FC FC CF FS FS FS FS FC FC FC FC FS CF FS FC",
            "MS MS MF MS MC MS MC MC MS MS MS MS MF MF MF MS MS MS MS MS",
            "CF CF CF CF CM CM CM CM CF CS CF CS CF CF CF CF CS CS CS CS",
            "FS FS FS FS SF SM SF SM FS SF FS SF FS FS FS FS SF SF SF SF",
            "FC FC FC FC FM FC FM FC FC CF FC CF FS FS FC FS FC FC CF FC",
            "SC CS SF CF SM SC SM SC CS CS CS CS SF SF SC SF CF CS CF FC"
        ];
        var abilities = Enum.GetValues<RecruitAbility>();
        foreach (var first in abilities)
        {
            var actual = from second in abilities where first != second
                         from third in abilities where third != first && third != second
                         select ImmutableArray.Create(first, second, third);
            var choices = actual.Select(ranking =>
            {
                var (preferred, alternative) = GeneratedRecruitment.ClassesFor(ranking[0], ranking[1], ranking[2]);
                Assert.All(new[] { 1, 2, 3 }, draw => Assert.Equal(preferred, GeneratedRecruitment.DrawClass(ranking, draw)));
                Assert.Equal(alternative, GeneratedRecruitment.DrawClass(ranking, 4));
                return string.Concat(preferred[0], alternative[0]);
            });
            Assert.Equal(table[(int)first].Split(' '), choices);
        }

        CheckTies(new(10, 10, 10, 10, 10, 10), 120, 140, 260);
        CheckTies(new(15, 13, 13, 13, 11, 10), 6, 3700, 4300);

        static void CheckTies(AbilityScores raw, int possible, int minimum, int maximum)
        {
            var dice = new Dice(640);
            var orders = Enumerable.Range(0, 24000)
                .Select(_ => string.Join("/", GeneratedRecruitment.Rank(raw, ref dice))).GroupBy(order => order).ToArray();
            Assert.Equal(possible, orders.Length);
            Assert.All(orders, order => Assert.InRange(order.Count(), minimum, maximum));
            if (possible == 6) Assert.All(orders, order => Assert.StartsWith("Strength/", order.Key));
        }
    }

    [Fact]
    public async Task LocalAndTravellerIdentitiesKeepTheirPortraitSelectionThroughReload()
    {
        var local = GameSession.New(Save, seed: 107, generatedRecruitment: true);
        await Commit(local, new StartRecruitment(0), TownOutcome.SearchStarted);
        var people = local.GetView().Applicants.Select(a => a.Person).ToArray();
        var surnames = people.Where(a => a.OriginId == "wipptal").Select(a => a.Name.Split(' ')[^1]).ToArray();
        Assert.True(surnames.Length >= 2);
        Assert.Equal(surnames.Length, surnames.Distinct().Count());
        Assert.All(people, person => Assert.InRange(person.PortraitIndex!.Value, 1,
            GeneratedRecruitment.PortraitCount(person.Kind, person.PortraitVariant!.Value)));
        Assert.All(people.Where(a => a.Kind is HireKind.Labourer or HireKind.Linkboy),
            person => Assert.Equal(RecruitPortraitVariant.Male, person.PortraitVariant));
        Assert.DoesNotContain(people, person => person.Name == "Elsbeth Leitner");
        Assert.Equal(JsonSerializer.Serialize(people, Json),
            JsonSerializer.Serialize(GameSession.Load(Save).GetView().Applicants.Select(a => a.Person).ToArray(), Json));

        var travel = GameSession.New(Copy, seed: 8, generatedRecruitment: true);
        await Commit(travel, new StartRecruitment(0), TownOutcome.SearchStarted);
        var traveller = Assert.Single(travel.GetView().Applicants.Where(a => a.Person.OriginId != "wipptal")).Person;
        Assert.Equal(("recruit-3", "Albert Gudenrath", "lower-elbe", RecruitPortraitVariant.Male, 1),
            (traveller.Id, traveller.Name, traveller.OriginId, traveller.PortraitVariant, traveller.PortraitIndex));
        await Commit(travel, new FinishRecruitment(0), TownOutcome.SearchFinished);
        await Commit(travel, new StartRecruitment(1), TownOutcome.SearchStarted);
        Assert.All(GameSession.Load(Copy).GetView().Applicants, candidate => Assert.EndsWith("@2", candidate.Person.Id));
    }

    [Fact]
    public async Task StandingContractLocksRefusalAndImprovedFirstOfferSecuresSameProfile()
    {
        var game = GameSession.New(Save, seed: 21, generatedRecruitment: true);
        var standing = game.GetView().StandingApplicants;
        Assert.Equal(new[] { HireKind.Infantry, HireKind.Marksman, HireKind.Polearm }, standing.Select(a => a.Person.Kind));
        Assert.Equal(new int?[] { 19, 30, 25 }, standing.Select(a => a.StandardOffer.PrepaidWeekSechser));
        Assert.Equal(new int?[] { 29, 45, 38 }, standing.Select(a => a.ImprovedOffer.PrepaidWeekSechser));
        Assert.All(standing, candidate =>
        {
            var person = candidate.Person;
            Assert.Equal(("Warrior", 0, 0, 0), (person.Class, person.Level, person.WeaponSkill, person.BallisticSkill));
            Assert.Equal(new SavingThrows(16, 16, 16, 15, 18), person.BaseSavingThrows);
            Assert.Equal(new Condition(7, 7, 0, 0, true), candidate.StartingCondition);
            Assert.Equal(0.2m, candidate.StandardOffer.Pay.Shares);
        });
        Assert.False((await game.CommitAsync(new Offer(0, "infantry", OfferTerms.Standard))).Committed);

        await Commit(game, new StartRecruitment(0), TownOutcome.SearchStarted);
        string profiles = JsonSerializer.Serialize(game.GetView().Applicants, Json);
        game = GameSession.Load(Save);
        Assert.Equal(profiles, JsonSerializer.Serialize(game.GetView().Applicants, Json));
        Assert.Equal(4, game.GetView().Applicants.Count(a => a.Person.Kind == HireKind.Adventurer));
        Assert.Contains(game.GetView().Applicants, a => a.Person.Kind == HireKind.Linkboy && a.StandardOffer.PrepaidWeekSechser == 8);
        Assert.Contains(game.GetView().Applicants, a => a.Person.Kind == HireKind.Labourer && a.StandardOffer.PrepaidWeekSechser == 10);
        await Commit(game, new Offer(0, "recruit-1", OfferTerms.Standard), TownOutcome.Hired);
        await Commit(game, new FinishRecruitment(0), TownOutcome.SearchFinished);

        var candidate = game.GetView().StandingApplicants.First();
        Assert.Equal(HireKind.Infantry, candidate.Person.Kind);
        string candidateId = candidate.Person.Id;
        Assert.DoesNotContain(standing, a => a.Person.Id == candidateId);
        var standard = new Offer(1, candidateId, OfferTerms.Standard) { EmployerId = "recruit-1" };
        await game.SaveCopyAsync(Copy);
        await Commit(game, standard, TownOutcome.Refused);
        var refused = Read(Save).Negotiations[candidateId];
        Assert.Equal(10, refused.AcceptanceRoll);
        Assert.Equal(11, refused.MoraleRoll);
        game = GameSession.Load(Save);
        Assert.True(game.GetView().StandingApplicants[0].OfferClosed);
        Assert.False((await game.CommitAsync(standard)).Committed);
        Assert.False((await game.CommitAsync(standard with { Terms = OfferTerms.Improved })).Committed);
        await Commit(game, new Pass(1), TownOutcome.Passed);
        Assert.DoesNotContain(GameSession.Load(Save).GetView().StandingApplicants, a => a.Person.Id == candidateId);
        game = GameSession.Load(Copy);
        await game.SaveCopyAsync(Save);
        game = GameSession.Load(Save);
        var improved = await Commit(game, standard with { Terms = OfferTerms.Improved }, TownOutcome.Hired);
        Assert.Equal((1, 441L), (improved.View.Time.Tick, improved.View.TreasurySilver));
        var hire = improved.View.Roster.Single(h => h.Person.Id == candidateId);
        Assert.Equal(("recruit-1", 29L, 29), (hire.EmployerId, hire.WagesPaid, hire.PaidThroughTick));
        Assert.Equal(refused.MoraleRoll, Read(Save).Negotiations[candidateId].MoraleRoll);
        Assert.Equal(JsonSerializer.Serialize(candidate.Person, Json), JsonSerializer.Serialize(hire.Person, Json));
        Assert.DoesNotContain(improved.View.StandingApplicants, a => a.Person.Id == candidateId);
        Assert.False((await game.CommitAsync(standard)).Committed);
        Assert.Null(game.PreviewParty(new(["recruit-1", candidateId], []), SmallSite.Id).Error);
        var reloaded = GameSession.Load(Save);
        Assert.Equal(JsonSerializer.Serialize(improved.View, Json), JsonSerializer.Serialize(reloaded.GetView(), Json));

        await reloaded.SaveCopyAsync(Copy);
        var newSearch = GameSession.Load(Copy);
        await Commit(newSearch, new StartRecruitment(1), TownOutcome.SearchStarted);
        Assert.All(newSearch.GetView().Applicants, candidate => Assert.EndsWith("@2", candidate.Person.Id));

        var draft = new PartyDraft(["recruit-1", candidateId], ["torch"]);
        var prepared = reloaded.PreviewParty(draft, SmallSite.Id).Party!;
        var assignment = Assert.Single(prepared.EmployerGroups);
        Assert.Equal("recruit-1", assignment.EmployerId);
        Assert.Equal(candidateId, Assert.Single(assignment.RetainerIds));
        await Commit(reloaded, new StartExpeditionPreparation(1), TownOutcome.PreparationStarted);
        await Commit(reloaded, new Dispatch(1, draft, SmallSite.Id, ExpeditionOrder.Explore), TownOutcome.Dispatched);
        reloaded = GameSession.Load(Save);
        for (int tick = 2; tick < 7 && reloaded.GetView().Library.Single().Reports.IsEmpty; tick++)
            await Commit(reloaded, new Pass(tick), TownOutcome.Passed);
        var report = Assert.Single(reloaded.GetView().Library.Single().Reports);
        Assert.Equal(0, report.Returned.Single(member => member.Id == candidateId).Health.MaxStamina);
        Assert.Equal(0, report.Settlement.Awards.Single(award => award.Id == candidateId).LevelAfter);
    }

    [Fact]
    public async Task AdvertisingPaysOnceAndOnlyAddsMatchingPeopleWithoutChangingTheBaseList()
    {
        foreach (var target in GeneratedRecruitment.Targets.Append(GeneratedRecruitment.AnyClass))
        {
            var ordinary = GameSession.NewBundledCampaign(seed: 4);
            var paid = GameSession.NewBundledCampaign(Save, seed: 4);
            var call = new StartRecruitment(0, target);
            var baseList = (await Commit(ordinary, call, TownOutcome.SearchStarted)).View.Applicants;
            var advertised = call with { Advertise = true };
            Assert.Null(paid.Validate(advertised));
            Assert.Equal(500, paid.GetView().TreasurySilver);
            var result = (await Commit(paid, advertised, TownOutcome.SearchStarted)).View;
            Assert.Equal(490, result.TreasurySilver);
            Assert.Contains("10 Sechser", result.Notices.Single().Text);
            Assert.InRange(result.Applicants.Length, baseList.Length, baseList.Length + 1);
            Assert.Equal(JsonSerializer.Serialize(baseList, Json), JsonSerializer.Serialize(result.Applicants.Take(baseList.Length), Json));
            Assert.All(result.Applicants, candidate =>
            {
                if (target == GeneratedRecruitment.AnyClass) Assert.Equal(HireKind.Adventurer, candidate.Person.Kind);
                else Assert.Equal(target, candidate.Person.Kind == HireKind.Adventurer ?
                    candidate.Person.Class : candidate.Person.Kind.ToString());
            });
            var loaded = GameSession.Load(Save);
            Assert.Equal(JsonSerializer.Serialize(result.Applicants, Json), JsonSerializer.Serialize(loaded.GetView().Applicants, Json));
            Assert.False((await loaded.CommitAsync(advertised)).Committed);
            var closed = (await Commit(loaded, new FinishRecruitment(0), TownOutcome.SearchFinished)).View;
            Assert.Equal((1, 490L), (closed.Time.Tick, closed.TreasurySilver));
        }
    }

    [Fact]
    public async Task EmployerSurvivesReloadAndBindsOffersOnlyThroughTheRecruitmentWatch()
    {
        var game = GameSession.New(Save, seed: 21, generatedRecruitment: true);
        const string employer = "recruit-1";
        var hire = new StartRecruitment(1, "Infantry") { EmployerId = employer, Advertise = true };
        Assert.NotNull(game.Validate(hire with { ExpectedTick = 0 }));
        await Commit(game, new StartRecruitment(0), TownOutcome.SearchStarted);
        await Commit(game, new Offer(0, employer, OfferTerms.Standard), TownOutcome.Hired);
        await Commit(game, new FinishRecruitment(0), TownOutcome.SearchFinished);
        Assert.NotNull(game.Validate(hire with { Target = "Fighter" }));
        Assert.NotNull(game.Validate(hire with { Target = null }));
        await Commit(game, hire, TownOutcome.SearchStarted);
        game = GameSession.Load(Save);
        Assert.Equal(employer, game.GetView().RecruitmentEmployerId);
        var recruit = game.GetView().Applicants.First().Person.Id;
        var offer = new Offer(1, recruit, OfferTerms.Improved);
        Assert.NotNull(game.Validate(offer with { EmployerId = "someone-else" }));
        Assert.Null(game.Validate(offer));
        await Commit(game, offer, TownOutcome.Hired);
        Assert.Equal(employer, GameSession.Load(Save).GetView().Roster.Single(h => h.Person.Id == recruit).EmployerId);
        await Commit(game, new FinishRecruitment(1), TownOutcome.SearchFinished);
        Assert.Null(GameSession.Load(Save).GetView().RecruitmentEmployerId);
    }

    [Fact]
    public async Task AdvertisingCanMissAndCannotOverdrawTheCallBudget()
    {
        var game = GameSession.NewBundledCampaign(Save, seed: 4);
        var call = new StartRecruitment(0, "Fighter");
        Write(Read(Save) with { TownCostsKreuzer = 493 * 60 });
        game = GameSession.Load(Save);
        Assert.Null(game.Validate(call));
        Assert.False((await game.CommitAsync(call with { Advertise = true })).Committed);
        Assert.Equal(7, game.GetView().TreasurySilver);
        var state = Read(Save);
        var counts = Enumerable.Range(1, 40).Select(seed => (state with { CampaignSeed = (ulong)seed })
            .OpenRecruitment("Fighter", advertise: true).SearchApplicants().Length).Distinct().Order().ToArray();
        Assert.Equal(new[] { 4, 5 }, counts);
    }

    [Fact]
    public async Task PaidCallsTargetEveryRoleAndReplayExactly()
    {
        foreach (string role in GeneratedRecruitment.Targets)
        {
            var game = GameSession.NewBundledCampaign(Save, seed: 11);
            var call = new StartRecruitment(0, role);
            await Commit(game, call, TownOutcome.SearchStarted);
            var candidates = game.GetView().Applicants;
            Assert.NotEmpty(candidates);
            Assert.All(candidates, a => Assert.Equal(role,
                a.Person.Kind == HireKind.Adventurer ? a.Person.Class : a.Person.Kind.ToString()));
            var profiles = JsonSerializer.Serialize(candidates, Json);
            Assert.Equal(profiles, JsonSerializer.Serialize(GameSession.Load(Save).GetView().Applicants, Json));
            var replay = GameSession.NewBundledCampaign(seed: 11);
            await Commit(replay, call, TownOutcome.SearchStarted);
            Assert.Equal(profiles, JsonSerializer.Serialize(replay.GetView().Applicants, Json));
        }
    }

    [Fact]
    public async Task FourEmployerPlacesDispatchAndIdleContractsWaitForRenewalAfterInclusiveCoverage()
    {
        var initial = GameSession.New(Save, seed: 21, generatedRecruitment: true);
        string[] ids = ["fighter", "specialist", "scholar", "cleric", "infantry", "marksman", "polearm", "linkboy"];
        var people = TownFixtures.ForSearch(1, 21).Where(a => ids.Contains(a.Id))
            .Select(a => a with { Abilities = a.Abilities with { Leadership = 10 } })
            .Concat(initial.GetView().StandingApplicants.Select(candidate => candidate.Person));
        var state = Read(Save) with
        {
            Tick = 27,
            ApplicantProfiles = people.ToImmutableSortedDictionary(p => p.Id, p => p, StringComparer.Ordinal),
            RetainerAssignments = [new("infantry", "fighter"), new("marksman", "specialist"),
                new("polearm", "scholar"), new("linkboy", "cleric")]
        };
        foreach (string id in ids)
        {
            var pay = Hiring.Quote(state, state.Applicant(id)!, OfferTerms.Standard).Pay;
            state = state with { Negotiations = state.Negotiations.Add(id, new(14, 11, OfferTerms.Standard) { Pay = pay }) };
            state = PlaytestEconomy.PayWeek(state, id, 0);
        }
        Write(state);
        var game = GameSession.Load(Save);
        Assert.NotNull(game.PreviewParty(new(["scholar", "infantry"], []), SmallSite.Id).Error);
        Assert.NotNull(game.Validate(new AssignRetainer(27, "polearm", "fighter")));
        await Commit(game, new AssignRetainer(27, "polearm", "scholar"), TownOutcome.RetainerAssigned);

        var draft = new PartyDraft([.. ids], []);
        var preview = game.PreviewParty(draft, SmallSite.Id);
        Assert.Equal(8, preview.Party!.Formation.Length);
        Assert.Equal(4, preview.Party.EmployerGroups.Length);
        Assert.All(preview.Party.EmployerGroups, group =>
        {
            Assert.Equal(1, group.Allowance);
            Assert.Single(group.RetainerIds);
        });
        Assert.Equal(ids.Order(StringComparer.Ordinal), preview.ContractExtensions.Select(e => e.MemberId).Order(StringComparer.Ordinal));

        await game.SaveCopyAsync(Copy);
        var dispatch = GameSession.Load(Copy);
        await Commit(dispatch, new StartExpeditionPreparation(27), TownOutcome.PreparationStarted);
        var departed = await Commit(dispatch, new Dispatch(27, draft, SmallSite.Id, ExpeditionOrder.Explore), TownOutcome.Dispatched);
        Assert.All(departed.View.Roster, hire => Assert.Equal(56, hire.PaidThroughTick));

        foreach (int tick in new[] { 27, 28 })
        {
            var idle = await Commit(game, new Pass(tick), TownOutcome.Passed);
            Assert.Equal(tick == 27 ? 0 : ids.Length, idle.View.ContractsDue.Length);
            foreach (var due in idle.View.ContractsDue)
            {
                Assert.False(due.Overrun);
                idle = await Commit(game, new ResolveContract(tick + 1, due.MemberId, true), TownOutcome.ContractRenewed);
            }
            foreach (var retainer in idle.View.Roster.Where(hire => Retainers.IsRetainer(hire.Person)))
            {
                Assert.Equal(tick == 27 ? 28 : 56, retainer.PaidThroughTick);
                Assert.Equal(PlaytestEconomy.WeeklyPay(retainer.Person, OfferTerms.Standard) * (tick - 26), retainer.WagesPaid);
            }
        }
    }

    [Theory]
    [InlineData(560, false)]
    [InlineData(52000, false)]
    [InlineData(560, true)]
    public async Task MixedReturnPaysSharesWithoutAdvancingWarriorsAndSettlesTheirLateWeek(int silver, bool late)
    {
        var initial = GameSession.New(Save, seed: 21, generatedRecruitment: true);
        string[] ids = ["fighter", "specialist", "infantry", "marksman", "polearm", "linkboy"];
        var people = TownFixtures.ForSearch(1, 21).Where(a => a.Id is "fighter" or "specialist" or "linkboy")
            .Select(a => a.Kind == HireKind.Adventurer ? a with { Abilities = a.Abilities with { Leadership = 13 } } : a)
            .Concat(initial.GetView().StandingApplicants.Select(candidate => candidate.Person));
        var state = Read(Save) with
        {
            Tick = 4,
            ApplicantProfiles = people.ToImmutableSortedDictionary(p => p.Id, p => p, StringComparer.Ordinal),
            RetainerAssignments =
            [
                new("infantry", "fighter"), new("marksman", "fighter"),
                new("polearm", "specialist"), new("linkboy", "specialist")
            ]
        };
        foreach (string id in ids)
        {
            var pay = Hiring.Quote(state, state.Applicant(id)!, OfferTerms.Standard).Pay;
            state = state with { Negotiations = state.Negotiations.Add(id, new(14, 11, OfferTerms.Standard) { Pay = pay }) };
            state = PlaytestEconomy.PayWeek(state, id, late ? 0 : 4);
        }
        Assert.Equal(368, state.TreasurySilver());
        var party = PartyPreparation.Preview(state, new([.. ids], [])).Party!;
        var trip = Expedition.Start(state, party, ExpeditionOrder.BringEveryoneBack);
        var group = trip.Main! with { Activity = Activity.HomewardRoad, WatchesLeft = 1 };
        var carrier = group.Members.First(m => m.Id == "fighter");
        group = group with { Members = group.Members.Replace(carrier,
            carrier with { Loot = [new("mixed-coins", LootKind.Coins, silver)] }),
            Victories = silver < 1000 ? [new("wolves", [.. ids.Take(5)], [5, 2, 0])] : [] };
        Write(state with { Tick = late ? 28 : 8, Expeditions = [trip with { Main = group }] });
        var game = GameSession.Load(Save);
        await game.SaveCopyAsync(Copy);
        foreach (var branch in new[] { game, GameSession.Load(Copy) })
        {
            int tick = branch.GetView().Time.Tick;
            var arrived = await Commit(branch, new Pass(tick), TownOutcome.Passed);
            var receipt = arrived.View.Library.Single().Reports.Single().Settlement;
            var awards = receipt.Awards.ToDictionary(a => a.Id, StringComparer.Ordinal);
            Assert.Equal(late ? ids.Length : 0, arrived.View.ContractsDue.Length);
            foreach (var due in arrived.View.ContractsDue)
            {
                Assert.True(due.Overrun);
                bool renew = due.MemberId != "linkboy";
                var choice = new ResolveContract(tick + 1, due.MemberId, renew);
                long before = arrived.View.TreasurySilver;
                Assert.NotNull((await branch.CommitAsync(choice)).Confirmation);
                Assert.Equal(before, branch.GetView().TreasurySilver);
                arrived = await Commit(branch, choice with { Confirmed = true },
                    renew ? TownOutcome.ContractRenewed : TownOutcome.ContractEnded);
                Assert.Equal(before - due.PriceSilver, arrived.View.TreasurySilver);
                Assert.False((await branch.CommitAsync(choice with { Confirmed = true })).Committed);
            }
            foreach (string id in ids.Skip(2).Take(3))
            {
                var award = awards[id];
                Assert.Equal(0, award.LevelAfter);
                Assert.Equal(0.2m, award.Shares);
                Assert.Equal(silver < 1000 ? (20, 43, 10, 53) : (1857, 4000, 0, 4000),
                    (award.Silver, award.TreasureXp, award.CombatXp, award.ExperienceAfter));
                var hire = arrived.View.Roster.Single(h => h.Person.Id == id);
                long baseWages = PlaytestEconomy.WeeklyPay(hire.Person, OfferTerms.Standard);
                Assert.Equal(baseWages * (late ? 2 : 1), hire.WagesPaid);
                Assert.Equal(new Condition(7, 7, 0, 0, true), hire.Condition);
            }
            Assert.Equal(0, awards["linkboy"].TreasureXp + awards["linkboy"].CombatXp + awards["linkboy"].Silver);
            if (silver < 1000)
            {
                Assert.Equal(300, receipt.TavernSilver);
                Assert.Equal((100, 216, 50), (awards["fighter"].Silver, awards["fighter"].TreasureXp, awards["fighter"].CombatXp));
                Assert.Equal((100, 215, 50), (awards["specialist"].Silver, awards["specialist"].TreasureXp, awards["specialist"].CombatXp));
            }
            else
            {
                Assert.Equal((2, 2000, 20000), (awards["fighter"].LevelAfter, awards["fighter"].ExperienceAfter, awards["fighter"].TreasureXp));
                Assert.Equal((2, 1500, 20000), (awards["specialist"].LevelAfter, awards["specialist"].ExperienceAfter, awards["specialist"].TreasureXp));
            }
        }
        Assert.Equal(File.ReadAllBytes(Save), File.ReadAllBytes(Copy));
        Assert.Equal(3, GameSession.Load(Save).GetView().Roster.Count(h => Retainers.IsMercenary(h.Person)));
    }

    private static async Task<CommandResult> Commit(GameSession session, TownCommand command, TownOutcome outcome)
    {
        var result = await session.CommitAsync(command);
        Assert.Equal(outcome, result.Outcome);
        return result;
    }

    private static TownState Read(string file) =>
        JsonNode.Parse(File.ReadAllText(file))!["state"]!.Deserialize<TownState>(Json)!;

    private void Write(TownState state)
    {
        var file = JsonNode.Parse(File.ReadAllText(Save))!;
        file["state"] = JsonSerializer.SerializeToNode(state, Json);
        File.WriteAllText(Save, file.ToJsonString());
    }

    public void Dispose() => directory.Delete(true);
}
