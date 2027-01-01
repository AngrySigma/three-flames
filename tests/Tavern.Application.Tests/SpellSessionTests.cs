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

    [Theory]
    [InlineData(2, null)]
    [InlineData(5, "Detect Magic")]
    [InlineData(9, "Enlarge")]
    public async Task StartingPairStudiesDispatchesAndReportsOnlyOnReturnAcrossReload(int start, string? prepared)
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
        Assert.All(Wizard().Spells, spell =>
        {
            Assert.Equal(1, spell.Tier);
            Assert.Equal(SpellPreparation.Context(spell.Name), spell.Context);
        });
        Assert.All(Wizard().Spells, s => Assert.Equal(0, s.PreparedCopies));
        await Commit(new GatherRumours(1));
        for (int tick = 2; tick < start; tick++) await Commit(new Pass(tick));
        game = GameSession.Load(save);
        Assert.All(Wizard().Spells, s => Assert.Equal(s.Name == prepared ? 1 : 0, s.PreparedCopies));
        await Commit(new StartExpeditionPreparation(start));
        var draft = new PartyDraft(["recruit-3"], ["torch"]);
        var preview = game.PreviewSpells(draft, site.Id, "recruit-3");
        Assert.Equal(2, preview.Length);
        Assert.All(preview, s => Assert.Equal(s.Name == prepared, s.BlockedReason == null));
        await Commit(new Dispatch(start, draft, site.Id, ExpeditionOrder.Explore));
        await Commit(new Pass(start + 1));
        string before = File.ReadAllText(save);
        async Task<string> Return()
        {
            game = GameSession.Load(save);
            await Commit(new Pass(start + 2));
            game = GameSession.Load(save);
            Assert.All(Wizard().Spells, s => Assert.Null(s.PreparedCopies));
            Assert.Empty(game.GetView().Library.Single().Reports);
            var decisions = game.GetDeveloperDecisions(start + 1);
            if (prepared == null) Assert.DoesNotContain(decisions, d => d.Context == "ExpeditionSpell");
            else Assert.Single(decisions, d => d.Selection.Action == prepared);
            await Commit(new Pass(start + 3));
            game = GameSession.Load(save);
            var log = game.GetView().Library.Single().Reports.Single().Log;
            if (prepared == null) Assert.DoesNotContain(log, o => o.Actor == "recruit-3" && o.Action == "DungeonReport");
            else Assert.Contains(log, o => o.DungeonText?.Contains(prepared) == true);
            Assert.All(Wizard().Spells, s => Assert.Equal(0, s.PreparedCopies));
            return File.ReadAllText(save);
        }
        string first = await Return();
        File.WriteAllText(save, before);
        Assert.Equal(first, await Return());
    }
}
