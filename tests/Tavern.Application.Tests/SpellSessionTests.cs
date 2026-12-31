using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Tavern.Core.Expeditions;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class SpellSessionTests : IDisposable
{
    private readonly DirectoryInfo dir = Directory.CreateTempSubdirectory("spell-session-");
    public void Dispose() => dir.Delete(true);

    [Fact]
    public async Task StartingPairStudiesDispatchesAndReportsOnlyOnReturnAcrossReload()
    {
        string save = Path.Combine(dir.FullName, "save.json");
        string pack = Path.Combine(dir.FullName, "site.json");
        var json = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
        var site = JsonSerializer.Deserialize<DungeonSite>(File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "Fixtures", "pointcrawl-shallow.json")), json)!;
        var stage = new DungeonStage("test-board", [
            new DungeonOption("grow", 100, 0, new([new("report", "raised", "The plank grew.")]))
                { Spell = "Enlarge", WholeTarget = "object" },
            new("pass", 1, 0, new([]))])
            { Inspections = [new("board", "the board", true), new("bell", "the bell"), new("box", "the box")] };
        site = site with
        {
            Triggers = site.Triggers.Add(new("board", site.Approach.To, "entry", new("board-cue", "A plank."), stage.Id)),
            Stages = site.Stages.Add(stage)
        };
        File.WriteAllText(pack, JsonSerializer.Serialize(site, json));
        var game = GameSession.NewWithContent(pack, save, seed: 357, generatedRecruitment: true);
        async Task Commit(TownCommand command)
        {
            if (game.GetView().Visitor is { } guest)
                Assert.True((await game.CommitAsync(new AnswerIntroduction(command.ExpectedTick, guest.Id, false))).Committed);
            var result = await game.CommitAsync(command);
            Assert.True(result.Committed, result.Error);
        }
        await Commit(new StartRecruitment(0));
        await Commit(new Offer(0, "recruit-3", OfferTerms.Improved));
        await Commit(new FinishRecruitment(0));
        HireView Wizard() => game.GetView().Roster.Single(h => h.Person.Id == "recruit-3");
        Assert.Equal(new[] { "Detect Magic", "Enlarge" }, Wizard().Spells.Select(s => s.Name).Order());
        Assert.All(Wizard().Spells, s => Assert.Equal(0, s.PreparedCopies));
        await Commit(new GatherRumours(1));
        for (int tick = 2; tick < 5; tick++) await Commit(new Pass(tick));
        game = GameSession.Load(save);
        var ready = Assert.Single(Wizard().Spells, s => s.PreparedCopies == 1);
        await Commit(new StartExpeditionPreparation(5));
        var draft = new PartyDraft(["recruit-3"], ["torch"]);
        Assert.Null(Assert.Single(game.PreviewSpells(draft, site.Id, "recruit-3"),
            s => s.Name == ready.Name).BlockedReason);
        await Commit(new Dispatch(5, draft, site.Id, ExpeditionOrder.Explore));
        await Commit(new Pass(6));
        string before = File.ReadAllText(save);
        async Task<string> Return()
        {
            game = GameSession.Load(save);
            await Commit(new Pass(7));
            game = GameSession.Load(save);
            Assert.All(Wizard().Spells, s => Assert.Null(s.PreparedCopies));
            Assert.Empty(game.GetView().Library.Single().Reports);
            Assert.Single(game.GetDeveloperDecisions(6), d => d.Selection.Action == ready.Name);
            await Commit(new Pass(8));
            game = GameSession.Load(save);
            Assert.Contains(game.GetView().Library.Single().Reports.Single().Log, o => o.DungeonText?.Contains(ready.Name) == true);
            Assert.All(Wizard().Spells, s => Assert.Equal(0, s.PreparedCopies));
            return File.ReadAllText(save);
        }
        string first = await Return();
        File.WriteAllText(save, before);
        Assert.Equal(first, await Return());
    }
}
