using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Tavern.Application;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class WorldNewsTests : IDisposable
{
    private readonly DirectoryInfo dir = Directory.CreateTempSubdirectory("world-news-");
    public void Dispose() => dir.Delete(true);

    [Fact]
    public async Task ReportsResumeInOrderAndStayInHistoryAfterDismissal()
    {
        var original = Path.Combine(dir.FullName, "original.json");
        var copy = Path.Combine(dir.FullName, "copy.json");
        var game = GameSession.NewWorldNewsPreview(original);
        var history = game.GetView().Notices.ToArray();
        Assert.Equal(3, history.Length);
        var first = history[2];
        var second = history[1];
        var control = history[0];
        Assert.Equal("0:world:inquisitor-pass", first.Id);
        Assert.Equal("A Stranger on the Pass", first.Title);
        Assert.Equal("The muleteers say a stranger has been stopping travellers above the last pasture. " +
            "Three mornings running now, in the same bend of the road.", first.Text);
        Assert.Equal("0:world:avalanche-keep", second.Id);
        Assert.Equal("The Keep Beneath the Snow", second.Title);
        Assert.Equal("0:review:control", control.Id);
        Assert.All(history, n => Assert.True(n.Important));
        Assert.Equal(first, game.GetView().BlockingNotice);
        await game.SaveCopyAsync(copy);

        game = GameSession.Load(copy);
        Assert.Equal(first, (await game.ReadNoticesThroughAsync(control.Id)).BlockingNotice);
        Assert.Equal(first, (await game.AcknowledgeNoticeAsync(second.Id)).BlockingNotice);
        Assert.Equal(second, (await game.AcknowledgeNoticeAsync(first.Id)).BlockingNotice);
        game = GameSession.Load(copy);
        Assert.Equal(second, game.GetView().BlockingNotice);
        Assert.Equal(second, (await game.AcknowledgeNoticeAsync(first.Id)).BlockingNotice);
        Assert.Equal(control, (await game.AcknowledgeNoticeAsync(second.Id)).BlockingNotice);
        game = GameSession.Load(copy);
        Assert.Equal(control, game.GetView().BlockingNotice);
        Assert.Null((await game.AcknowledgeNoticeAsync(control.Id)).BlockingNotice);

        game = GameSession.Load(copy);
        var done = game.GetView();
        Assert.Equal(0, done.Time.Tick);
        Assert.Null(done.BlockingNotice);
        Assert.Equal(control.Id, done.LastReadNotice);
        Assert.Equal(history, done.Notices.ToArray());
        Assert.Equal(first, GameSession.Load(original).GetView().BlockingNotice);
        for (int tick = 0; tick < 4; tick++)
        {
            var result = await game.CommitAsync(new Pass(tick));
            Assert.True(result.Committed, result.Error);
        }
        var nextDay = GameSession.Load(copy).GetView();
        Assert.Null(nextDay.BlockingNotice);
        Assert.Equal(history, nextDay.Notices.ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EarlierPreviewHidesIdentityInBothHistoriesWithoutChangingReceipts(bool acknowledged)
    {
        var path = Path.Combine(dir.FullName, "earlier.json");
        var game = GameSession.NewWorldNewsPreview(path);
        for (int tick = 0; tick < 4; tick++)
            Assert.True((await game.CommitAsync(new Pass(tick))).Committed);
        if (acknowledged)
        {
            await game.AcknowledgeDailyAccountsAsync(1);
            await game.AcknowledgeNoticeAsync("0:world:inquisitor-pass");
        }
        var expected = game.GetView();
        var doc = JsonNode.Parse(File.ReadAllText(path))!;
        var state = doc["state"]!;
        var daily = state["daily_accounts"]![0]!["mandatory_notices"]!;
        foreach (var list in new[] { state["keeper_events"]!, daily })
        {
            var report = list.AsArray().Single(n => n!["id"]!.GetValue<string>() == "0:world:inquisitor-pass")!;
            report["title"] = "An Inquisitor in the Mountains";
            report["text"] = "Muleteers coming down from the pass say they met an inquisitor on the road.";
        }
        File.WriteAllText(path, doc.ToJsonString());

        game = GameSession.Load(path);
        var copy = Path.Combine(dir.FullName, "restored.json");
        await game.SaveCopyAsync(copy);
        foreach (var view in new[] { game.GetView(), GameSession.Load(copy).GetView() })
        {
            Assert.Equal(expected.Notices.ToArray(), view.Notices.ToArray());
            Assert.Equal(expected.BlockingNotice, view.BlockingNotice);
            Assert.Equal(expected.LastReadNotice, view.LastReadNotice);
            var sheet = Assert.Single(view.DailyAccounts);
            Assert.Equal(!acknowledged, sheet.Pending);
            Assert.Equal(expected.DailyAccounts[0].MandatoryNotices.ToArray(), sheet.MandatoryNotices.ToArray());
        }
    }

    [Fact]
    public void PreviewChangesOnlyTheOpeningInbox()
    {
        var normal = Path.Combine(dir.FullName, "normal.json");
        var preview = Path.Combine(dir.FullName, "preview.json");
        Assert.Equal("0:inn:inheritance", Assert.Single(GameSession.NewBundledCampaign(normal).GetView().Notices).Id);
        GameSession.NewWorldNewsPreview(preview);
        var campaign = JsonNode.Parse(File.ReadAllText(normal))!;
        var review = JsonNode.Parse(File.ReadAllText(preview))!;
        campaign["state"]!["keeper_events"] = new JsonArray();
        review["state"]!["keeper_events"] = new JsonArray();
        Assert.True(JsonNode.DeepEquals(campaign, review));
    }
}
