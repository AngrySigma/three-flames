using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Tavern.Core.Content;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class InnOpeningTests : IDisposable
{
    private readonly DirectoryInfo dir = Directory.CreateTempSubdirectory("inn-");
    private string Save => Path.Combine(dir.FullName, "game.json");
    public void Dispose() => dir.Delete(true);

    private static readonly (int Tick, string Suffix, string Title, string Text)[] Scenes =
    [
        Script(0, "inheritance"), Script(5, "raber"), Script(13, "paracelsus"),
        Script(18, "play-one"), Script(34, "play-two")
    ];

    private static (int, string, string, string) Script(int tick, string suffix)
    {
        var script = GameData.Read<JsonObject>($"dialogue/opening/{suffix}.json", typeof(GameSession).Assembly);
        var title = script["title"]!.GetValue<string>();
        if (suffix != "raber")
            return (tick, suffix, title, string.Join('\n', script["lines"]!.AsArray().Select(line => line!.GetValue<string>())));
        var text = new System.Text.StringBuilder();
        foreach (var pair in script["exchanges"]!.AsArray())
            text.Append($"{title} — {pair!["speech"]}\nElsbeth — {pair["reply"]}\n");
        return (tick, suffix, title, text + $"{title} — {script["closing"]}");
    }

    private static async Task Advance(GameSession game, int tick)
    {
        var result = await game.CommitAsync(new Pass(tick));
        Assert.True(result.Committed, result.Error);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CampaignResumesBeforeAndAfterEachVisit(bool bundled)
    {
        var game = bundled ? GameSession.NewBundledCampaign(Save) :
            GameSession.NewCampaign(Path.Combine(AppContext.BaseDirectory, "content"), Save);
        for (int tick = 0; tick <= 36; tick++)
        {
            var view = game.GetView();
            var expected = Scenes.Where(s => s.Tick <= tick).Reverse().ToArray();
            Assert.Equal(expected.Select(s => $"{s.Tick}:inn:{s.Suffix}"), view.Notices.Select(n => n.Id));
            var scene = expected[0];
            if (tick == scene.Tick)
            {
                var current = Assert.IsType<KeeperNotice>(view.BlockingNotice);
                Assert.Equal(view.Notices[0], current);
                Assert.True(current.Important);
                Assert.Equal(scene.Title, current.Title);
                Assert.Equal(scene.Text, current.Text);
                game = GameSession.Load(Save);
                Assert.Equal(current, game.GetView().BlockingNotice);
                var read = await game.AcknowledgeNoticeAsync(current.Id);
                Assert.Equal(tick, read.Time.Tick);
                Assert.Equal(view.TreasuryKreuzer, read.TreasuryKreuzer);
                game = GameSession.Load(Save);
                Assert.Equal(view.Notices.ToArray(), game.GetView().Notices.ToArray());
                var bytes = File.ReadAllBytes(Save);
                Assert.Null((await game.AcknowledgeNoticeAsync(current.Id)).BlockingNotice);
                Assert.Equal(bytes, File.ReadAllBytes(Save));
            }
            Assert.Null(game.GetView().BlockingNotice);
            await Advance(game, tick);
        }
    }

    [Fact]
    public async Task UnattendedPlayKeepsOnlyOneScenePendingAndDuplicateReadsCannotSkipOne()
    {
        var game = GameSession.NewBundledCampaign(Save);
        for (int tick = 0; tick < 36; tick++) await Advance(game, tick);
        var sheet = game.GetView().DailyAccounts[0];
        Assert.False(Assert.Single(sheet.MandatoryNotices).AcknowledgeTogether);
        await game.AcknowledgeDailyAccountsAsync(sheet.Day);
        Assert.Single(game.GetView().Notices);
        Assert.Equal("0:inn:inheritance", (await game.AcknowledgeNoticeAsync("36:inn:play-one")).BlockingNotice!.Id);
        foreach (var scene in Scenes)
        {
            game = GameSession.Load(Save);
            var id = $"{(scene.Tick == 0 ? 0 : 36)}:inn:{scene.Suffix}";
            Assert.Equal(id, game.GetView().BlockingNotice!.Id);
            await Task.WhenAll(game.AcknowledgeNoticeAsync(id), game.AcknowledgeNoticeAsync(id));
        }
        var view = GameSession.Load(Save).GetView();
        Assert.Null(view.BlockingNotice);
        Assert.Equal(36, view.Time.Tick);
        Assert.Equal(Scenes.Select(s => s.Title), view.Notices.Reverse().Select(n => n.Title));
    }

    [Fact]
    public async Task LegacyCampaignStaysOptedOutAndProducesIdenticalSimulationAndRecruitment()
    {
        var path = Path.Combine(dir.FullName, "legacy.json");
        var game = GameSession.NewBundledCampaign(Save);
        var doc = JsonNode.Parse(File.ReadAllText(Save))!;
        doc["state"]!["keeper_events"] = new JsonArray();
        File.WriteAllText(path, doc.ToJsonString());
        var legacy = GameSession.Load(path);
        for (int tick = 0; tick < 36; tick++)
        {
            if (game.GetView().BlockingNotice is { } notice) await game.AcknowledgeNoticeAsync(notice.Id);
            await Advance(game, tick);
            await Advance(legacy, tick);
        }
        Assert.True((await game.CommitAsync(new StartRecruitment(36))).Committed);
        Assert.True((await legacy.CommitAsync(new StartRecruitment(36))).Committed);
        Assert.Empty(GameSession.Load(path).GetView().Notices);
        var actual = JsonNode.Parse(File.ReadAllText(Save))!;
        actual["state"]!["keeper_events"] = new JsonArray();
        Assert.True(JsonNode.DeepEquals(actual, JsonNode.Parse(File.ReadAllText(path))));
    }
}
