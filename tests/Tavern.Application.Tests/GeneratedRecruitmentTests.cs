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
    public async Task OrdinaryRecruitsKeepSixOrderedRollsAndIndependentSpecialistTraining()
    {
        var training = new System.Collections.Generic.HashSet<string>();
        for (ulong seed = 1; seed <= 16; seed++)
        {
            var game = GameSession.New(seed: seed, generatedRecruitment: true);
            await Commit(game, new StartRecruitment(0), TownOutcome.SearchStarted);
            var applicants = game.GetView().Applicants;
            Assert.All(applicants, candidate => Assert.InRange(candidate.Person.PortraitIndex!.Value, 1, 2));
            for (int slot = 0; slot < GeneratedRecruitment.ClassedApplicants; slot++)
            {
                var recruit = applicants[slot].Person;
                var dice = new Dice(seed ^ unchecked(0xD6E8FEB86659FD93UL + (ulong)(slot + 1) * 0xA0761D6478BD642FUL));
                int Score() => dice.Roll(6) + dice.Roll(6) + dice.Roll(6);
                Assert.Equal(new AbilityScores(Score(), Score(), Score(), Score(), Score(), Score()), recruit.Abilities);
                Assert.False(recruit.AuthoredPersona);
                if (recruit.Class != "Specialist") continue;
                Assert.Equal(4, recruit.SkillIncreases.Values.Sum());
                training.Add(string.Join(",", recruit.SkillIncreases));
            }
        }
        Assert.True(training.Count > 1);
    }

    [Fact]
    public async Task StaminaIsRolledPerIdentity()
    {
        var game = GameSession.New(Save, seed: 4, generatedRecruitment: true);
        await Commit(game, new StartRecruitment(0), TownOutcome.SearchStarted);
        var template = game.GetView().Applicants.First(a => a.Person.Class == "Fighter").Person;
        var rolls = Enumerable.Range(1, 12).Select(n => Condition.Initial(
            template with { Id = GeneratedRecruitment.CohortId(template.Id, n) }, 4, generatedRecruitment: true).Stamina).ToArray();
        Assert.True(rolls.Distinct().Count() > 1);
        Assert.Equal(rolls[0], GameSession.Load(Save).GetView().Applicants
            .Single(a => a.Person.Id == template.Id).StartingCondition!.Stamina);
    }

    [Theory]
    [InlineData("Fighter")]
    [InlineData("Cleric")]
    [InlineData("Specialist")]
    [InlineData("Magic-User")]
    [InlineData("Marksman")]
    [InlineData("Polearm")]
    public async Task NewHiresKeepSeededFacesAndLegacyOutfitsRoundTrip(string role)
    {
        // The same targeted call used to draw indices 1, 2 and 3 respectively.
        Assert.Equal(1, Assert.Single(Applicants(3, role, paid: true)).PortraitIndex);
        Assert.Equal(2, Assert.Single(Applicants(13, role, paid: true)).PortraitIndex);
        GameSession.New(Save, seed: 76, generatedRecruitment: true);
        var call = Read(Save).OpenRecruitment(role, advertise: true);
        var person = Assert.Single(call.SearchApplicants());
        Assert.Equal(RecruitPortraitVariant.Female, person.PortraitVariant);
        Assert.Equal(2, person.PortraitIndex);
        var legacy = person with { PortraitIndex = 3 };
        Write(call with { ApplicantProfiles = call.ApplicantProfiles.SetItem(person.Id, legacy) });
        var loaded = GameSession.Load(Save);
        await loaded.SaveCopyAsync(Copy);
        var after = Assert.Single(GameSession.Load(Copy).GetView().Applicants).Person;
        Assert.Equal(JsonSerializer.Serialize(legacy, Json), JsonSerializer.Serialize(after, Json));
    }

    [Theory]
    [InlineData("Infantry", 76, 3)]
    [InlineData("Fighter", 1, 3)]
    [InlineData("Cleric", 76, 4)]
    public void UnsupportedOutfitsRemainInvalid(string role, int seed, int index)
    {
        GameSession.New(Save, seed: (ulong)seed, generatedRecruitment: true);
        var call = Read(Save).OpenRecruitment(role, advertise: true);
        var person = Assert.Single(call.SearchApplicants()) with { PortraitIndex = index };
        Write(call with { ApplicantProfiles = call.ApplicantProfiles.SetItem(person.Id, person) });
        Assert.Throws<InvalidDataException>(() => GameSession.Load(Save));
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
        Assert.All(people, person => Assert.InRange(person.PortraitIndex!.Value, 1, 2));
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
    public async Task SearchedContractLocksRefusalAndImprovedFirstOfferSecuresSameProfile()
    {
        var game = GameSession.New(Save, seed: 21, generatedRecruitment: true);
        Assert.Empty(game.GetView().Applicants);
        Assert.False((await game.CommitAsync(new Offer(0, "infantry", OfferTerms.Standard))).Committed);

        await Commit(game, new StartRecruitment(0), TownOutcome.SearchStarted);
        string profiles = JsonSerializer.Serialize(game.GetView().Applicants, Json);
        game = GameSession.Load(Save);
        Assert.Equal(profiles, JsonSerializer.Serialize(game.GetView().Applicants, Json));
        Assert.Equal(4, game.GetView().Applicants.Count(a => a.Person.Kind == HireKind.Adventurer));
        Assert.Equal(4, game.GetView().Applicants.Length);
        await Commit(game, new Offer(0, "recruit-1", OfferTerms.Standard), TownOutcome.Hired);
        await Commit(game, new FinishRecruitment(0), TownOutcome.SearchFinished);

        Assert.Empty(game.GetView().Applicants);
        await Commit(game, new StartRecruitment(1, "Infantry") { EmployerId = "recruit-1" }, TownOutcome.SearchStarted);
        var candidate = Assert.Single(game.GetView().Applicants);
        Assert.Equal(HireKind.Infantry, candidate.Person.Kind);
        string candidateId = candidate.Person.Id;
        var standard = new Offer(1, candidateId, OfferTerms.Standard) { EmployerId = "recruit-1" };
        await game.SaveCopyAsync(Copy);
        await Commit(game, standard, TownOutcome.Refused);
        Assert.Empty(game.GetView().Notices);
        var refused = Read(Save).Negotiations[candidateId];
        Assert.Equal(10, refused.AcceptanceRoll);
        Assert.Equal(11, refused.MoraleRoll);
        game = GameSession.Load(Save);
        Assert.True(game.GetView().Applicants[0].OfferClosed);
        Assert.False((await game.CommitAsync(standard)).Committed);
        Assert.False((await game.CommitAsync(standard with { Terms = OfferTerms.Improved })).Committed);
        await Commit(game, new FinishRecruitment(1), TownOutcome.SearchFinished);
        Assert.Empty(GameSession.Load(Save).GetView().Applicants);
        game = GameSession.Load(Copy);
        await game.SaveCopyAsync(Save);
        game = GameSession.Load(Save);
        var improved = await Commit(game, standard with { Terms = OfferTerms.Improved }, TownOutcome.Hired);
        Assert.Equal((1, 86L), (improved.View.Time.Tick, improved.View.TreasurySilver));
        var hire = improved.View.Roster.Single(h => h.Person.Id == candidateId);
        Assert.Equal(("recruit-1", 29L, 29), (hire.EmployerId, hire.WagesPaid, hire.PaidThroughTick));
        Assert.Equal(refused.MoraleRoll, Read(Save).Negotiations[candidateId].MoraleRoll);
        Assert.Equal(JsonSerializer.Serialize(candidate.Person, Json), JsonSerializer.Serialize(hire.Person, Json));
        Assert.DoesNotContain(improved.View.Applicants, a => a.Person.Id == candidateId);
        Assert.False((await game.CommitAsync(standard)).Committed);
        Assert.Null(game.PreviewParty(new(["recruit-1", candidateId], []), SmallSite.Id).Error);
        var reloaded = GameSession.Load(Save);
        Assert.Equal(JsonSerializer.Serialize(improved.View, Json), JsonSerializer.Serialize(reloaded.GetView(), Json));

        await Commit(reloaded, new FinishRecruitment(1), TownOutcome.SearchFinished);
        await reloaded.SaveCopyAsync(Copy);
        var newSearch = GameSession.Load(Copy);
        await Commit(newSearch, new StartRecruitment(2), TownOutcome.SearchStarted);
        Assert.All(newSearch.GetView().Applicants, candidate => Assert.EndsWith("@3", candidate.Person.Id));

        var draft = new PartyDraft(["recruit-1", candidateId], ["torch"]);
        var prepared = reloaded.PreviewParty(draft, SmallSite.Id).Party!;
        var assignment = Assert.Single(prepared.EmployerGroups);
        Assert.Equal("recruit-1", assignment.EmployerId);
        Assert.Equal(candidateId, Assert.Single(assignment.RetainerIds));
        await Commit(reloaded, new StartExpeditionPreparation(2), TownOutcome.PreparationStarted);
        await Commit(reloaded, new Dispatch(2, draft, SmallSite.Id, ExpeditionOrder.Explore), TownOutcome.Dispatched);
        reloaded = GameSession.Load(Save);
        for (int tick = 3; tick < 8 && reloaded.GetView().Library.Single().Reports.IsEmpty; tick++)
            await Commit(reloaded, new Pass(tick), TownOutcome.Passed);
        var report = Assert.Single(reloaded.GetView().Library.Single().Reports);
        Assert.Equal(0, report.Returned.Single(member => member.Id == candidateId).Health.MaxStamina);
        Assert.Equal(0, report.Settlement.Awards.Single(award => award.Id == candidateId).LevelAfter);
    }

    [Fact]
    public async Task FailedSearchCostsOneWatchAndReloadDoesNotRerollOrChargeAgain()
    {
        var game = GameSession.NewBundledCampaign(Save, seed: 37);
        await game.AcknowledgeNoticeAsync("0:inn:inheritance");
        var search = new StartRecruitment(0, "Magic-User") { Advertise = true };
        Assert.Null(game.Validate(search));
        Assert.Equal(150, game.GetView().TreasurySilver);
        var view = (await Commit(game, search, TownOutcome.SearchStarted)).View;
        Assert.Empty(view.Applicants);
        Assert.True(view.EmptySearch);
        Assert.Equal("0:inn:inheritance", Assert.Single(view.Notices).Id);
        Assert.Null(view.BlockingNotice);
        var loaded = GameSession.Load(Save);
        Assert.True(loaded.GetView().EmptySearch);
        Assert.False((await loaded.CommitAsync(search)).Committed);
        var closed = (await Commit(loaded, new FinishRecruitment(0), TownOutcome.SearchFinished)).View;
        Assert.Equal((1, 125L), (closed.Time.Tick, closed.TreasurySilver));
        Assert.False(GameSession.Load(Save).GetView().OpeningRecruitment);
    }

    [Theory]
    [InlineData("Fighter", 4)]
    [InlineData("Specialist", 3)]
    [InlineData("Cleric", 2)]
    [InlineData("Magic-User", 1)]
    [InlineData("Infantry", 5)]
    [InlineData("Marksman", 4)]
    [InlineData("Polearm", 4)]
    [InlineData("Linkboy", 5)]
    [InlineData("Labourer", 5)]
    public void TargetedSearchChecksAllFacesAndExplodesOnlyOnOnes(string job, int threshold)
    {
        ulong[] seeds = [47, 1, 2, 6, 9, 12]; // First roll is 1 through 6. Seed 47 then rolls a 6.
        foreach (bool paid in new[] { false, true })
        {
            for (int face = 1; face <= 6; face++)
            {
                var people = Applicants(seeds[face - 1], job, paid);
                int hits = face > threshold + (paid ? 1 : 0) ? 0 : face == 1 && threshold > 1 ? 2 : 1;
                Assert.Equal(hits, people.Length);
                Assert.All(people, p => Assert.Equal(job, p.Kind == HireKind.Adventurer ? p.Class : p.Kind.ToString()));
            }
            var chain = Applicants(2844, job, paid); // 1, 1, 1, 6
            Assert.Equal(threshold == 1 ? 1 : 4, chain.Length);
            Assert.Equal(chain.Length, chain.Select(p => p.Id).Distinct().Count());
            Assert.Equal(chain.Length, chain.Select(p => p.Name).Distinct().Count());
        }
    }

    private static ImmutableArray<Adventurer> Applicants(ulong seed, string job, bool paid = false, int previous = 0) =>
        (TownState.New(seed) with { GeneratedRecruitmentEnabled = true, SearchNumber = previous })
            .OpenRecruitment(job, advertise: paid).SearchApplicants();

    [Fact]
    public void GeneralCallsHaveSeparatePoolsAndKeepRollingUntilAMiss()
    {
        const string classes = GeneratedRecruitment.AnyClass, jobs = GeneratedRecruitment.AnyOccupation;
        Assert.Equal(4, Applicants(4, classes).Length);
        // Second call on seed 4 rolls 2, 3, 6. Mercenaries skip the first check.
        Assert.Single(Applicants(4, classes, previous: 1));
        Assert.Equal(2, Applicants(4, classes, true, 1).Length);
        Assert.Equal(3, Applicants(4, jobs, previous: 1).Length);
        Assert.Equal(5, Applicants(28105, jobs).Length);
        Assert.Equal(6, Applicants(28105, jobs, true).Length);
        foreach (bool paid in new[] { false, true })
        foreach (string pool in new[] { classes, jobs })
        {
            var results = Enumerable.Range(1, 2400).Select(s => Applicants((ulong)s, pool, paid, 1)).ToArray();
            if (paid || pool == jobs) Assert.All(results, people => Assert.NotEmpty(people));
            else Assert.InRange(results.Count(p => p.IsEmpty), 330, 470);
            var expected = pool == jobs ? GeneratedRecruitment.Occupations : GeneratedRecruitment.CharacterClasses;
            var people = results.SelectMany(p => p).ToArray();
            var counts = people.GroupBy(p => p.Kind == HireKind.Adventurer ? p.Class : p.Kind.ToString())
                .ToDictionary(g => g.Key, g => g.Count());
            Assert.Equal(expected.Length, counts.Count);
            int total = expected.Sum(role => GeneratedRecruitment.Chance(role, paid));
            foreach (var role in expected)
            {
                double share = (double)GeneratedRecruitment.Chance(role, paid) / total;
                Assert.InRange((double)counts[role] / people.Length, share - .03, share + .03);
            }
        }
    }

    [Fact]
    public async Task EmptyOccupationSearchRetainsEmployerAndDoesNotCreateFreeApplicants()
    {
        var game = GameSession.New(Save, seed: 8, generatedRecruitment: true);
        await Commit(game, new StartRecruitment(0), TownOutcome.SearchStarted);
        await Commit(game, new Offer(0, "recruit-1", OfferTerms.Standard), TownOutcome.Hired);
        await Commit(game, new FinishRecruitment(0), TownOutcome.SearchFinished);
        var call = new StartRecruitment(1, "Marksman") { EmployerId = "recruit-1" };
        await Commit(game, call, TownOutcome.SearchStarted);
        game = GameSession.Load(Save);
        Assert.True(game.GetView().EmptySearch);
        Assert.Equal("recruit-1", game.GetView().RecruitmentEmployerId);
        await Commit(game, new FinishRecruitment(1), TownOutcome.SearchFinished);
        await Commit(game, new Pass(2), TownOutcome.Passed);
        Assert.Empty(game.GetView().Applicants);
        Assert.NotNull(game.Validate(new Offer(3, "marksman", OfferTerms.Standard) { EmployerId = "recruit-1" }));
        Assert.Equal(115L, game.GetView().TreasurySilver);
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
        Write(Read(Save) with { TownCostsKreuzer = 143 * 60 });
        game = GameSession.Load(Save);
        Assert.Null(game.Validate(call));
        Assert.False((await game.CommitAsync(call with { Advertise = true })).Committed);
        Assert.Equal(7, game.GetView().TreasurySilver);
        var state = Read(Save);
        var counts = Enumerable.Range(1, 40).Select(seed => (state with { CampaignSeed = (ulong)seed })
            .OpenRecruitment("Fighter", advertise: true).SearchApplicants().Length).Distinct().Order().ToArray();
        Assert.Contains(0, counts);
        Assert.Contains(1, counts);
        Assert.Contains(2, counts);
    }

    [Fact]
    public async Task EmployerIsRequiredAndAllOccupationSearchesReloadWithTheirTerms()
    {
        foreach (var (role, basic, better) in new[] { ("Infantry", 19, 29), ("Marksman", 30, 45),
                     ("Polearm", 25, 38), ("Linkboy", 8, 12), ("Labourer", 10, 15) })
        {
            var game = GameSession.New(Save, seed: 21, generatedRecruitment: true);
            Assert.NotNull(game.Validate(new StartRecruitment(0, role)));
            Assert.NotNull(game.Validate(new StartRecruitment(0) { Advertise = true }));
            await Commit(game, new StartRecruitment(0), TownOutcome.SearchStarted);
            await Commit(game, new Offer(0, "recruit-1", OfferTerms.Standard), TownOutcome.Hired);
            await Commit(game, new FinishRecruitment(0), TownOutcome.SearchFinished);
            var call = new StartRecruitment(1, role) { EmployerId = "recruit-1", Advertise = true };
            await Commit(game, call, TownOutcome.SearchStarted);
            var candidate = Assert.Single(game.GetView().Applicants);
            Assert.Equal(basic, candidate.StandardOffer.PrepaidWeekSechser);
            Assert.Equal(better, candidate.ImprovedOffer.PrepaidWeekSechser);
            var person = candidate.Person;
            Assert.Equal(role, person.Kind.ToString());
            if (Retainers.IsMercenary(person))
            {
                Assert.Equal(("Warrior", 0, 0, 0), (person.Class, person.Level, person.WeaponSkill, person.BallisticSkill));
                Assert.Equal(new SavingThrows(16, 16, 16, 15, 18), person.BaseSavingThrows);
                Assert.Equal(new Condition(7, 7, 0, 0, true), candidate.StartingCondition);
                Assert.Equal(0.2m, candidate.StandardOffer.Pay.Shares);
            }
            else Assert.Equal(RecruitPortraitVariant.Male, person.PortraitVariant);
            Assert.Equal(JsonSerializer.Serialize(candidate, Json),
                JsonSerializer.Serialize(Assert.Single(GameSession.Load(Save).GetView().Applicants), Json));
        }
    }

    private static Adventurer[] SoldierFixtures() =>
        [.. GeneratedRecruitment.SoldierKinds.Select(kind => Applicants(1, kind.ToString()).Single() with
            { Id = kind.ToString().ToLowerInvariant() })];

    [Fact]
    public async Task FourEmployerPlacesDispatchAndIdleContractsWaitForRenewalAfterInclusiveCoverage()
    {
        GameSession.New(Save, seed: 21, generatedRecruitment: true);
        string[] ids = ["fighter", "specialist", "scholar", "cleric", "infantry", "marksman", "polearm", "linkboy"];
        var people = TownFixtures.ForSearch(1, 21).Where(a => ids.Contains(a.Id))
            .Select(a => a with { Abilities = a.Abilities with { Leadership = 10 } })
            .Concat(SoldierFixtures());
        var state = Read(Save) with
        {
            // The original 500-Sechser fixture covers two weeks for all eight hires.
            OpeningSechser = null,
            Tick = 24,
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
        var warning = (await Commit(game, new Pass(24), TownOutcome.Passed)).View;
        var reminder = Assert.Single(warning.Notices);
        Assert.Equal("Contracts expiring", reminder.Title);
        Assert.Equal(reminder, warning.BlockingNotice);
        Assert.Equal(3, warning.Roster.Count(hire => Retainers.IsMercenary(hire.Person)));
        foreach (var member in warning.Roster)
            Assert.Contains($"{member.Person.Name} ({MoneyText.FromSechser(PlaytestEconomy.WeeklyPay(member.Person, OfferTerms.Standard))})", reminder.Text);
        await game.AcknowledgeNoticeAsync(reminder.Id);
        await Commit(game, new Pass(25), TownOutcome.Passed);
        await Commit(game, new Pass(26), TownOutcome.Passed);
        game = GameSession.Load(Save);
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
            Assert.Null(idle.View.BlockingNotice);
            Assert.Equal(idle.View.ContractsDue.Length, idle.View.Notices.Count(n => n.Pending));
            foreach (var due in idle.View.ContractsDue)
            {
                Assert.False(due.Overrun);
                idle = await Commit(game, new ResolveContract(tick + 1, due.MemberId, true), TownOutcome.ContractRenewed);
            }
            Assert.Empty(idle.View.ContractsDue);
            Assert.Equal(reminder, Assert.Single(GameSession.Load(Save).GetView().Notices));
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
        GameSession.New(Save, seed: 21, generatedRecruitment: true);
        string[] ids = ["fighter", "specialist", "infantry", "marksman", "polearm", "linkboy"];
        var people = TownFixtures.ForSearch(1, 21).Where(a => a.Id is "fighter" or "specialist" or "linkboy")
            .Select(a => a.Kind == HireKind.Adventurer ? a with { Abilities = a.Abilities with { Leadership = 13 } } : a)
            .Concat(SoldierFixtures());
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
        Assert.Equal(18, state.TreasurySilver());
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
