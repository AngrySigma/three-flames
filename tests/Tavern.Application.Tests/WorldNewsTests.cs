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
        Assert.Equal("An Inquisitor in the Mountains", first.Title);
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
