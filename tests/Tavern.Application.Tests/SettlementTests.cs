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
    private GameSession AtReturn(int silver, int book, bool fought, bool split = false,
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
            group = group with { Victories = [new Victory("wolves", [.. Roster], [1, 1, 1, 1])] };
        if (separateFights)
            group = group with { Victories = Enumerable.Range(1, 4)
                .Select(i => new Victory("wolf-" + i, [.. Roster], [1])).ToImmutableArray() };
        if (journalOnly)
            group = group with { Log = group.Log.Add(new Observation(6, "ReadRecoveredVictoryJournal", "quarry")) };

        if (split)
        {
            var runner = group.Members.First(m => m.Id == "fighter");
            trip = trip with { Fugitive = group with { Members = [runner], WatchesLeft = 2 } };
            group = group with { Members = group.Members.Remove(runner) };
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
        var g = GameSession.New(Save, seed: 6);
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
        Assert.Equal(0, view.ResearchLibrarySilver);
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
    public async Task LateCarrierReservesOnlyBooksAndKeepsResearchCreditSeparateFromTheirTreasureValue()
    {
        var g = AtReturn(60, 0, false, split: true, otherLoot:
            [new("cup", LootKind.Other, 90), new("sword", LootKind.Equipment, 50),
             new("volume", LootKind.Book, 100) { LibraryCreditSilver = 30 }, new("notes", LootKind.Book, 0)]);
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
        Assert.Equal(30, view.ResearchLibrarySilver);
        Assert.Null(view.LibraryBooks.Single(i => i.Id == "notes").LibraryCreditSilver);
        Assert.Equal(JsonSerializer.Serialize(view), JsonSerializer.Serialize(GameSession.Load(Save).GetView()));
    }

    [Theory]
    [InlineData(5, "wizard-research-1")]
    [InlineData(6, "autonomous-research-1")]
    public async Task OlderSavesKeepEarnedLibraryCreditAndReserveNewArrivalsWithoutAssumingAValue(int version, string rules)
    {
        var g = AtReturn(0, 100, false);
        await g.CommitAsync(new Pass(7));
        g = AtReturn(0, 0, false, priorState: ReadSavedState(), otherLoot: [new("second", LootKind.Book, 80)]);
        var json = JsonNode.Parse(File.ReadAllText(Save))!;
        json["save_version"] = version;
        json["rules_version"] = rules;
        File.WriteAllText(Save, json.ToJsonString());

        g = GameSession.Load(Save);
        var previous = g.GetView();
        Assert.Equal(100, previous.ResearchLibrarySilver);
        Assert.Equal(100, Assert.Single(previous.LibraryBooks).LibraryCreditSilver);
        Assert.Equal(25, previous.Roster.Single(h => h.Person.Id == "fighter").Experience);

        await g.CommitAsync(new Pass(11));
        var reloaded = GameSession.Load(Save).GetView();
        Assert.Equal(100, reloaded.ResearchLibrarySilver);
        Assert.Null(reloaded.LibraryBooks.Single(b => b.Id == "second").LibraryCreditSilver);
        Assert.Equal(2, reloaded.LibraryBooks.Length);
        Assert.Equal(45, reloaded.Roster.Single(h => h.Person.Id == "fighter").Experience);
    }

    [Fact]
    public async Task LateCarrierOwnsHerRecoveryAndTheSharedVictoryPaysOnlyOnce()
    {
        var g = AtReturn(120, 0, true, split: true);
        var first = (await g.CommitAsync(new Pass(7))).View.Library.Single().Reports.Single().Settlement;
        Assert.Equal(0, first.TavernSilver);
        Assert.Equal(40, first.Awards.Sum(a => a.CombatXp));
        Assert.DoesNotContain(first.Awards, a => a.Id == "fighter");
        g = GameSession.Load(Save);
        var last = (await g.CommitAsync(new Pass(8))).View.Library.Single().Reports.Last().Settlement;
        var fighter = Assert.Single(last.Awards);
        Assert.Equal((120, 0, 30), (fighter.TreasureXp, fighter.CombatXp, fighter.Silver));
        Assert.Equal(90, last.TavernSilver);
        Assert.Empty(last.CreditedFights);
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
        g = AtReturn(int.MaxValue, 0, false, split: true, priorState: ReadSavedState());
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
