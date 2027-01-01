using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Tavern.Core.Content;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class EditableProseTests
{
    [Fact]
    public void QualificationsUseTheRightScriptInOrderEvenWhenEveryoneQualifiesAtOnce()
    {
        var queue = new Introductions().Qualify(true, true, 3, 2, true);
        Assert.Equal(new[] { "specialist", "fighter", "scholar", "cleric" }, queue.Waiting.ToArray());
        foreach (var id in queue.Waiting)
        {
            var script = GameData.Read<Introduction>($"dialogue/introductions/{id}.json");
            Assert.Equal(script, Introductions.Find(id));
        }
        Assert.Equal(GameData.Read<Dictionary<string, string>>("dialogue/introductions/terms.json")["terms"],
            Introduction.Terms);
    }

    [Fact]
    public void JournalUsesThePublishedVariantsAndSubstitutesAnUnknownActor()
    {
        var assembly = typeof(JournalProse).Assembly;
        var variants = GameData.Files("journal", assembly)
            .SelectMany(path => GameData.Read<Dictionary<string, string[]>>(path, assembly))
            .Single(pair => pair.Key == "WolfWounded").Value;
        var report = new ReturnReport(6, false, [], [], [new(5, "WolfWounded", "room")]);
        var view = GameSession.New().GetView() with
        {
            Library = [new(3, Expedition.Quarry, ExpeditionOrder.Explore, [], [report], [])]
        };
        var watch = JournalProse.Render(view, new(3, 0))!.Days.Single().Watches.Single();
        Assert.Contains(Assert.Single(watch.Lines), variants.Select(v =>
            v.Replace("[Name]", "One of us").Replace("[name]", "one of us")));
    }

    [Fact]
    public async Task DeliveredVisitKeepsItsOwnTranscriptAcrossRebuildsAndAcknowledgement()
    {
        var dir = Directory.CreateTempSubdirectory("visit-");
        try
        {
            var path = Path.Combine(dir.FullName, "save.json");
            var game = GameSession.NewBundledCampaign(path);
            await game.AcknowledgeNoticeAsync("0:inn:inheritance");
            for (int tick = 0; tick < 5; tick++) Assert.True((await game.CommitAsync(new Pass(tick))).Committed);
            var visit = Assert.IsType<KeeperNotice>(game.GetView().BlockingNotice);
            var doc = JsonNode.Parse(File.ReadAllText(path))!;
            var saved = doc["state"]!["keeper_events"]!.AsArray().Single(e => (string?)e!["id"] == visit.Id)!;
            const string earlier = "Painter — Good day.\nElsbeth — Hello.\nPainter — Until tomorrow.";
            saved["title"] = "Painter";
            saved["text"] = earlier;
            File.WriteAllText(path, doc.ToJsonString());
            game = GameSession.Load(path);
            Assert.Equal(earlier, game.GetView().BlockingNotice!.Text);
            await game.AcknowledgeNoticeAsync(visit.Id);
            var history = GameSession.Load(path).GetView().Notices.Single(n => n.Id == visit.Id);
            Assert.Equal("Painter", history.Title);
            Assert.Equal(earlier, history.Text);
        }
        finally { dir.Delete(true); }
    }
}
