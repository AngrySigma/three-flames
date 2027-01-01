using System;
using System.IO;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class StartingTreasuryTests : IDisposable
{
    private readonly DirectoryInfo dir = Directory.CreateTempSubdirectory("starting-treasury-");
    private string Save => Path.Combine(dir.FullName, "game.json");
    private string Copy => Path.Combine(dir.FullName, "copy.json");
    private static string Content => Path.Combine(AppContext.BaseDirectory, "content");
    public void Dispose() => dir.Delete(true);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CampaignPaysInnWorkAtDawnAcrossReload(bool bundled)
    {
        var game = bundled ? GameSession.NewBundledCampaign(Save) : GameSession.NewCampaign(Content, Save);
        Assert.Equal(150, game.GetView().TreasurySilver);
        Assert.Equal(9_000, GameSession.Load(Save).GetView().TreasuryKreuzer);
        for (int tick = 0; tick < 4; tick++)
        {
            var result = await game.CommitAsync(new RunInn(tick));
            Assert.Equal(TownOutcome.InnWorked, result.Outcome);
            game = GameSession.Load(Save);
            Assert.Equal(tick == 3 ? 190 : 150, game.GetView().TreasurySilver);
        }
        await game.SaveCopyAsync(Copy);
        var dawn = GameSession.Load(Copy).GetView();
        Assert.Equal(4, dawn.Time.Tick);
        Assert.Equal(0, dawn.Services!.WatchesWorkedToday);
        Assert.Equal(11_400, dawn.TreasuryKreuzer);
    }

    [Fact]
    public async Task EarlierCampaignKeepsTheOriginalBalanceLessActualExpenses()
    {
        var game = GameSession.NewBundledCampaign(Save);
        Assert.True((await game.CommitAsync(new StartRecruitment(0))).Committed);
        Assert.True((await game.CommitAsync(new FinishRecruitment(0))).Committed);
        var old = JsonNode.Parse(File.ReadAllText(Save))!;
        Assert.True(old["state"]!.AsObject().Remove("opening_sechser"));
        File.WriteAllText(Save, old.ToJsonString());

        game = GameSession.Load(Save);
        Assert.Equal(495, game.GetView().TreasurySilver);
        await game.SaveCopyAsync(Copy);
        game = GameSession.Load(Copy);
        Assert.Equal(495, game.GetView().TreasurySilver);
        Assert.True((await game.CommitAsync(new StartRecruitment(1))).Committed);
        Assert.Equal(490, GameSession.Load(Copy).GetView().TreasurySilver);
    }

    [Fact]
    public void FundedAndZeroMoneyFixturesKeepTheirOwnOpeningBalances()
    {
        GameSession.NewCampaign(Content, Save, fundedMarket: true);
        Assert.Equal(240_000, GameSession.Load(Save).GetView().TreasuryKreuzer);
        GameSession.New(Copy);
        Assert.Equal(0, GameSession.Load(Copy).GetView().TreasuryKreuzer);
    }

    [Fact]
    public async Task CampaignKeepsItsOwnOpeningGrantAfterTheDefaultChanges()
    {
        GameSession.NewBundledCampaign(Save);
        var doc = JsonNode.Parse(File.ReadAllText(Save))!;
        doc["state"]!["opening_sechser"] = 151;
        File.WriteAllText(Save, doc.ToJsonString());
        var game = GameSession.Load(Save);
        Assert.Equal(151, game.GetView().TreasurySilver);
        await game.SaveCopyAsync(Copy);
        Assert.Equal(151, GameSession.Load(Copy).GetView().TreasurySilver);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(int.MaxValue)]
    public void InvalidOpeningGrantIsRejected(int amount)
    {
        GameSession.NewCampaign(Content, Save);
        var doc = JsonNode.Parse(File.ReadAllText(Save))!;
        doc["state"]!["opening_sechser"] = amount;
        File.WriteAllText(Save, doc.ToJsonString());
        Assert.Throws<InvalidDataException>(() => GameSession.Load(Save));
    }
}
