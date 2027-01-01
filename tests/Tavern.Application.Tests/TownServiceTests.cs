using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Tavern.Core.Expeditions;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class TownServiceTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("sterzing-services-");
    private string Save => Path.Combine(folder.FullName, "save.json");
    private static string Content => Path.Combine(AppContext.BaseDirectory, "content");
    public void Dispose() => folder.Delete(true);

    private static async Task<TavernView> Commit(GameSession game, TownCommand command)
    {
        var result = await game.CommitAsync(command);
        Assert.True(result.Committed, $"{command} · {result.Error}");
        return result.View;
    }

    private static async Task PassTo(GameSession game, int tick)
    {
        while (game.GetView().Time.Tick < tick) await Commit(game, new Pass(game.GetView().Time.Tick));
    }

    [Fact]
    public async Task BuildersWorkAcrossReloadAndIncomeStartsAtTheFollowingDawn()
    {
        var game = GameSession.New(Save, firstPlayable: true);
        await Commit(game, new StartTownVisit(0, "builders-yard"));
        var buy = new FinishTownVisit(0) { Service = new(TownService.Lodging) };
        Assert.NotNull(game.Validate(buy with { MarketPurchase = new("rope", 1) }));
        Assert.NotNull(game.Validate(buy with { Service = new(TownService.Ale) }));
        var ordered = await Commit(game, buy);
        Assert.Equal(300, ordered.TreasurySilver);
        Assert.Equal(13, ordered.Services!.Offers.Single(q => q.Offer.Service == TownService.Lodging).CompletionTick);
        await Commit(game, new StartTownVisit(1, "builders-yard"));
        Assert.NotNull(game.Validate(new FinishTownVisit(1) { Service = new(TownService.Lodging) }));
        await Commit(game, new FinishTownVisit(1));
        await PassTo(game, 12);
        Assert.Equal(4, game.GetView().Services!.Beds);
        game = GameSession.Load(Save);
        var finished = await Commit(game, new RunInn(12));
        Assert.Equal(6, finished.Services!.Beds);
        Assert.Equal(1, finished.Services.WatchesWorkedToday);
        Assert.Equal(300, finished.TreasurySilver);
        await PassTo(game, 16);
        Assert.Equal(315, GameSession.Load(Save).GetView().TreasurySilver);
        await PassTo(game, 20);
        Assert.Equal(320, game.GetView().TreasurySilver);
    }

    [Fact]
    public async Task UnfinishedBookOrderLeavesNoTraceAndPurchasedBooksGiveOnlyResearchValue()
    {
        var game = GameSession.New(Save, research: new(900), firstPlayable: true);
        await Commit(game, new StartTownVisit(0, "book-dealer"));
        var buy = new FinishTownVisit(0) { Service = new(TownService.Principles), Conversation = true };
        Assert.Null(game.Validate(buy));
        Assert.NotNull(game.Validate(buy with { Service = new(TownService.Folio) }));
        game = GameSession.Load(Save);
        Assert.Equal("book-dealer", game.GetView().ActiveTownVisit!.Id);
        Assert.Equal(900, game.GetView().ResearchLibrarySilver);
        Assert.Equal(500, game.GetView().TreasurySilver);
        await Commit(game, buy);
        var purchased = GameSession.Load(Save).GetView();
        Assert.Equal(1000, purchased.ResearchLibrarySilver);
        Assert.Empty(purchased.LibraryBooks);
        Assert.Empty(purchased.CommonProperty);
        Assert.Equal(400, purchased.TreasurySilver);
        await Commit(game, new StartTownVisit(1, "book-dealer"));
        Assert.NotNull(game.Validate(new FinishTownVisit(1) { Service = new(TownService.Principles) }));
        var invalid = JsonNode.Parse(File.ReadAllText(Save))!;
        invalid["state"]!["town_receipts"]![0]!["unit_silver"] = 1;
        string copy = Path.Combine(folder.FullName, "invalid.json");
        File.WriteAllText(copy, invalid.ToJsonString());
        Assert.Throws<InvalidDataException>(() => GameSession.Load(copy));
    }

    [Fact]
    public async Task AleAndConversationChangeOnlySubsequentPricesAndDailyPayments()
    {
        var game = GameSession.NewCampaign(Content, Save);
        await Commit(game, new StartTownVisit(0, "market"));
        await Commit(game, new FinishTownVisit(0) { Conversation = true });
        await Commit(game, new StartTownVisit(1, "market"));
        var agreement = await Commit(game, new FinishTownVisit(1) { Service = new(TownService.Ale) });
        Assert.Equal(110, agreement.TreasurySilver);
        Assert.Equal(5, agreement.Services!.Discounts["market"]);
        await Commit(game, new StartTownVisit(2, "market"));
        var purchase = await Commit(game, new FinishTownVisit(2) { MarketPurchase = new("rope", 1, 171) });
        Assert.Equal(171, Assert.Single(purchase.MarketReceipts).UnitPriceKreuzer);
        game = GameSession.Load(Save);
        Assert.Equal(113 * 60 - 171, (await Commit(game, new Pass(3))).TreasuryKreuzer);
    }

    [Fact]
    public async Task PublishedMapUnlocksOneClaimAndTheSecondPairOfPetitions()
    {
        var game = ScriptedCrew.FundedCampaign(Save, seed: 318);
        Assert.True(game.GetView().Rathaus.HasNewPetitions);
        Assert.Empty(game.GetView().Rathaus.Petitions);
        await Commit(game, new StartRecruitment(0));
        foreach (var a in game.GetView().Applicants.Where(a => a.Person.Level == 1).Take(4))
            await Commit(game, new Offer(0, a.Person.Id, OfferTerms.Improved));
        await Commit(game, new FinishRecruitment(0));
        var party = new PartyDraft([.. game.GetView().Roster.Select(h => h.Person.Id)], ["lantern", "lamp-oil"]);
        await Commit(game, new StartExpeditionPreparation(1));
        await Commit(game, new Dispatch(1, party, "thuins-old-quarry", ExpeditionOrder.Explore)
            { Briefing = new(ExpeditionGoal.Explore, Caution: ExpeditionCaution.Bold) });
        await Commit(game, new StartTownVisit(2, "rathaus"));
        var inquiry = await Commit(game, new FinishTownVisit(2) { RathausAction = new RathausInquiry() });
        Assert.Equal(2, inquiry.Rathaus.Petitions.Length);
        Assert.False(inquiry.Rathaus.HasNewPetitions);
        Assert.All(inquiry.Rathaus.Petitions, p => Assert.False(p.CanClaim));
        await PassTo(game, 5);
        var returned = GameSession.Load(Save).GetView();
        Assert.True(returned.Rathaus.HasNewPetitions);
        await Commit(game, new StartTownVisit(5, "rathaus"));
        var paid = await Commit(game, new FinishTownVisit(5) { RathausAction = new ClaimRathausReward("carters-fork") });
        Assert.Equal(returned.TreasurySilver + 25, paid.TreasurySilver);
        await Commit(game, new StartTownVisit(6, "rathaus"));
        Assert.NotNull(game.Validate(new FinishTownVisit(6) { RathausAction = new ClaimRathausReward("carters-fork") }));
        await Commit(game, new FinishTownVisit(6) { RathausAction = new RathausInquiry() });
        Assert.Equal(4, GameSession.Load(Save).GetView().Rathaus.Petitions.Length);
    }

    private async Task<GameSession> ReturnWithWounds()
    {
        var game = GameSession.New(Save, seed: 121, firstPlayable: true);
        await Commit(game, new StartRecruitment(0));
        foreach (var id in new[] { "fighter", "archer" })
            await Commit(game, new Offer(0, id, OfferTerms.Improved));
        await Commit(game, new FinishRecruitment(0));
        await Commit(game, new StartExpeditionPreparation(1));
        await Commit(game, new Dispatch(1, new(["fighter", "archer"], ["rope", "torch", "rations"])));
        await PassTo(game, 8);
        return game;
    }

    [Fact]
    public async Task LateBookingBeginsAtDawnAndDispatchForfeitsThePaidDayOnly()
    {
        var game = await ReturnWithWounds();
        await Commit(game, new Pass(8));
        var before = game.GetView();
        await Commit(game, new StartTownVisit(9, "doctor"));
        var booked = await Commit(game, new FinishTownVisit(9)
        {
            Service = new(TownService.Treatment) { Patients = ["fighter"], Days = 2 }
        });
        Assert.Equal(before.TreasurySilver, booked.TreasurySilver);
        Assert.Equal(12, booked.Services!.Appointments[0].StartTick);
        await PassTo(game, 12);
        var morning = game.GetView();
        Assert.Equal(before.TreasurySilver - 28, morning.TreasurySilver);
        await Commit(game, new StartExpeditionPreparation(12));
        var sent = await Commit(game, new Dispatch(12, new(["fighter", "archer"], [])
        {
            SupplyQuantities = [new("rope", 1), new("torch", 1), new("rations", 1)]
        }));
        await PassTo(game, 16);
        var next = GameSession.Load(Save).GetView();
        Assert.Empty(next.Services!.Appointments);
        Assert.Equal(sent.TreasuryKreuzer, next.TreasuryKreuzer);
    }

    [Fact]
    public async Task DoctorChargesEachMorningAndHealingAndRestSurviveReload()
    {
        var game = await ReturnWithWounds();
        var before = game.GetView();
        var starting = before.Roster.Single(h => h.Person.Id == "fighter").Condition!;
        Assert.Contains("fighter", before.Services!.EligiblePatients);
        await Commit(game, new StartTownVisit(8, "doctor"));
        var treatment = new ServiceOrder(TownService.Treatment) { Patients = ["fighter"], Days = 2 };
        Assert.NotNull(game.Validate(new FinishTownVisit(8) { Service = treatment with { Patients = ["fighter", "fighter"] } }));
        var booked = await Commit(game, new FinishTownVisit(8) { Service = treatment });
        Assert.Equal(before.TreasurySilver - 28, booked.TreasurySilver);
        Assert.DoesNotContain("fighter", booked.Services!.EligiblePatients);
        game = GameSession.Load(Save);
        await PassTo(game, 12);
        var next = GameSession.Load(Save).GetView();
        Assert.Equal(before.TreasurySilver - 56, next.TreasurySilver);
        var rested = next.Roster.Single(h => h.Person.Id == "fighter").Condition!;
        Assert.Equal(starting.Wounds + 2, rested.Wounds);
        Assert.Equal(Math.Min(starting.MaxStamina, starting.Stamina + 4), Math.Min(rested.Stamina, starting.Stamina + 4));
        Assert.Equal(rested, game.GetView().Roster.Single(h => h.Person.Id == "fighter").Condition);
    }
}
