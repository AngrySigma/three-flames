using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class PersonaTests : IDisposable
{
    private readonly DirectoryInfo dir = Directory.CreateTempSubdirectory("persona-");
    private string Save => Path.Combine(dir.FullName, "game.json");
    public void Dispose() => dir.Delete(true);

    private static async Task<CommandResult> Accept(GameSession game, TownCommand command)
    {
        var result = await game.CommitAsync(command);
        Assert.True(result.Committed, $"{command} {result.Error}");
        return result;
    }

    // Isolate conversation eligibility from the expedition milestones for
    // opening each introduction. The actual hire uses the normal command.
    private async Task<GameSession> Join(GameSession game, string member)
    {
        for (int i = 0; i < 4; i++) await Accept(game, new Pass(game.GetView().Time.Tick));
        var root = JsonNode.Parse(File.ReadAllText(Save))!;
        var intro = root["state"]!["introductions"]!;
        intro["shown"]!.AsArray().Add(member);
        intro["current"] = member;
        intro["last_morning"] = game.GetView().Time.Tick;
        File.WriteAllText(Save, root.ToJsonString());
        game = GameSession.Load(Save);
        int tick = game.GetView().Time.Tick;
        Assert.False((await game.CommitAsync(new TalkTo(tick, member))).Committed);
        await Accept(game, new AnswerIntroduction(tick, member, true));
        return GameSession.Load(Save);
    }

    [Theory]
    [InlineData("fighter", "Katryne Blome", 13)]
    [InlineData("specialist", "Juliana Schlosser", 14)]
    public async Task TalkRotatesWithoutTimeOrMoneyAndFiveWatchesGiveExactlyOneSaveBonus(
        string member, string name, int device)
    {
        var game = await Join(GameSession.NewBundledCampaign(Save), member);
        var first = game.GetView();
        Assert.Empty(first.SceneHistory);
        Assert.Equal(0, Assert.Single(first.Personas).Level);
        Assert.False((await game.CommitAsync(new TalkTo(4, "recruit-1"))).Committed);
        var morning = await Accept(game, new TalkTo(4, member));
        var scene = Assert.Single(morning.Scenes);
        Assert.Equal("morning", scene.Trigger);
        Assert.Equal("unfinished", scene.Status);
        Assert.Contains(scene.Lines, l => l.Name == name);
        Assert.Contains(scene.Lines, l => l.Name == "Elsbeth Leitner");
        game = GameSession.Load(Save);
        var minor = await Accept(game, new TalkTo(4, member));
        Assert.Equal("minor", Assert.Single(minor.Scenes).Type);
        Assert.Equal(first.Time, minor.View.Time);
        Assert.Equal(first.TreasuryKreuzer, minor.View.TreasuryKreuzer);
        Assert.Equal(0, minor.View.Personas.Single().Level);
        await Accept(game, new TalkTo(4, member));
        Assert.NotEqual(minor.Scenes.Single().Id, (await Accept(game, new TalkTo(4, member))).Scenes.Single().Id);
        var before = first.Roster.Single().Person;
        Assert.Equal(device, before.SavingThrows.Device);
        string copy = Path.Combine(dir.FullName, "four.json");
        for (int i = 0; i < 5; i++)
        {
            if (i == 4) await game.SaveCopyAsync(copy);
            var watch = new SpendWatchTogether(4 + i, member);
            var result = await Accept(game, watch);
            Assert.Equal(5 + i, result.View.Time.Tick);
            Assert.Equal($"level-{i + 1}", Assert.Single(result.Scenes).Trigger);
            Assert.Equal(i + 1, result.View.Personas.Single().Level);
            Assert.Equal(i == 4 ? 1 : 0, result.View.Roster.Single().Person.RelationshipBonus);
            Assert.False((await game.CommitAsync(watch)).Committed);
        }
        await Accept(GameSession.Load(copy), new SpendWatchTogether(8, member));
        var bytes = File.ReadAllBytes(Save);
        Assert.Equal(bytes, File.ReadAllBytes(copy));
        game = GameSession.Load(Save);
        var view = game.GetView();
        Assert.False(view.Personas.Single().CanSpendWatch);
        Assert.True(view.Personas.Single().CanTalk);
        Assert.Equal(9, view.SceneHistory.Length);
        Assert.Contains("+1", view.SceneHistory[^1].Effect);
        var after = view.Roster.Single().Person;
        Assert.Equal(before.BaseSavingThrows, after.BaseSavingThrows);
        Assert.Equal(device - 1, after.SavingThrows.Device);
        Assert.Equal(device - 1, after.SavingThrowsAgainst(true).Device);
        Assert.Equal(before.SavingThrowsAgainst(false).Poison - 1, after.SavingThrowsAgainst(false).Poison);
        Assert.False((await game.CommitAsync(new SpendWatchTogether(9, member))).Committed);
        Assert.Equal(bytes, File.ReadAllBytes(Save));
        Assert.Equal(1, (await Accept(game, new TalkTo(9, member))).View.Roster.Single().Person.RelationshipBonus);

        var root = JsonNode.Parse(File.ReadAllText(Save))!;
        var history = root["state"]!["conversations"]!["history"]!.AsArray();
        history.Add(history[^2]!.DeepClone());
        File.WriteAllText(Save, root.ToJsonString());
        Assert.Throws<InvalidDataException>(() => GameSession.Load(Save));
    }

    [Fact]
    public async Task PairAppearsOnlyAtSharedReturnAndSurvivesReplay()
    {
        var game = await Join(await Join(GameSession.NewBundledCampaign(Save), "specialist"), "fighter");
        await Accept(game, new StartExpeditionPreparation(8));
        Assert.False((await game.CommitAsync(new SpendWatchTogether(8, "fighter"))).Committed);
        await Accept(game, new Dispatch(8, new PartyDraft(["fighter", "specialist"], ["lantern"]),
            "thuins-old-quarry", ExpeditionOrder.Explore) { Confirmed = true });
        Assert.False((await game.CommitAsync(new TalkTo(9, "specialist"))).Committed);
        Assert.False((await game.CommitAsync(new SpendWatchTogether(9, "fighter"))).Committed);
        await Accept(game, new Pass(9));
        await Accept(game, new Pass(10));
        Assert.Empty(game.GetView().SceneHistory);
        string copy = Path.Combine(dir.FullName, "away.json");
        await game.SaveCopyAsync(copy);
        var result = await Accept(game, new Pass(11));
        var pair = Assert.Single(result.Scenes);
        Assert.Equal("rivalry", pair.Trigger);
        Assert.Equal("pair", pair.Type);
        Assert.Contains("+1", pair.Effect);
        Assert.All(result.View.Personas, p => Assert.Equal(0, p.Level));
        await Accept(GameSession.Load(copy), new Pass(11));
        Assert.Equal(File.ReadAllBytes(Save), File.ReadAllBytes(copy));
        Assert.Equal(pair.Id, GameSession.Load(Save).GetView().SceneHistory.Single().Id);
    }

    private static TownState Crew(string path)
    {
        GameSession.NewBundledCampaign(path);
        var town = JsonNode.Parse(File.ReadAllText(path))!["state"]!.Deserialize<TownState>(
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower })!;
        foreach (var id in new[] { "specialist", "fighter", "scholar" })
            town = Introductions.Answer(town with
            {
                Tick = town.Tick + 4,
                Introductions = new() { Current = id, Shown = town.Introductions.Shown.Add(id), LastMorning = town.Tick + 4 }
            }, true);
        return town;
    }

    [Fact]
    public void OnePairPerArrivalRequiresTheSameDungeonReportAndTwoReturningWitnesses()
    {
        var town = Crew(Save);
        string[] ids = ["fighter", "specialist", "scholar"];
        ReturnReport report = new(16, false, [.. ids.Select(id => new Traveller(id, new(3, 3, 2, 2, true), []))],
            [], [new(15, "Entered", "quarry")]);
        static TownState Return(TownState town, params ReturnReport[] arrivals)
        {
            int tick = arrivals[0].ReturnTick;
            Expedition trip = new(new(tick - 3, "thuins-old-quarry", ExpeditionOrder.Explore,
                ["fighter", "specialist", "scholar"], [.. arrivals], []), null, null, 1, []);
            return PersonaJournal.AtBoundary(town with { Tick = tick, Expeditions = town.Expeditions.Add(trip) });
        }
        Assert.Empty(Return(town, report with { Log = [new(15, "TravelOut", "road")] }).Conversations!.History);
        Assert.Empty(Return(town, report with { JournalDelivery = new(5, "fighter", "other") }).Conversations!.History);
        Assert.Empty(Return(town, report with { Returned = [report.Returned[0]] },
            report with { Returned = [report.Returned[1]], SideReport = true }).Conversations!.History);

        var first = Return(town, report);
        Assert.Equal("pair-a-pace", Assert.Single(first.Conversations!.History).Id);
        Assert.Single(PersonaJournal.AtBoundary(first).Conversations!.History);
        var second = Return(first, report with { ReturnTick = 20 });
        Assert.Equal(new[] { "pair-a-pace", "pair-front" }, second.Conversations!.History.Select(h => h.Id));
        Assert.True(second.Conversations.ValidFor(second));
        // On a later trip the fit rivals and their wounded friend contribute
        // to the very same live decision in the Split Workings.
        var members = report.Returned.SetItem(2, report.Returned[2] with { Health = new(2, 3, 2, 2, true) });
        var group = new TravelGroup(Activity.Delve, 1, members.SetItem(0, members[0] with { Supplies = ["lantern"] }), []);
        Expedition next = new(new(22, "trestle-adit", ExpeditionOrder.Explore, [.. ids], [], []), group, null, 5, [])
            { Beneath = new("split-workings") };
        var away = second with { Tick = 24, Expeditions = second.Expeditions.Add(next) };
        var advanced = new CompletedWatch(away).CloseAfterPlayerAction(away);
        var decision = advanced.Expeditions[^1].Decisions.Single(d => d.Context.StartsWith("RegionalReaction:"));
        var votes = decision.Selection.EligibleActions.SelectMany(a => a.Contributions);
        Assert.Contains(new ActionContribution("Friendship:pair-a-pace", 1), votes);
        Assert.Contains(new ActionContribution("Rivalry:pair-front", 1), votes);
        Assert.True(decision.Selection.IsValidReplay());

        var forged = first.Conversations with { History = first.Conversations.History.Add(new(16, "pair-front")) };
        Assert.False(forged.ValidFor(first));
    }

    [Fact]
    public void CurrentFightersCanSupplyAtMostOnePointInEachDirectionAfterTheBondForms()
    {
        var journal = Crew(Save).Conversations! with
        {
            History = [new(16, "pair-a-pace"), new(20, "pair-front"), new(24, "pair-a-map-for-two")]
        };
        static (long Retreat, long Hold) Odds(ImmutableArray<WeightedAction> choices) =>
            (choices.Single(a => a.Id == "Retreat").AdjustedWeight, choices.Single(a => a.Id == "Hold").AdjustedWeight);
        FighterStrength katryne = new("fighter", 2, false), juliana = new("specialist", 2, false),
            lorenzo = new("scholar", 2, true);
        RetreatAssessment rivals = new(1, 4, [katryne, juliana], false);
        Assert.Equal((3L, 6L), Odds(rivals.Actions(journal, 20)));
        Assert.Equal((3L, 7L), Odds(rivals.Actions(journal, 21)));
        var friends = rivals with { Fighters = [katryne, lorenzo] };
        Assert.Equal((6L, 6L), Odds(friends.Actions(journal, 25)));
        var crew = new RetreatAssessment(1, 6, [katryne, juliana, lorenzo], false);
        var choices = crew.Actions(journal, 25);
        Assert.Equal((6L, 7L), Odds(choices));
        Assert.Single(choices[0].Contributions, c => c.Source.StartsWith("Friendship:"));
        Assert.Single(choices[1].Contributions, c => c.Source.StartsWith("Rivalry:"));
        Assert.Equal((5L, 6L), Odds(new RetreatAssessment(2, 2, [lorenzo], false).Actions(journal, 25)));
    }

    [Fact]
    public async Task ExternalDialogueIsValidatedBeforeSavingAndMissingLevelsDoNotConsumeTime()
    {
        var content = Path.Combine(AppContext.BaseDirectory, "content");
        foreach (var file in Directory.EnumerateFiles(content, "*.json", SearchOption.AllDirectories))
        {
            var target = Path.Combine(dir.FullName, Path.GetRelativePath(content, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
        var book = Path.Combine(dir.FullName, "dialogue", "personas.json");
        var root = JsonNode.Parse(File.ReadAllText(book))!;
        var rows = root["dialogues"]!.AsArray();
        var pair = rows.First(d => (string?)d!["type"] == "pair")!.DeepClone();
        pair["id"] = "same-pair";
        rows.Add(pair);
        File.WriteAllText(book, root.ToJsonString());
        Assert.Throws<InvalidDataException>(() => GameSession.NewCampaign(dir.FullName, Save));
        Assert.False(File.Exists(Save));
        File.WriteAllText(book, """{"version":1,"version":1,"dialogues":[]}""");
        Assert.Throws<InvalidDataException>(() => GameSession.NewCampaign(dir.FullName, Save));
        var example = rows.First(d => (string?)d!["id"] == "juliana-sixth-cup")!.DeepClone();
        example["status"] = "approved";
        example["lines"]![0]!["text"] = "A review line.";
        root["dialogues"] = new JsonArray(example);
        File.WriteAllText(book, root.ToJsonString());
        var game = await Join(GameSession.NewCampaign(dir.FullName, Save), "specialist");
        Assert.False(game.GetView().Personas.Single().CanSpendWatch);
        Assert.False((await game.CommitAsync(new SpendWatchTogether(4, "specialist"))).Committed);
        File.WriteAllText(book, "{}");
        var scene = Assert.Single((await Accept(GameSession.Load(Save), new TalkTo(4, "specialist"))).Scenes);
        Assert.Equal("approved", scene.Status);
        Assert.Equal("A review line.", scene.Lines[0].Text);
    }
}
