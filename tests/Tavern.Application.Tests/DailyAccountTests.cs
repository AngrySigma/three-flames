using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class DailyAccountTests : IDisposable
{
    private readonly DirectoryInfo dir = Directory.CreateTempSubdirectory("accounts-");
    private string Save => Path.Combine(dir.FullName, "game.json");
    private string Copy => Path.Combine(dir.FullName, "copy.json");
    public void Dispose() => dir.Delete(true);

    private static async Task<TavernView> Accept(GameSession game, TownCommand command)
    {
        var result = await game.CommitAsync(command);
        Assert.True(result.Committed, result.Error);
        return result.View;
    }

    [Fact]
    public async Task GrossReceiptsPaymentsAndZeroTimeHiringReconcileAtBothDawns()
    {
        var game = GameSession.NewBundledCampaign(Save);
        await Accept(game, new StartTownVisit(0, "market"));
        await Accept(game, new FinishTownVisit(0) { Conversation = true });
        await Accept(game, new StartTownVisit(1, "market"));
        await Accept(game, new FinishTownVisit(1) { Service = new(TownService.Ale) });
        await Accept(game, new StartTownVisit(2, "market"));
        var night = await Accept(game, new FinishTownVisit(2) { MarketPurchase = new("rope", 1, 171) });
        Assert.Empty(night.DailyAccounts);
        Assert.False((await game.CommitAsync(new RunInn(2))).Committed);
        var dawn = await Accept(game, new RunInn(3));
        var first = Assert.Single(dawn.DailyAccounts);
        Assert.Equal(1, first.Day);
        Assert.True(first.Pending);
        Assert.False(first.Partial);
        Assert.Equal(9000, first.OpeningKreuzer);
        Assert.Equal(600, first.InnWorkKreuzer);
        Assert.Equal(900, first.IncomeKreuzer); // Inn work and the full five from the brewery.
        Assert.Equal(2400 + 171 + 120, first.ExpensesKreuzer); // Agreement, rope and supplies.
        Assert.Equal(-1791, first.MovementKreuzer);
        Assert.Equal(7209, first.ClosingKreuzer);
        Assert.Equal(dawn.TreasuryKreuzer, first.ClosingKreuzer);
        Assert.Equal(0, dawn.InnEarningsDueKreuzer);

        game = GameSession.Load(Save);
        Assert.True((await game.AcknowledgeDailyAccountsAsync(2)).DailyAccounts[0].Pending);
        var read = await game.AcknowledgeDailyAccountsAsync(1);
        Assert.False(read.DailyAccounts[0].Pending);
        Assert.Equal(4, read.Time.Tick);
        var applicants = await Accept(game, new StartRecruitment(4));
        game = GameSession.Load(Save);
        var hire = await Accept(game, new Offer(4, applicants.Applicants[0].Person.Id, OfferTerms.Improved));
        Assert.Single(hire.Roster);
        Assert.Equal(4, hire.Time.Tick);
        game = GameSession.Load(Save);
        await Accept(game, new FinishRecruitment(4));
        Assert.Equal(600, (await Accept(game, new RunInn(5))).InnEarningsDueKreuzer);
        await Accept(game, new RunInn(6));
        game = GameSession.Load(Save);
        Assert.Equal(1200, game.GetView().InnEarningsDueKreuzer);
        await Accept(game, new RunInn(7));
        await game.SaveCopyAsync(Copy);
        game = GameSession.Load(Copy);
        var next = await game.AcknowledgeDailyAccountsAsync(1);
        Assert.Equal(new[] { 2, 1 }, next.DailyAccounts.Select(a => a.Day));
        var second = next.DailyAccounts[0];
        Assert.True(second.Pending);
        Assert.False(next.DailyAccounts[1].Pending);
        Assert.Equal(0, next.InnEarningsDueKreuzer);
        Assert.Equal(first.ClosingKreuzer, second.OpeningKreuzer);
        Assert.Equal(1800, second.InnWorkKreuzer);
        Assert.Equal(2100, second.IncomeKreuzer);
        Assert.Equal(3300 + 120, second.ExpensesKreuzer);
        Assert.Equal(5889, second.ClosingKreuzer);
        await game.AcknowledgeDailyAccountsAsync(2);
        await game.AcknowledgeDailyAccountsAsync(2);
        var done = GameSession.Load(Copy).GetView();
        Assert.Equal(second.ClosingKreuzer, done.TreasuryKreuzer);
        Assert.Equal(8, done.Time.Tick);
        Assert.All(done.DailyAccounts, account => Assert.False(account.Pending));
    }

    [Fact]
    public async Task ContinueCoversOnlyThePlainControlAndNeverTheTwoWorldEvents()
    {
        var game = GameSession.NewWorldNewsPreview(Save);
        for (int tick = 0; tick < 4; tick++) await Accept(game, new Pass(tick));
        game = GameSession.Load(Save);
        var sheet = Assert.Single(game.GetView().DailyAccounts);
        Assert.Equal(0, sheet.MovementKreuzer);
        Assert.Equal(new[] { "0:world:inquisitor-pass", "0:world:avalanche-keep", "0:review:control" },
            sheet.MandatoryNotices.Select(n => n.Id));
        Assert.Equal(new[] { false, false, true }, sheet.MandatoryNotices.Select(n => n.AcknowledgeTogether));
        var read = await game.AcknowledgeDailyAccountsAsync(1);
        Assert.Equal(sheet.MandatoryNotices[0].Id, read.BlockingNotice!.Id);
        game = GameSession.Load(Save);
        Assert.Equal(sheet.MandatoryNotices[1].Id, (await game.AcknowledgeNoticeAsync(read.BlockingNotice.Id)).BlockingNotice!.Id);
        Assert.Null((await game.AcknowledgeNoticeAsync(sheet.MandatoryNotices[1].Id)).BlockingNotice);
        var past = GameSession.Load(Save).GetView();
        Assert.Equal(3, past.Notices.Length);
        Assert.Equal(sheet.MandatoryNotices.ToArray(), past.DailyAccounts[0].MandatoryNotices.ToArray());
    }

    [Fact]
    public async Task RejectUnbalancedSheetsAndForgedBatchPermission()
    {
        var game = GameSession.NewWorldNewsPreview(Save);
        for (int tick = 0; tick < 4; tick++) await Accept(game, new Pass(tick));
        var doc = JsonNode.Parse(File.ReadAllText(Save))!;
        var sheet = doc["state"]!["daily_accounts"]![0]!;
        sheet["income_kreuzer"] = 1;
        File.WriteAllText(Copy, doc.ToJsonString());
        Assert.Throws<InvalidDataException>(() => GameSession.Load(Copy));
        sheet["income_kreuzer"] = 0;
        sheet["mandatory_notices"]![0]!["acknowledge_together"] = true;
        File.WriteAllText(Copy, doc.ToJsonString());
        Assert.Throws<InvalidDataException>(() => GameSession.Load(Copy));
    }

    [Fact]
    public async Task BankruptcyAtDawnRetainsFinalAccountsWithoutOpeningAnotherDecision()
    {
        var game = GameSession.NewBundledCampaign(Save);
        for (int tick = 0; tick < 3; tick++) await Accept(game, new Pass(tick));
        var doc = JsonNode.Parse(File.ReadAllText(Save))!;
        doc["state"]!["town_costs_kreuzer"] = 39001;
        File.WriteAllText(Save, doc.ToJsonString());
        var dawn = await Accept(GameSession.Load(Save), new Pass(3));
        Assert.NotNull(dawn.GameOverReason);
        Assert.False(Assert.Single(dawn.DailyAccounts).Pending);
        game = GameSession.Load(Save);
        var final = await game.AcknowledgeDailyAccountsAsync(1);
        Assert.Equal(-30001, final.DailyAccounts[0].ClosingKreuzer);
        Assert.Equal(dawn.GameOverReason, final.GameOverReason);
        Assert.False((await game.CommitAsync(new RunInn(4))).Committed);
    }

    [Fact]
    public async Task LegacyMiddayStartsFromActualCashWithoutBackfillingDays()
    {
        var game = GameSession.NewBundledCampaign(Save);
        for (int tick = 0; tick < 4; tick++) await Accept(game, new Pass(tick));
        await Accept(game, new StartRecruitment(4));
        await Accept(game, new FinishRecruitment(4));
        var doc = JsonNode.Parse(File.ReadAllText(Save))!;
        var state = doc["state"]!.AsObject();
        state.Remove("account_opening");
        state.Remove("daily_accounts");
        state.Remove("opening_sechser");
        File.WriteAllText(Save, doc.ToJsonString());
        game = GameSession.Load(Save);
        Assert.Empty(game.GetView().DailyAccounts);
        await Accept(game, new RunInn(5));
        game = GameSession.Load(Save);
        await Accept(game, new Pass(6));
        var sheet = Assert.Single((await Accept(game, new Pass(7))).DailyAccounts);
        Assert.True(sheet.Partial);
        Assert.Equal(2, sheet.Day);
        Assert.Equal(495 * 60, sheet.OpeningKreuzer);
        Assert.Equal(0, sheet.ExpensesKreuzer);
        Assert.Equal(505 * 60, sheet.ClosingKreuzer);
    }

    [Fact]
    public async Task HeadlessProgressArchivesSheetsWithoutChoosingContractsOrClearingAlerts()
    {
        var game = GameSession.NewBundledCampaign();
        for (int tick = 0; tick < 3; tick++) await Accept(game, new Pass(tick));
        var applicants = await Accept(game, new StartRecruitment(3));
        var id = applicants.Applicants[0].Person.Id;
        await Accept(game, new Offer(3, id, OfferTerms.Improved));
        await Accept(game, new FinishRecruitment(3));
        for (int tick = 4; tick < 32; tick++) await Accept(game, new Pass(tick));
        await game.SaveCopyAsync(Save);
        game = GameSession.Load(Save);
        var sheet = game.GetView().DailyAccounts[0];
        Assert.Equal(new[] { "0:inn:inheritance", "28:pay", $"due:{id}:31" }, sheet.MandatoryNotices.Select(n => n.Id));
        var read = await game.AcknowledgeDailyAccountsAsync(8);
        Assert.Equal("0:inn:inheritance", read.BlockingNotice!.Id);
        Assert.Equal(id, Assert.Single(read.ContractsDue).MemberId);
        Assert.False((await game.CommitAsync(new Pass(32))).Committed);
        Assert.Single(GameSession.Load(Save).GetView().ContractsDue);
    }
}
