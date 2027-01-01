using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Tavern.Application;
using Tavern.Core.Expeditions;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class KeeperDecisionTests : IDisposable
{
    private readonly DirectoryInfo dir = Directory.CreateTempSubdirectory("keeper-");
    private string Save => Path.Combine(dir.FullName, "game.json");
    private async Task<GameSession> Start()
    {
        var game = GameSession.NewCampaign(Path.Combine(AppContext.BaseDirectory, "content"), Save);
        Assert.Null((await game.AcknowledgeNoticeAsync("0:inn:inheritance")).BlockingNotice);
        return game;
    }
    public void Dispose() => dir.Delete(true);

    private GameSession Balance(long kreuzer)
    {
        var doc = JsonNode.Parse(File.ReadAllText(Save))!;
        var state = doc["state"]!;
        state["town_costs_kreuzer"] = state["town_costs_kreuzer"]!.GetValue<long>() +
            GameSession.Load(Save).GetView().TreasuryKreuzer - kreuzer;
        File.WriteAllText(Save, doc.ToJsonString());
        return GameSession.Load(Save);
    }

    private static async Task<TavernView> Accept(GameSession game, TownCommand command)
    {
        var result = await game.CommitAsync(command);
        Assert.True(result.Committed, result.Error);
        return result.View;
    }

    [Fact]
    public async Task RecruitmentShowsResultsWithoutAddingHistoryOrAnAlert()
    {
        var game = await Start();
        var first = await Accept(game, new StartRecruitment(0));
        Assert.NotEmpty(first.Applicants);
        Assert.Equal("0:inn:inheritance", Assert.Single(first.Notices).Id);
        var hire = await Accept(game, new Offer(0, first.Applicants[0].Person.Id, OfferTerms.Improved));
        Assert.Single(hire.Roster);
        Assert.Equal("0:inn:inheritance", Assert.Single(hire.Notices).Id);
        var saved = GameSession.Load(Save).GetView();
        Assert.Null(saved.LastReadNotice);
        Assert.Null(saved.BlockingNotice);
        Assert.Equal("0:inn:inheritance", Assert.Single(saved.Notices).Id);
    }

    [Fact]
    public async Task OldReceiptsStayInHistoryWithoutReplayingOrMaskingAnIndependentAlert()
    {
        await Accept(await Start(), new StartRecruitment(0));
        var doc = JsonNode.Parse(File.ReadAllText(Save))!;
        doc["state"]!["keeper_events"] = JsonNode.Parse("""
            [
              {"id":"0:call","tick":0,"title":"New applicants","text":"Original call","important":true,"awaiting_acknowledgement":true},
              {"id":"0:hire:recruit-1","tick":0,"title":"New hire","text":"Original hire","important":true,"awaiting_acknowledgement":true},
              {"id":"0:order:1","tick":0,"title":"Order ready","text":"Original order","important":true,"awaiting_acknowledgement":true}
            ]
            """);
        File.WriteAllText(Save, doc.ToJsonString());
        var game = GameSession.Load(Save);
        var old = game.GetView();
        Assert.Equal("0:hire:recruit-1", old.LastReadNotice);
        Assert.Equal(new[] { "Original order", "Original hire", "Original call" }, old.Notices.Select(n => n.Text));
        Assert.Equal("0:order:1", old.BlockingNotice!.Id);
        Assert.Equal(old.BlockingNotice, (await game.AcknowledgeNoticeAsync("0:call")).BlockingNotice);
        await game.SaveCopyAsync(Save);
        var saved = JsonNode.Parse(File.ReadAllText(Save))!["state"]!["keeper_events"]!.AsArray();
        Assert.Equal(new[] { false, false, true }, saved.Select(n => n!["awaiting_acknowledgement"]!.GetValue<bool>()));
        var read = await GameSession.Load(Save).AcknowledgeNoticeAsync("0:order:1");
        Assert.Null(read.BlockingNotice);
        Assert.Equal(old.Notices.ToArray(), read.Notices.ToArray());

        var entry = doc["state"]!["keeper_events"]![0]!.AsObject();
        entry["important"] = false;
        File.WriteAllText(Save, doc.ToJsonString());
        Assert.Throws<InvalidDataException>(() => GameSession.Load(Save));
    }

    [Fact]
    public async Task CommissionAndCollectionAreQuietButReadinessInterruptsBargainingAtWatchClose()
    {
        var game = await Start();
        await Accept(game, new StartTownVisit(0, "builders-yard"));
        var order = await game.CommitAsync(new FinishTownVisit(0) { MarketPurchase = new("handcart", 1) });
        Assert.True(order.Committed, order.Error);
        var cart = Assert.IsType<MarketPurchaseReceipt>(order.MarketReceipt);
        Assert.Equal("0:inn:inheritance", Assert.Single(order.View.Notices).Id);
        for (int tick = 1; tick < cart.ReadyTick - 1; tick++) await Accept(game, new Pass(tick));
        int opening = cart.ReadyTick - 1;
        Assert.Equal("0:inn:inheritance", Assert.Single((await Accept(game, new StartRecruitment(opening))).Notices).Id);
        var ready = await Accept(game, new FinishRecruitment(opening));
        var notice = Assert.Single(ready.Notices, n => n.Id == "5:order:1");
        Assert.Equal("Order ready", notice.Title);
        Assert.Equal(cart.ReadyTick, notice.Tick);
        Assert.Equal(notice, GameSession.Load(Save).GetView().BlockingNotice);
        Assert.Equal("5:inn:raber", (await game.AcknowledgeNoticeAsync(notice.Id)).BlockingNotice!.Id);
        await game.AcknowledgeNoticeAsync("5:inn:raber");
        await game.ReadNoticesThroughAsync(notice.Id);
        await Accept(game, new StartTownVisit(cart.ReadyTick, "builders-yard"));
        var collected = await game.CommitAsync(new FinishTownVisit(cart.ReadyTick) { MarketCollection = new(cart.PurchaseTick) });
        Assert.Equal(cart.ReadyTick + 1, collected.MarketReceipt!.CollectionTick);
        var after = GameSession.Load(Save).GetView();
        Assert.Null(after.BlockingNotice);
        Assert.Equal(ready.Notices.ToArray(), after.Notices.ToArray());
        Assert.Equal(notice.Id, after.LastReadNotice);
    }

    [Fact]
    public async Task DebtAlertsFireOnceAtEntryAndOnceWithADayRemaining()
    {
        await Start();
        var game = Balance(-1);
        var first = await Accept(game, new Pass(0));
        Assert.Equal("The inn entered debt", first.BlockingNotice!.Title);
        var read = await game.AcknowledgeNoticeAsync(first.BlockingNotice.Id);
        Assert.Contains(read.Notices, n => n.Pending && n.Id == "debt:13");
        Assert.DoesNotContain(read.UnreadNotices, n => n.Pending || n.Id == first.BlockingNotice.Id);
        for (int tick = 1; tick < 8; tick++)
        {
            var view = await Accept(game, new Pass(tick));
            if (tick == 4) view = await game.AcknowledgeNoticeAsync("5:inn:raber");
            Assert.Null(view.BlockingNotice);
        }
        var warning = await Accept(game, new Pass(8));
        Assert.Equal("One day to clear the debt", warning.BlockingNotice!.Title);
        game = GameSession.Load(Save);
        Assert.Null((await game.AcknowledgeNoticeAsync(warning.BlockingNotice.Id)).BlockingNotice);
        for (int tick = 9; tick < 13; tick++) Assert.Null((await Accept(game, new Pass(tick))).BlockingNotice);
        Assert.NotNull(game.GetView().GameOverReason);
    }

    [Fact]
    public async Task UnaffordableMorningSuppliesWarnBeforeTheActualPaymentChoice()
    {
        var game = await Start();
        await Accept(game, new StartTownVisit(0, "market"));
        await Accept(game, new FinishTownVisit(0) { Service = new(TownService.Ale) });
        game = Balance(-30000);
        var first = await Accept(game, new Pass(1));
        await game.AcknowledgeNoticeAsync(first.BlockingNotice!.Id);
        var evening = await Accept(game, new Pass(2));
        Assert.Equal("Payment exceeds available credit", evening.BlockingNotice!.Title);
        Assert.Null((await game.AcknowledgeNoticeAsync(evening.BlockingNotice.Id)).BlockingNotice);
        var before = File.ReadAllBytes(Save);
        await Accept(game, new StartExpeditionPreparation(3));
        var cancel = await game.CommitAsync(new FinishExpeditionPreparation(3));
        Assert.True(cancel.Committed);
        Assert.Null(cancel.Confirmation);
        Assert.Empty(cancel.Arrivals);
        Assert.Equal(before, File.ReadAllBytes(Save));
        var pay = new Pass(3);
        Assert.Contains("2 Sechser", (await game.CommitAsync(pay)).Confirmation);
        Assert.Equal(3, GameSession.Load(Save).GetView().Time.Tick);
        var morning = await Accept(game, pay with { Confirmed = true });
        Assert.Equal(-29820, morning.TreasuryKreuzer);
        Assert.Null(morning.GameOverReason);
    }

    private async Task<GameSession> Recruit()
    {
        var game = ScriptedCrew.FundedCampaign(Save);
        var applicants = await Accept(game, new StartRecruitment(0));
        Assert.Equal(3995, applicants.TreasurySilver);
        foreach (var a in applicants.Applicants.Take(4))
            await Accept(game, new Offer(0, a.Person.Id, OfferTerms.Improved));
        Assert.Equal(4, (await Accept(game, new FinishRecruitment(0))).Roster.Length);
        return game;
    }

    [Fact]
    public async Task PaidCallCannotBeChargedTwiceOrBargainedAfterReload()
    {
        var game = await Start();
        var initial = await Accept(game, new StartRecruitment(0));
        Assert.Equal(145, initial.TreasurySilver);
        game = GameSession.Load(Save);
        Assert.False((await game.CommitAsync(new StartRecruitment(0))).Committed);
        Assert.Equal(initial.TreasuryKreuzer, (await Accept(game, new FinishRecruitment(0))).TreasuryKreuzer);
        var next = await Accept(game, new StartRecruitment(1));
        Assert.Equal(140, next.TreasurySilver);
        Assert.Equal("0:inn:inheritance", Assert.Single(next.Notices).Id);
        Assert.DoesNotContain(next.Applicants, a => initial.Applicants.Any(b => b.Person.Id == a.Person.Id));
    }

    private async Task<TavernView> ConfirmCredit(GameSession game, TownCommand command)
    {
        Assert.Null(game.Validate(command));
        byte[] before = File.ReadAllBytes(Save);
        var prompt = await game.CommitAsync(command);
        Assert.False(prompt.Committed);
        Assert.Contains("credit", prompt.Confirmation);
        Assert.Equal(before, File.ReadAllBytes(Save));
        return await Accept(game, command with { Confirmed = true });
    }

    [Fact]
    public async Task CampaignCreditCoversCallsAndConditionalOffersBeforeTheRoll()
    {
        await Start();
        var game = Balance(1);
        var call = await ConfirmCredit(game, new StartRecruitment(0));
        Assert.Equal(-299, call.TreasuryKreuzer);
        var hire = await ConfirmCredit(game, new Offer(0, call.Applicants[0].Person.Id, OfferTerms.Improved));
        Assert.Equal(-3299, hire.TreasuryKreuzer);
        Assert.Single(hire.Roster);
        Assert.DoesNotContain(hire.Notices, n => n.Id.StartsWith("debt:"));
        var closed = await Accept(GameSession.Load(Save), new FinishRecruitment(0));
        Assert.Equal("debt:13", Assert.Single(closed.Notices, n => n.Id != "0:inn:inheritance").Id);
        Assert.Null(closed.BlockingNotice);
        Assert.Null(GameSession.Load(Save).GetView().BlockingNotice);
    }

    [Fact]
    public async Task CreditQuotesAndMarketPaymentsRespectTheLastKreuzer()
    {
        await Start();
        var game = Balance(-29820);
        var shop = await Accept(game, new StartTownVisit(0, "market"));
        Assert.Equal(180, shop.SpendableKreuzer);
        Assert.Equal(1, shop.EquipmentSellers.SelectMany(s => s.Offers).Single(o => o.Equipment.Id == "rope").AffordableQuantity);
        Assert.Equal(1, shop.MarketSupplies.Single(o => o.SupplyId == "rope").AffordableQuantity);
        var buy = new FinishTownVisit(0) { MarketPurchase = new("rope", 1) };
        var tooMuch = await Balance(-29821).CommitAsync(buy with { Confirmed = true });
        Assert.False(tooMuch.Committed);
        Assert.Null(tooMuch.Confirmation);
        var paid = await ConfirmCredit(Balance(-29820), buy);
        Assert.Equal(-30000, paid.TreasuryKreuzer);
        Assert.Equal(0, paid.SpendableKreuzer);
        Assert.Null(paid.GameOverReason);
        Assert.Null(paid.BlockingNotice);
        Assert.Contains("−50 Gulden", Assert.Single(paid.Notices, n => n.Id != "0:inn:inheritance").Text);
        Assert.Single(GameSession.Load(Save).GetView().MarketReceipts);
    }

    [Fact]
    public async Task CreditCoversServiceOrdersAndPreparationWithAnExtension()
    {
        ScriptedCrew.FundedCampaign(Save);
        var game = Balance(500 * 60);
        await Accept(game, new StartTownVisit(0, "book-dealer"));
        var order = await ConfirmCredit(game, new FinishTownVisit(0) { Service = new(TownService.Folio) });
        Assert.Equal(-400, order.TreasurySilver);
        Assert.Equal(900, order.ResearchLibrarySilver);

        game = await Recruit();
        for (int tick = 1; tick < 27; tick++) await Accept(game, new Pass(tick));
        var view = await Accept(game, new StartExpeditionPreparation(27));
        var draft = new PartyDraft([view.Roster[0].Person.Id], ["lantern"]);
        var preview = game.PreviewParty(draft, "thuins-old-quarry");
        Assert.Single(preview.ContractExtensions);
        Assert.Single(preview.Purchases);
        var empty = game.PreviewParty(draft with { StockOnly = true, SupplyIds = [] }, "thuins-old-quarry");
        Assert.Null(empty.Error);
        Assert.Empty(empty.Purchases);
        Assert.Equal(Assert.Single(preview.ContractExtensions), Assert.Single(empty.ContractExtensions));
        Assert.Equal(preview.CostKreuzer - preview.Purchases[0].PriceKreuzer, empty.CostKreuzer);
        var send = new Dispatch(27, draft, "thuins-old-quarry", ExpeditionOrder.Explore);
        Assert.NotNull(Balance(-30001 + preview.CostKreuzer).Validate(send));
        var sent = await ConfirmCredit(Balance(-30000 + preview.CostKreuzer), send);
        Assert.Equal(-30000, sent.TreasuryKreuzer);
        Assert.Null(sent.GameOverReason);
    }

    [Theory]
    [InlineData(-29999, false)]
    [InlineData(-30000, false)]
    [InlineData(-30001, true)]
    [InlineData(-42000, true)]
    public async Task DebtUsesExactWatchCloseBalanceAndPersists(long balance, bool lost)
    {
        await Start();
        var game = Balance(balance);
        var after = await Accept(game, new Pass(0));
        Assert.Equal(lost, after.GameOverReason != null);
        var resumed = GameSession.Load(Save);
        Assert.Equal(after.GameOverReason, resumed.GetView().GameOverReason);
        Assert.Equal(lost, !(await resumed.CommitAsync(new StartTownVisit(1, "market"))).Committed);
    }

    [Fact]
    public async Task LegacySaveBelowFloorEndsOnLoad()
    {
        await Start();
        Balance(-42000);
        var doc = JsonNode.Parse(File.ReadAllText(Save))!;
        foreach (var key in new[] { "keeper_events", "debt_deadline", "bankruptcy" })
            doc["state"]!.AsObject().Remove(key);
        File.WriteAllText(Save, doc.ToJsonString());
        var game = GameSession.Load(Save);
        Assert.NotNull(game.GetView().GameOverReason);
        Assert.False((await game.CommitAsync(new Pass(0))).Committed);
    }

    [Fact]
    public async Task WatchIncomeCanCoverACrossingOfTheHardFloor()
    {
        var game = await Start();
        for (int tick = 0; tick < 3; tick++) await Accept(game, new Pass(tick));
        var morning = await Accept(Balance(-30540), new RunInn(3));
        Assert.Equal(-29940, morning.TreasuryKreuzer);
        Assert.Null(morning.GameOverReason);
        Assert.Contains(morning.Notices, n => n.Pending && n.Id == "debt:16");
    }

    [Fact]
    public async Task OnlyAnAcceptedRenewalCanSendTheInnBelowTheFloor()
    {
        var game = await Recruit();
        for (int tick = 1; tick <= 28; tick++) await Accept(game, new Pass(tick));
        game = Balance(-29999);
        var due = game.GetView().ContractsDue;
        var renew = new ResolveContract(29, due[0].MemberId, true);
        var refused = await game.CommitAsync(renew);
        Assert.NotNull(refused.Confirmation);
        Assert.Equal(-29999, refused.View.TreasuryKreuzer);
        Assert.Null(refused.View.GameOverReason);
        await Accept(GameSession.Load(Save), renew with { Confirmed = true });
        game = GameSession.Load(Save);
        foreach (var other in due.Skip(1))
            await Accept(game, new ResolveContract(29, other.MemberId, false));
        var closed = await Accept(game, new Pass(29));
        Assert.Equal(-32999, closed.TreasuryKreuzer);
        Assert.NotNull(closed.GameOverReason);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task IncomeOnDeadlineCountsAndPartialRepaymentDoesNotResetDeadline(bool clear)
    {
        await Start();
        var game = Balance(clear ? -600 : -601);
        for (int tick = 0; tick < 12; ++tick)
            await Accept(game, tick == 10 ? new RunInn(tick) : new Pass(tick));
        var last = await Accept(GameSession.Load(Save), new Pass(12));
        Assert.Equal(clear ? 0 : -1, last.TreasuryKreuzer);
        Assert.Equal(clear, last.GameOverReason == null);
    }

    [Fact]
    public async Task ReleaseOrRenewWithoutSpendingAWatchAndNeverSilentlySpendInDebt()
    {
        var game = await Recruit();
        for (int tick = 1; tick <= 28; tick++) await Accept(game, new Pass(tick));
        var due = game.GetView();
        Assert.Equal(3795, due.TreasurySilver);
        Assert.Equal(4, due.ContractsDue.Length);
        Assert.Contains(due.Notices, n => n.Title == "Contracts expiring");
        Assert.False((await game.CommitAsync(new Pass(29))).Committed);
        game = Balance(-1);
        var renew = new ResolveContract(29, due.ContractsDue[0].MemberId, true);
        var original = File.ReadAllBytes(Save);
        Assert.NotNull((await game.CommitAsync(renew)).Confirmation);
        Assert.Equal(original, File.ReadAllBytes(Save));
        var renewed = await Accept(game, renew with { Confirmed = true });
        Assert.Equal(-3001, renewed.TreasuryKreuzer);
        Assert.False((await game.CommitAsync(renew with { Confirmed = true })).Committed);
        foreach (var contract in renewed.ContractsDue)
            await Accept(game, new ResolveContract(29, contract.MemberId, false));
        var resumed = GameSession.Load(Save);
        Assert.Equal(56, Assert.Single(resumed.GetView().Roster).PaidThroughTick);
        Assert.Empty(resumed.GetView().ContractsDue);
        Assert.Equal(30, (await Accept(resumed, new Pass(29))).Time.Tick);
    }

    [Fact]
    public async Task ReleasedHiresKeepTheirNamesInPublishedAccountsAfterReload()
    {
        var game = await Recruit();
        var party = new PartyDraft([.. game.GetView().Roster.Select(h => h.Person.Id)], ["lantern", "lamp-oil"]);
        await Accept(game, new StartExpeditionPreparation(1));
        await Accept(game, new Dispatch(1, party, "thuins-old-quarry", ExpeditionOrder.Explore));
        for (int tick = 2; tick < 29; tick++)
        {
            if (game.GetView().Visitor is { } guest)
                await Accept(game, new AnswerIntroduction(tick, guest.Id, false));
            await Accept(game, new Pass(tick));
        }
        var before = game.GetView();
        var names = before.Roster.ToDictionary(h => h.Person.Id, h => h.Person.Name);
        var entry = Assert.Single(before.Library);
        static string[] Lines(TavernView view, int departure) =>
            [.. JournalProse.Render(view, new(departure, 0))!.Days.SelectMany(d => d.Watches).SelectMany(w => w.Lines)];
        var lines = Lines(before, entry.DepartureTick);
        Assert.Contains(lines, line => names.Values.Any(name => line.Contains(name)));

        foreach (var due in before.ContractsDue)
            await Accept(game, new ResolveContract(29, due.MemberId, false));

        foreach (var after in new[] { game.GetView(), GameSession.Load(Save).GetView() })
        {
            Assert.Empty(after.Roster);
            Assert.Null(after.HireName("unknown"));
            foreach (string id in Assert.Single(after.Library).Roster)
                Assert.Equal(names[id], after.HireName(id));
            Assert.Equal(lines, Lines(after, entry.DepartureTick));
        }
        Assert.NotNull(game.PreviewParty(party, "thuins-old-quarry").Error);
    }

    [Fact]
    public async Task UnreadHistoryKeepsQuietNotesAroundIndividualAcknowledgements()
    {
        await Start();
        var doc = JsonNode.Parse(File.ReadAllText(Save))!;
        doc["state"]!["keeper_events"] = JsonNode.Parse("""
            [
              {"id":"0:before","tick":0,"title":"Quiet","text":"Earlier","important":false},
              {"id":"0:first","tick":0,"title":"Report","text":"Return","important":true,"awaiting_acknowledgement":true},
              {"id":"0:between","tick":0,"title":"Quiet","text":"Between","important":false},
              {"id":"0:second","tick":0,"title":"Discovery","text":"A route","important":true,"awaiting_acknowledgement":true}
            ]
            """);
        File.WriteAllText(Save, doc.ToJsonString());
        var game = GameSession.Load(Save);
        var read = await game.AcknowledgeNoticeAsync("0:first");
        Assert.Equal(new[] { "0:second", "0:between", "0:before" }, read.UnreadNotices.Select(n => n.Id));
        Assert.Null(read.LastReadNotice);
        game = GameSession.Load(Save);
        Assert.Equal(read.UnreadNotices.ToArray(), game.GetView().UnreadNotices.ToArray());
        var opened = await game.ReadNoticesThroughAsync("0:second");
        Assert.Empty(opened.UnreadNotices);
        Assert.Equal("0:second", opened.BlockingNotice!.Id);
        Assert.Equal(4, opened.Notices.Length);
        Assert.Empty(GameSession.Load(Save).GetView().UnreadNotices);
    }

    [Fact]
    public async Task PurchaseDoesNotHideReturnOrDiscoveryAndReadingIsFree()
    {
        var game = await Recruit();
        var party = new PartyDraft([.. game.GetView().Roster.Select(h => h.Person.Id)], ["lantern", "lamp-oil"]);
        await Accept(game, new StartExpeditionPreparation(1));
        await Accept(game, new Dispatch(1, party, "thuins-old-quarry", ExpeditionOrder.Explore));
        await Accept(game, new Pass(2));
        var before = await Accept(game, new Pass(3));
        Assert.Equal("0:inn:inheritance", Assert.Single(before.Notices).Id);
        await Accept(game, new StartTownVisit(4, "market"));
        var purchase = await game.CommitAsync(new FinishTownVisit(4) { MarketPurchase = new("rope", 1) });
        Assert.NotNull(purchase.MarketReceipt);
        Assert.Single(purchase.Arrivals);
        var result = purchase.View;
        Assert.StartsWith("Report from", result.BlockingNotice!.Title);
        string first = result.BlockingNotice.Id;
        var second = Assert.Single(result.Notices, n => n.Title == "New destination");
        string copy = Save + ".popup";
        await game.SaveCopyAsync(copy);
        var popups = GameSession.Load(copy);
        var afterReport = await popups.AcknowledgeNoticeAsync(first);
        Assert.DoesNotContain(afterReport.UnreadNotices, n => n.Id == first);
        Assert.Contains(second, afterReport.UnreadNotices);
        popups = GameSession.Load(copy);
        var afterDiscovery = await popups.AcknowledgeNoticeAsync(second.Id);
        Assert.DoesNotContain(afterDiscovery.UnreadNotices, n => n.Id == first || n.Id == second.Id);
        Assert.Contains(second, afterDiscovery.Notices);
        Assert.Contains(afterDiscovery.Notices, n => n.Id == first);
        var welcome = await popups.AcknowledgeNoticeAsync("0:inn:inheritance");
        Assert.Equal("5:inn:raber", welcome.BlockingNotice!.Id);
        await popups.AcknowledgeNoticeAsync(welcome.BlockingNotice.Id);
        Assert.Empty(GameSession.Load(copy).GetView().UnreadNotices);
        Assert.Equal(first, (await game.ReadNoticesThroughAsync(first)).BlockingNotice!.Id);
        Assert.Equal(first, GameSession.Load(Save).GetView().LastReadNotice);
        await game.ReadNoticesThroughAsync(second.Id);
        await game.ReadNoticesThroughAsync(first);
        Assert.Equal(second.Id, GameSession.Load(Save).GetView().LastReadNotice);
        Assert.Equal(first, (await game.AcknowledgeNoticeAsync(second.Id)).BlockingNotice!.Id);
        await Task.WhenAll(game.AcknowledgeNoticeAsync(first), game.AcknowledgeNoticeAsync(first));
        game = GameSession.Load(Save);
        Assert.Equal(second, game.GetView().BlockingNotice);
        var acknowledged = await game.AcknowledgeNoticeAsync(second.Id);
        Assert.Equal("0:inn:inheritance", GameSession.Load(Save).GetView().BlockingNotice!.Id);
        Assert.Equal(result.TreasuryKreuzer, acknowledged.TreasuryKreuzer);
        Assert.Contains(result.Notices, n => n.Tick == 5 && n.Title == "New destination");
        Assert.Contains(result.Notices, n => n.Tick == 5 && n.Title.StartsWith("Report from"));
        Assert.Equal(result.Notices.Length, result.Notices.DistinctBy(n => n.Id).Count());
        Assert.Equal(result.Notices.ToArray(), GameSession.Load(Save).GetView().Notices.ToArray());
        Assert.Equal(5, game.GetView().Time.Tick);
    }
}
