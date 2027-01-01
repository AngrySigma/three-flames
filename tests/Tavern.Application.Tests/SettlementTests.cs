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

public sealed class SettlementTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("settlement-");
    private static readonly string[] Roster = ["fighter", "archer", "scholar", "fighter@2", "linkboy"];
    private static readonly HirePay WageOnly = new(0, 4);
    private string Save => Path.Combine(directory.FullName, "return.json");
    public void Dispose() => directory.Delete(true);

    // Checkpoint immediately before arrival. Vary only the encounter output.
    // The production worker, treasury, payroll, save and report run normally.
    private GameSession AtReturn(int silver, int book, bool fought, bool? fugitiveFirst = null,
        bool journalOnly = false, HirePay? archerTerms = null, bool separateFights = false,
        TownState? priorState = null, params RecoveredLoot[] otherLoot)
    {
        var state = priorState ?? (TownState.New(1555) with { Tick = 4, SearchNumber = 2, Search = RecruitmentPhase.Closed });
        if (priorState == null)
        {
            GameSession.New(Save);
            foreach (var id in Roster)
            {
                var pay = id == "linkboy" ? WageOnly : id == "archer" ? archerTerms ?? HirePay.FullShare : HirePay.FullShare;
                state = state with { Negotiations = state.Negotiations.Add(id, new Negotiation(14, 11, OfferTerms.Standard) { Pay = pay }) };
            }
        }
        var party = PartyPreparation.Preview(state, new PartyDraft([.. Roster], [])).Party!;
        var trip = Expedition.Start(state, party, ExpeditionOrder.BringEveryoneBack);
        var group = trip.Main! with { Activity = Activity.HomewardRoad, WatchesLeft = 1 };
        var loot = ImmutableArray.CreateBuilder<RecoveredLoot>();
        if (silver > 0) loot.Add(new($"coins-{trip.Entry.DepartureTick}", LootKind.Coins, silver));
        if (book > 0) loot.Add(new("folio", LootKind.Book, book));
        loot.AddRange(otherLoot);
        var carrier = group.Members.First(m => m.Id == "fighter");
        group = group with { Members = group.Members.Replace(carrier, carrier with { Loot = loot.ToImmutable() }) };
        if (fought)
            group = group with
            {
                Victories = [new Victory("wolves", [.. Roster], [1, 1, 1, 1])],
                Log = group.Log.Add(new Observation(trip.Entry.DepartureTick + 1, "WolfBroke", "quarry-fork", Subject: "wolves"))
            };
        if (separateFights)
            group = group with { Victories = Enumerable.Range(1, 4)
                .Select(i => new Victory("wolf-" + i, [.. Roster], [1])).ToImmutableArray() };
        if (journalOnly)
            group = group with { Log = group.Log.Add(new Observation(6, "ReadRecoveredVictoryJournal", "quarry")) };

        if (fugitiveFirst is bool first)
        {
            var runner = group.Members.First(m => m.Id == "fighter");
            trip = trip with { Fugitive = group with { Members = [runner], WatchesLeft = first ? 1 : 2 } };
            group = group with { Members = group.Members.Remove(runner), WatchesLeft = first ? 2 : 1 };
        }
        state = state with { Tick = state.Tick + 3, Expeditions = state.Expeditions.Add(trip with { Main = group }) };
        var save = JsonNode.Parse(File.ReadAllText(Save))!;
        save["state"] = JsonSerializer.SerializeToNode(state, new JsonSerializerOptions
            { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower });
        File.WriteAllText(Save, save.ToJsonString());
        return GameSession.Load(Save);
    }

    [Fact]
    public async Task QuarryRecoverySettlesThroughTheNormalDispatchPath()
    {
        var g = GameSession.New(Save, seed: 16);
        await g.CommitAsync(new StartRecruitment(0));
        Assert.Equal(TownOutcome.Hired, (await g.CommitAsync(new Offer(0, "fighter", OfferTerms.Improved))).Outcome);
        await g.CommitAsync(new FinishRecruitment(0));
        await g.CommitAsync(new Dispatch(1, new PartyDraft(["fighter"], [])));
        for (int tick = 2; tick < 7; tick++)
        {
            Assert.Equal(0, g.GetView().TreasurySilver);
            Assert.Empty(g.GetView().Library.Single().Reports);
            await g.CommitAsync(new Pass(tick));
        }
        var view = GameSession.Load(Save).GetView();
        var report = view.Library.Single().Reports.Single();
        Assert.Equal(140, report.TreasureSilver);
        var fighter = Assert.Single(report.Settlement.Awards);
        Assert.Equal((140, 25, 35), (fighter.TreasureXp, fighter.CombatXp, fighter.Silver));
        Assert.Equal(105, view.TreasurySilver);
    }

    [Theory]
    [InlineData(83, true, 140, 13)]
    [InlineData(46, false, 240, 15)]
    public async Task DiscoveryAndLaterIssueSettleTheSameSwordOnlyOnce(int seed, bool tried, int treasureXp, int secondReturn)
    {
        const string sword = "quarry-magic-sword";
        var game = GameSession.New(Save, seed: (ulong)seed, firstPlayable: true);
        await game.CommitAsync(new StartRecruitment(0));
        Assert.Equal(TownOutcome.Hired, (await game.CommitAsync(new Offer(0, "fighter", OfferTerms.Improved))).Outcome);
        await game.CommitAsync(new FinishRecruitment(0));
        await game.CommitAsync(new StartExpeditionPreparation(1));
        await game.CommitAsync(new Dispatch(1, new PartyDraft(["fighter"], ["lantern", "lamp-oil"])));
        for (int tick = 2; tick < 5; tick++) await game.CommitAsync(new Pass(tick));

        var finder = ReadSavedState().Expeditions.Single().Main!.Members.Single();
        Assert.Equal(tried ? sword : null, finder.ReadiedSwordId);
        Assert.Equal(tried, finder.Loot.Single(i => i.Id == sword).UsedDuringRecovery);
        Assert.Empty(game.GetView().CommonProperty);
        string copy = Path.Combine(directory.FullName, "discovery.json");
        await game.SaveCopyAsync(copy);
        foreach (var (session, path) in new[] { (game, Save), (GameSession.Load(copy), copy) })
        {
            var branch = session;
            await branch.CommitAsync(new Pass(5));
            var arrival = (await branch.CommitAsync(new Pass(6))).View;
            var first = arrival.Library.Single().Reports.Single();
            var award = Assert.Single(first.Settlement.Awards);
            Assert.Equal((treasureXp, 25), (award.TreasureXp, award.CombatXp));
            var item = Assert.Single(arrival.CommonProperty);
            Assert.Equal((sword, 100, tried), (item.Id, item.SilverValue, item.UsedDuringRecovery));
            Assert.Null(first.Returned.Single().ReadiedSwordId);
            Assert.Contains(first.Log, e => e.Action == (tried ? "EquippedFoundSword" : "PackedFoundSword") && e.Subject == sword);
            Assert.Equal(tried, first.Log.Any(e => e.Action == "RepackedSword" && e.Subject == sword));
            Assert.Single(arrival.Stock, i => i.Id == sword);

            Assert.Null(branch.PreviewParty(new(["fighter"], [sword, sword])).Party);
            await branch.CommitAsync(new StartExpeditionPreparation(7));
            var second = new PartyDraft(["fighter"], [sword, "lantern"]) { SupplyQuantities = [new("lamp-oil", 1)] };
            var issue = await branch.CommitAsync(new Dispatch(7, second));
            Assert.Equal(TownOutcome.Dispatched, issue.Outcome);
            Assert.DoesNotContain(issue.View.Stock, i => i.Id == sword);
            branch = GameSession.Load(path);
            Assert.DoesNotContain(branch.GetView().Stock, i => i.Id == sword);
            for (int tick = 8; tick < secondReturn; tick++) await branch.CommitAsync(new Pass(tick));
            var final = branch.GetView();
            var later = final.Library.Last().Reports.Single();
            Assert.Contains(later.Log, e => e.Action == "EquippedIssuedSword" && e.Actor == "fighter" && e.Subject == sword);
            Assert.Equal(sword, later.Returned.Single().ReadiedSwordId);
            Assert.Empty(later.Settlement.CommonProperty);
            Assert.Equal(0, later.Settlement.Awards.Single().TreasureXp);
            Assert.Equal(award, final.Library.First().Reports.Single().Settlement.Awards.Single());
            Assert.Equal(item, Assert.Single(final.CommonProperty));
            Assert.Single(final.Stock, i => i.Id == sword);
        }
        Assert.Equal(File.ReadAllBytes(Save), File.ReadAllBytes(copy));
        Assert.Equal(treasureXp, GameSession.Load(copy).GetView().Library[0].Reports[0].Settlement.Awards[0].TreasureXp);
    }

    [Theory]
    [InlineData(140, 0, 0, false, 35, 0, 20, 60)]
    [InlineData(80, 60, 100, false, 60, 0, 20, 60)]
    [InlineData(0, 0, 100, false, 25, 0, 0, 0)]
    [InlineData(0, 0, 0, true, 0, 10, 0, 0)]
    public async Task ArrivalPaysTheAgreedSharesAndTheIndependentWage(int coins, int jewels, int book, bool fought,
        int treasureXp, int combatXp, int cash, int tavernCash)
    {
        var g = AtReturn(coins, book, fought, otherLoot: jewels == 0 ? [] : [new("garnet", LootKind.Jewels, jewels)]);
        Assert.Empty(g.GetView().LibraryBooks);
        var result = await g.CommitAsync(new Pass(7));
        var view = result.View;
        var report = Assert.Single(Assert.Single(view.Library).Reports);
        var paid = report.Settlement;
        Assert.Equal(3, paid.TavernShares);
        Assert.Equal(tavernCash, paid.TavernSilver);
        Assert.Equal(coins + jewels, report.TreasureSilver);
        Assert.Equal(book, view.CommonProperty.Sum(item => item.SilverValue));
        Assert.Equal(book, view.ResearchLibrarySilver);
        if (book > 0)
        {
            var volume = Assert.Single(view.LibraryBooks);
            Assert.Equal(new RecoveredLoot("folio", LootKind.Book, book), volume);
            Assert.Equal(volume, Assert.Single(paid.CommonProperty));
            Assert.DoesNotContain(view.Stock, item => item.Id == volume.Id);
        }
        else Assert.Empty(view.LibraryBooks);
        Assert.Equal(5, paid.Awards.Length);
        Assert.All(paid.Awards.Where(a => a.Id != "linkboy"), a =>
        {
            Assert.Equal(treasureXp, a.TreasureXp);
            Assert.Equal(combatXp, a.CombatXp);
            Assert.Equal(cash, a.Silver);
            Assert.Equal(treasureXp + combatXp, view.Roster.Single(h => h.Person.Id == a.Id).Experience);
        });
        var bearer = paid.Awards.Single(a => a.Id == "linkboy");
        Assert.Equal(4, bearer.DailyWageSilver);
        Assert.Equal(0, bearer.Silver + bearer.TreasureXp + bearer.CombatXp);
        Assert.Equal(4, view.Roster.Single(h => h.Person.Id == "linkboy").WagesPaid);
        Assert.Equal(tavernCash - 4, view.TreasurySilver);
        Assert.Equal(cash, view.Roster.Single(h => h.Person.Id == "scholar").PersonalSilver);
        Assert.Null(view.Roster.Single(h => h.Person.Id == "fighter").PersonalSilver);
        g = GameSession.Load(Save);
        Assert.False((await g.CommitAsync(new Pass(7))).Committed);
        Assert.Equal(JsonSerializer.Serialize(view), JsonSerializer.Serialize(g.GetView()));
        for (int tick = 8; tick < 12; tick++) await g.CommitAsync(new Pass(tick));
        Assert.Equal(tavernCash - 8, g.GetView().TreasurySilver);
    }

    [Fact]
    public async Task LateCarrierReservesBooksAndCreditsTheirFullValueOnArrival()
    {
        var g = AtReturn(60, 0, false, fugitiveFirst: false, otherLoot:
            [new("cup", LootKind.Other, 90), new("sword", LootKind.Equipment, 50),
             new("volume", LootKind.Book, 100), new("notes", LootKind.Book, 0)]);
        var first = (await g.CommitAsync(new Pass(7))).View;
        Assert.Empty(first.LibraryBooks);
        Assert.Empty(first.CommonProperty);
        g = GameSession.Load(Save);
        var view = (await g.CommitAsync(new Pass(8))).View;
        var receipt = view.Library.Single().Reports.Last().Settlement;
        var carrier = receipt.Awards.Single();
        Assert.Equal((300, 15, 45), (carrier.TreasureXp, carrier.Silver, receipt.TavernSilver));
        Assert.Equal(new[] { "cup", "sword", "volume", "notes" }, view.CommonProperty.Select(i => i.Id));
        Assert.Equal(new[] { "volume", "notes" }, view.LibraryBooks.Select(i => i.Id));
        Assert.Equal(100, view.ResearchLibrarySilver);
        Assert.Equal(0, view.LibraryBooks.Single(i => i.Id == "notes").LibraryCreditSilver);
        Assert.Equal(JsonSerializer.Serialize(view), JsonSerializer.Serialize(GameSession.Load(Save).GetView()));
    }

    [Theory]
    [InlineData(5, "wizard-research-1")]
    [InlineData(6, "autonomous-research-1")]
    [InlineData(7, "library-settlement-1")]
    public async Task OlderSavesCreditFullBookValueOnLoadAndOnTheNextArrival(int version, string rules)
    {
        var g = AtReturn(0, 100, false);
        await g.CommitAsync(new Pass(7));
        g = AtReturn(0, 0, false, priorState: ReadSavedState(), otherLoot: [new("second", LootKind.Book, 80)]);
        var json = JsonNode.Parse(File.ReadAllText(Save))!;
        json["save_version"] = version;
        json["rules_version"] = rules;
        json["content_version"] = "quarry-fixtures-4";
        if (version == 7)
        {
            var report = json["state"]!["expeditions"]![0]!["entry"]!["reports"]![0]!;
            report["settlement"]!["common_property"]![0]!["library_credit_silver"] = 30;
        }
        File.WriteAllText(Save, json.ToJsonString());

        g = GameSession.Load(Save);
        var previous = g.GetView();
        Assert.Equal(100, previous.ResearchLibrarySilver);
        Assert.Equal(100, Assert.Single(previous.LibraryBooks).LibraryCreditSilver);
        Assert.Equal(25, previous.Roster.Single(h => h.Person.Id == "fighter").Experience);

        await g.CommitAsync(new Pass(11));
        var reloaded = GameSession.Load(Save).GetView();
        Assert.Equal(180, reloaded.ResearchLibrarySilver);
        Assert.Equal(80, reloaded.LibraryBooks.Single(b => b.Id == "second").LibraryCreditSilver);
        Assert.Equal(2, reloaded.LibraryBooks.Length);
        Assert.Equal(45, reloaded.Roster.Single(h => h.Person.Id == "fighter").Experience);
    }

    [Theory]
    [InlineData(true, 1, 0, 0, 0)]
    [InlineData(false, 1, 14, 13, 13)]
    [InlineData(false, 2, 20, 10, 10)]
    public async Task FirstWitnessesSettleCombatAndBothGroupsReportTheirVictory(bool gretaFirst,
        int archerShares, int archerXp, int scholarXp, int otherFighterXp)
    {
        var game = AtReturn(120, 0, true, fugitiveFirst: gretaFirst, archerTerms: new(archerShares, 0));
        Assert.Empty(game.GetView().Library.Single().Reports);
        var first = (await game.CommitAsync(new Pass(7))).View.Library.Single().Reports.Single();
        Assert.Equal(gretaFirst, first.SideReport);
        Assert.Equal(8, first.ReturnTick);
        Assert.Equal(new[] { "wolves" }, first.Settlement.CreditedFights);
        Assert.Equal(40, first.Settlement.Awards.Sum(a => a.CombatXp));

        game = GameSession.Load(Save);
        await game.CommitAsync(new Pass(8));
        var reports = GameSession.Load(Save).GetView().Library.Single().Reports;
        Assert.Equal(2, reports.Length);
        Assert.Equal(JsonSerializer.Serialize(first), JsonSerializer.Serialize(reports[0]));
        Assert.All(reports, report => Assert.Contains(report.Log, o => o.Action == "WolfBroke" && o.Subject == "wolves"));
        Assert.Equal(9, reports[1].ReturnTick);
        Assert.Empty(reports[1].Settlement.CreditedFights);
        Assert.All(reports[1].Settlement.Awards, award => Assert.Equal(0, award.CombatXp));

        var solo = reports.Single(r => r.SideReport).Settlement;
        var greta = Assert.Single(solo.Awards);
        Assert.Equal(("fighter", gretaFirst ? 40 : 0, 120, 30), (greta.Id, greta.CombatXp, greta.TreasureXp, greta.Silver));
        Assert.Equal(90, solo.TavernSilver);
        var companions = reports.Single(r => !r.SideReport).Settlement;
        var awards = companions.Awards.ToDictionary(a => a.Id);
        Assert.Equal((archerXp, scholarXp, otherFighterXp, 0),
            (awards["archer"].CombatXp, awards["scholar"].CombatXp, awards["fighter@2"].CombatXp, awards["linkboy"].CombatXp));
        Assert.All(companions.Awards, award => Assert.Equal(0, award.TreasureXp));
        Assert.Equal(0, companions.TavernSilver);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASeparatedFinderCanRecoverOnlyAnUnclaimedChest(bool companionsCarriedChest)
    {
        const string chest = "quarry-coin-hoard";
        const string greta = "fighter";
        AtReturn(0, 0, false, fugitiveFirst: false);
        var state = ReadSavedState();
        var trip = state.Expeditions.Single();
        var companions = trip.Main!.Members.Where(m => m.Id != "linkboy").ToImmutableArray();
        var side = trip.Fugitive!;
        var sighting = new Observation(6, "FoundChest", "quarry-fork",
            companionsCarriedChest ? greta : companions[0].Id, Subject: chest);
        var main = trip.Main with { Log = [sighting] };
        if (companionsCarriedChest)
        {
            var carrier = companions[0] with { Loot = [new(chest, LootKind.Coins, 140)] };
            main = main with { Members = companions.SetItem(0, carrier), WatchesLeft = 4 };
            side = side with { Log = [sighting] };
        }
        else
        {
            main = main with { Activity = Activity.Stranded, WatchesLeft = 0, Members = [],
                Log = [sighting, .. companions.Select(m => new Observation(7, "Died", "quarry-fork", m.Id))] };
        }
        trip = trip with { Entry = trip.Entry with
            {
                Roster = [greta, .. companions.Select(m => m.Id)], DispatchPacking = [],
                EmployerGroups = trip.Entry.EmployerGroups.Select(group => group with
                    { RetainerIds = group.RetainerIds.Remove("linkboy") }).ToImmutableArray()
            },
            Main = main, Fugitive = side with { Activity = Activity.Delve, WatchesLeft = 1 },
            RandomState = unchecked(16UL ^ 2 * 0xD1B54A32D192ED03UL) };
        var file = JsonNode.Parse(File.ReadAllText(Save))!;
        file["state"] = JsonSerializer.SerializeToNode(state with { Expeditions = [trip] },
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower });
        File.WriteAllText(Save, file.ToJsonString());

        for (int tick = 7; tick < 10; tick++)
        {
            var step = await GameSession.Load(Save).CommitAsync(new Pass(tick));
            Assert.True(step.Committed);
            if (tick < 9) Assert.Empty(step.View.Library.Single().Reports);
        }
        var returned = GameSession.Load(Save).GetView();
        var report = Assert.Single(returned.Library.Single().Reports);
        Assert.True(report.SideReport);
        Assert.Equal(greta, Assert.Single(report.Returned).Id);
        Assert.Equal(companionsCarriedChest, report.Log.Contains(sighting));
        Assert.Equal(!companionsCarriedChest, report.Log.Any(o => o.Action == "RecoveredHoard" && o.Actor == greta));
        Assert.Equal(companionsCarriedChest ? 0 : 140, Assert.Single(report.Settlement.Awards).TreasureXp);
        Assert.All(returned.Roster.Where(h => h.Person.Id != greta), h => Assert.Equal(0, h.Experience));

        if (companionsCarriedChest)
        {
            var final = (await GameSession.Load(Save).CommitAsync(new Pass(10))).View;
            var receipts = final.Library.Single().Reports;
            Assert.Equal(2, receipts.Length);
            Assert.Equal(0, receipts[0].Settlement.Awards.Single().TreasureXp);
            Assert.Equal(new[] { 46, 47, 47 }, receipts[1].Settlement.Awards.Select(a => a.TreasureXp).Order());
            Assert.DoesNotContain(receipts[1].Settlement.Awards, a => a.Id == greta);
            Assert.Equal(returned.Roster.Single(h => h.Person.Id == greta).Experience,
                final.Roster.Single(h => h.Person.Id == greta).Experience);
        }
    }

    [Fact]
    public async Task JournalIsNotAVictoryAndFractionalSharesConserveTheHaul()
    {
        var g = AtReturn(61, 0, false, journalOnly: true, archerTerms: new(0.2m, 0));
        var receipt = (await g.CommitAsync(new Pass(7))).View.Library.Single().Reports.Single().Settlement;
        Assert.Empty(receipt.CreditedFights);
        Assert.Equal(0, receipt.Awards.Sum(a => a.CombatXp));
        Assert.Equal(61, receipt.Awards.Sum(a => a.TreasureXp));
        Assert.Equal(61, receipt.TavernSilver + receipt.Awards.Sum(a => a.Silver));
        Assert.Equal(4, receipt.Awards.Single(a => a.Id == "archer").TreasureXp);
    }

    [Theory]
    [InlineData(true, 20)]
    [InlineData(false, 120)]
    public async Task QualificationChangesXpWhilePropertyAndCashStillSettle(bool swordWasUsed, int expectedXp)
    {
        var g = AtReturn(10, 10, false, otherLoot:
            [new("reward-jewel", LootKind.Jewels, 20, QualifiesForXp: false),
             new("magic-sword", LootKind.Equipment, 100, UsedDuringRecovery: swordWasUsed)]);
        var report = (await g.CommitAsync(new Pass(7))).View.Library.Single().Reports.Single();
        Assert.Equal(30, report.TreasureSilver);
        Assert.Equal(expectedXp, report.Settlement.Awards.Sum(a => a.TreasureXp));
        Assert.Equal(110, report.Settlement.CommonProperty.Sum(item => item.SilverValue));
    }

    [Fact]
    public async Task ReportPoolsSmallVictoriesForTheSameParticipantsBeforeRounding()
    {
        var game = AtReturn(0, 0, false, separateFights: true);
        var receipt = (await game.CommitAsync(new Pass(7))).View.Library.Single().Reports.Single().Settlement;
        Assert.Equal(4, receipt.CreditedFights.Length);
        Assert.All(receipt.Awards.Where(a => a.Id != "linkboy"), a => Assert.Equal(10, a.CombatXp));
    }

    [Theory]
    [InlineData(0, 110, 1)]
    [InlineData(7556, 1999, 1)]
    [InlineData(7560, 2000, 2)]
    [InlineData(15560, 2000, 2)]
    public async Task ReturningFighterCombinesPriorTreasureAndCombatXpBeforeAdvancing(
        int secondHaul, int expectedXp, int expectedLevel)
    {
        var g = AtReturn(400, 0, false);
        await g.CommitAsync(new Pass(7));
        Assert.Equal(100, GameSession.Load(Save).GetView().Roster.Single(h => h.Person.Id == "fighter").Experience);

        var prior = ReadSavedState();
        g = AtReturn(secondHaul, 0, true, priorState: prior);
        var report = (await g.CommitAsync(new Pass(11))).View.Library.Last().Reports.Single();
        var fighter = report.Settlement.Awards.Single(a => a.Id == "fighter");
        Assert.Equal((secondHaul / 4, 10), (fighter.TreasureXp, fighter.CombatXp));
        Assert.Equal((expectedXp, expectedLevel), (fighter.ExperienceAfter, fighter.LevelAfter));
        var reloaded = GameSession.Load(Save).GetView().Roster.Single(h => h.Person.Id == "fighter");
        Assert.Equal((expectedXp, expectedLevel), (reloaded.Experience, reloaded.Person.Level));
        if (secondHaul == 0) Assert.Equal(0, report.Settlement.TavernSilver);
    }

    private TownState ReadSavedState() => JsonNode.Parse(File.ReadAllText(Save))!["state"]!
        .Deserialize<TownState>(new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower })!;

    [Fact]
    public async Task LevelCapAppliesEvenWhenTheUncappedTotalExceedsAnInteger()
    {
        var g = AtReturn(400, 0, false);
        await g.CommitAsync(new Pass(7));
        g = AtReturn(int.MaxValue, 0, false, fugitiveFirst: false, priorState: ReadSavedState());
        await g.CommitAsync(new Pass(11));
        var side = (await g.CommitAsync(new Pass(12))).View.Library.Last().Reports.Last();
        var fighter = Assert.Single(side.Settlement.Awards);
        Assert.Equal((int.MaxValue, 2000, 2), (fighter.TreasureXp, fighter.ExperienceAfter, fighter.LevelAfter));
    }

    [Fact]
    public async Task LargeRecoveryStopsAtTheNextLevelThreshold()
    {
        var g = AtReturn(40000, 0, false);
        var report = (await g.CommitAsync(new Pass(7))).View.Library.Single().Reports.Single();
        var fighter = report.Settlement.Awards.Single(a => a.Id == "fighter");
        Assert.Equal((10000, 2000, 2), (fighter.TreasureXp, fighter.ExperienceAfter, fighter.LevelAfter));
        Assert.Equal(8, report.Returned.Single(m => m.Id == "fighter").Health.MaxWounds);
    }
}
