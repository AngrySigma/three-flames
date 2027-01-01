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
using Tavern.Core.World;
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

    private static TownCommand Answer(PersonaPreview preview, int index = 0) =>
        preview.Command(preview.Choices.IsEmpty ? null : preview.Choices[index]);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ThreeKnownSitesBringLorenzoOnce(bool reload)
    {
        var game = GameSession.NewBundledCampaign(Save, seed: 4);
        for (int tick = 0; tick < 4; tick++)
        {
            if (reload) game = GameSession.Load(Save);
            await Accept(game, new GatherRumours(tick));
        }
        if (reload) game = GameSession.Load(Save);
        var view = game.GetView();
        Assert.Contains(view.Destinations, d => d.Id == "wiesen");
        Assert.Contains(view.Destinations, d => d.Id == "reed-mouth");
        Assert.Equal("scholar", view.Visitor?.Id);
        await Accept(game, new AnswerIntroduction(4, "scholar", true));
        var watch = game.GetView().Personas.Single().Watch!;
        await Accept(game, Answer(watch, 1));
        for (int tick = 5; tick < 12; tick++)
            await Accept(game, new Pass(tick));
        view = GameSession.Load(Save).GetView();
        Assert.Null(view.Visitor);
        Assert.Equal(1, view.Personas.Single().Level);
    }

    [Fact]
    public void TwoEntrancesCountOnceAndTwoMajorDungeonsSuffice()
    {
        GameSession.NewBundledCampaign(Save);
        var town = JsonNode.Parse(File.ReadAllText(Save))!["state"]!.Deserialize<TownState>(
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower })!;
        town = town with { Tick = 4, RumourHistory = [.. MegadungeonEntrances.All.Select((e, i) =>
            new RumourHearing(i, e.Rumour.Id, false, false))] };
        Assert.All(MegadungeonEntrances.All, e => Assert.True(town.KnowsDestination(e.DestinationId)));
        Assert.Null(Introductions.AtBoundary(town).Introductions.Current);
        town = town with { RumourHistory = town.RumourHistory.Add(new(3, "rf-porter-rumour", false, false)) };
        Assert.Equal("scholar", Introductions.AtBoundary(town).Introductions.Current);
        Assert.Equal("scholar", new Introductions().Qualify(false, false, 2, 2, false).OpenMorning(4).Current);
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
    [InlineData("specialist", "Juliana Schlosser", 13)]
    public async Task TalkRotatesWithoutTimeOrMoneyAndFiveWatchesGiveExactlyOneSaveBonus(
        string member, string name, int device)
    {
        var game = await Join(GameSession.NewBundledCampaign(Save), member);
        var first = game.GetView();
        Assert.Empty(first.SceneHistory);
        Assert.Equal(0, Assert.Single(first.Personas).Level);
        Assert.False((await game.CommitAsync(new TalkTo(4, "recruit-1"))).Committed);
        var morning = await Accept(game, Answer(first.Personas.Single().Talk!));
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
        await Accept(game, Answer(game.GetView().Personas.Single().Talk!));
        Assert.NotEqual(minor.Scenes.Single().Id, (await Accept(game, new TalkTo(4, member))).Scenes.Single().Id);
        var before = first.Roster.Single().Person;
        Assert.Equal(device, before.SavingThrows.Device);
        string copy = Path.Combine(dir.FullName, "four.json");
        for (int i = 0; i < 5; i++)
        {
            if (i == 4) await game.SaveCopyAsync(copy);
            var watch = Answer(game.GetView().Personas.Single().Watch!);
            var result = await Accept(game, watch);
            Assert.Equal(5 + i, result.View.Time.Tick);
            Assert.Equal($"level-{i + 1}", Assert.Single(result.Scenes).Trigger);
            Assert.Equal(i + 1, result.View.Personas.Single().Level);
            Assert.Equal(i == 4 ? 1 : 0, result.View.Roster.Single().Person.RelationshipBonus);
            Assert.False((await game.CommitAsync(watch)).Committed);
        }
        var replay = GameSession.Load(copy);
        await Accept(replay, Answer(replay.GetView().Personas.Single().Watch!));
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
        Assert.Equal(1, (await Accept(game, Answer(view.Personas.Single().Talk!))).View.Roster.Single().Person.RelationshipBonus);

        var root = JsonNode.Parse(File.ReadAllText(Save))!;
        var history = root["state"]!["conversations"]!["history"]!.AsArray();
        history.Add(history[^2]!.DeepClone());
        File.WriteAllText(Save, root.ToJsonString());
        Assert.Throws<InvalidDataException>(() => GameSession.Load(Save));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task DanceAndRelationshipFollowOnlyTheChosenReplies(int index)
    {
        var game = await Join(GameSession.NewBundledCampaign(Save), "specialist");
        await Accept(game, new Pass(4));
        await Accept(game, new Pass(5));
        var before = game.GetView();
        var saved = File.ReadAllBytes(Save);
        var dance = before.Personas.Single().Talk!;
        Assert.Equal("juliana-one-dance", dance.Id);
        Assert.Equal(2, dance.Choices.Length);
        Assert.Equal(dance.Id, GameSession.Load(Save).GetView().Personas.Single().Talk!.Id);
        var reply = Assert.IsType<TalkTo>(Answer(dance, index));
        var oldWatch = Answer(before.Personas.Single().Watch!, index);
        foreach (var invalid in new TownCommand[] { new TalkTo(6, "specialist"), dance.Command(),
            dance.Command("A different answer."), reply with { SceneId = "juliana-breakfast" },
            reply with { MemberId = "fighter" }, before.Personas.Single().Watch!.Command("Wrong.") })
        {
            Assert.NotNull(game.Validate(invalid));
            Assert.False((await game.CommitAsync(invalid)).Committed);
        }
        Assert.Empty(game.GetView().SceneHistory);
        Assert.Equal(saved, File.ReadAllBytes(Save));
        var free = await Accept(game, reply);
        Assert.Equal(before.Time, free.View.Time);
        Assert.Equal(before.TreasuryKreuzer, free.View.TreasuryKreuzer);
        Assert.Equal(0, free.View.Personas.Single().Level);
        var danced = Assert.Single(free.Scenes);
        CheckBranch(dance, index, danced);
        Assert.Contains(danced.Lines, l => l.IsNarration && l.Name == "");
        var minor = free.View.Personas.Single().Talk!;
        Assert.Empty(minor.Choices);
        Assert.False((await game.CommitAsync(minor.Command(dance.Choices[index]))).Committed);
        await Accept(game, minor.Command());
        Assert.Equal(dance.Id, game.GetView().Personas.Single().Talk!.Id);
        // Same watch and same scene again. An old answer must still expire.
        Assert.False((await game.CommitAsync(reply)).Committed);
        Assert.False((await game.CommitAsync(oldWatch)).Committed);

        var watch = game.GetView().Personas.Single().Watch!;
        Assert.Equal(2, watch.Choices.Length);
        var command = Answer(watch, index);
        var paid = await Accept(game, command);
        var plot = Assert.Single(paid.Scenes);
        CheckBranch(watch, index, plot);
        Assert.False((await game.CommitAsync(command)).Committed);
        var loaded = GameSession.Load(Save).GetView();
        Assert.Equal(7, loaded.Time.Tick);
        Assert.Equal(1, loaded.Personas.Single().Level);
        Assert.Equal(3, loaded.SceneHistory.Length);
        Assert.Equal(danced.Lines.ToArray(), loaded.SceneHistory[0].Lines.ToArray());
        Assert.Equal(plot.Lines.ToArray(), loaded.SceneHistory[2].Lines.ToArray());

        var root = JsonNode.Parse(File.ReadAllText(Save))!;
        var history = root["state"]!["conversations"]!["history"]!;
        history[0]!["reply"] = "An invented reply.";
        File.WriteAllText(Save, root.ToJsonString());
        Assert.Throws<InvalidDataException>(() => GameSession.Load(Save));
    }

    private static void CheckBranch(PersonaPreview preview, int index, PersonaSceneView played)
    {
        var book = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "content",
            "dialogue", "personas.json")))!;
        var scene = book["dialogues"]!.AsArray().Single(d => (string?)d!["id"] == preview.Id)!;
        var branch = scene["choices"]![index]!;
        Assert.Equal(preview.Id, played.Id);
        Assert.Equal(preview.Lines.ToArray(), played.Lines.Take(preview.Lines.Length));
        Assert.Equal(new PersonaLineView("keeper", "Elsbeth Leitner", (string)branch["text"]!),
            played.Lines[preview.Lines.Length]);
        Assert.Equal(branch["lines"]!.AsArray().Select(l => ((string)l!["speaker"]!, (string)l["text"]!)),
            played.Lines.Skip(preview.Lines.Length + 1).Select(l => (l.Speaker, l.Text)));
    }

    [Fact]
    public async Task PairAppearsOnlyAtSharedReturnAndSurvivesReplay()
    {
        var game = await Join(await Join(GameSession.NewBundledCampaign(Save), "specialist"), "fighter");
        await Accept(game, new StartExpeditionPreparation(8));
        Assert.False((await game.CommitAsync(new SpendWatchTogether(8, "fighter"))).Committed);
        await Accept(game, new Dispatch(8, new PartyDraft(["fighter", "specialist"], ["lantern", "lamp-oil"]),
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

    [Fact]
    public async Task AnswerPrecedesSimultaneousPairAndKeepsReturnNotices()
    {
        var game = await Join(await Join(await Join(GameSession.NewBundledCampaign(Save),
            "specialist"), "fighter"), "scholar");
        await Accept(game, new StartExpeditionPreparation(12));
        await Accept(game, new Dispatch(12, new PartyDraft(["fighter", "specialist"], ["lantern", "lamp-oil"]),
            "thuins-old-quarry", ExpeditionOrder.Explore) { Confirmed = true });
        await Accept(game, new Pass(13));
        await Accept(game, new Pass(14));
        var watch = game.GetView().Personas.Single(p => p.MemberId == "scholar").Watch!;
        var copy = Path.Combine(dir.FullName, "return.json");
        await game.SaveCopyAsync(copy);
        var control = await Accept(GameSession.Load(copy), new Pass(15));
        var pair = Assert.Single(control.Scenes);
        Assert.Equal("pair", pair.Type);
        var result = await Accept(game, Answer(watch, 1));
        Assert.Equal(new[] { watch.Id, pair.Id }, result.Scenes.Select(s => s.Id));
        Assert.Equal(new[] { 15, 16 }, result.Scenes.Select(s => s.Tick));
        Assert.Equal(control.View.Notices.Select(n => n.Id), result.View.Notices.Select(n => n.Id));
        Assert.Equal(control.View.TreasuryKreuzer, result.View.TreasuryKreuzer);
        Assert.Equal(result.Scenes.SelectMany(s => s.Lines),
            GameSession.Load(Save).GetView().SceneHistory.SelectMany(s => s.Lines));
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
        var group = new TravelGroup(Activity.Delve, 1, members.SetItem(0, members[0] with { Supplies = ["lantern", "lamp-oil"] }), []);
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

    private string CopyContent()
    {
        var content = Path.Combine(AppContext.BaseDirectory, "content");
        foreach (var file in Directory.EnumerateFiles(content, "*.json", SearchOption.AllDirectories))
        {
            var target = Path.Combine(dir.FullName, Path.GetRelativePath(content, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
        return Path.Combine(dir.FullName, "dialogue", "personas.json");
    }

    [Fact]
    public async Task LegacyBookAndSaveStayLinearWhenInstalledWritingChanges()
    {
        var book = CopyContent();
        File.WriteAllText(book, """
            {"version":1,"dialogues":[
                {"id":"legacy","status":"unfinished","type":"plot","trigger":"level-1",
                 "lines":[{"speaker":"specialist","text":"Hello."},{"speaker":"keeper","text":"Hello!"}]},
                {"id":"again","status":"unfinished","type":"minor","trigger":"any",
                 "lines":[{"speaker":"specialist","text":"Again?"},{"speaker":"keeper","text":"Again!"}]}]}
            """);
        var game = await Join(GameSession.NewCampaign(dir.FullName, Save), "specialist");
        Assert.Empty(game.GetView().Personas.Single().Watch!.Choices);
        await Accept(game, new SpendWatchTogether(4, "specialist"));
        var legacy = JsonNode.Parse(File.ReadAllText(Save))!["state"]!["conversations"]!;
        Assert.All(legacy["book"]!["dialogues"]!.AsArray(), scene =>
            Assert.False(scene!.AsObject().ContainsKey("choices")));
        Assert.False(legacy["history"]![0]!.AsObject().ContainsKey("reply"));
        File.Copy(Path.Combine(AppContext.BaseDirectory, "content", "dialogue", "personas.json"), book, true);
        game = GameSession.Load(Save);
        var resident = game.GetView().Personas.Single();
        Assert.Equal(1, resident.Level);
        Assert.Empty(resident.Talk!.Choices);
        Assert.Null(resident.Watch);
        var result = await Accept(game, new TalkTo(5, "specialist"));
        Assert.Equal(new[] { "legacy", "again" }, result.View.SceneHistory.Select(s => s.Id));
    }

    [Fact]
    public void InvalidChoicesAndSpeakersAreRejectedAtImport()
    {
        var book = CopyContent();
        var source = JsonNode.Parse(File.ReadAllText(book))!;
        var rows = source["dialogues"]!.AsArray();
        var dance = rows.Single(d => (string?)d!["id"] == "juliana-one-dance")!;
        var pair = rows.First(d => (string?)d!["type"] == "pair")!;
        void Reject(Action<JsonNode> edit, int version = 2)
        {
            var scene = dance.DeepClone();
            edit(scene);
            var root = new JsonObject { ["version"] = version, ["dialogues"] = new JsonArray(scene) };
            File.WriteAllText(book, root.ToJsonString());
            Assert.Throws<InvalidDataException>(() => GameSession.NewCampaign(dir.FullName, Save));
            Assert.False(File.Exists(Save));
        }
        Reject(_ => { }, 1);
        Reject(d => d["choices"] = null);
        Reject(d => d["choices"] = new JsonArray());
        Reject(d => d["choices"]!.AsArray().RemoveAt(1));
        Reject(d => d["choices"]![0]!["text"] = d["choices"]![1]!["text"]!.DeepClone());
        Reject(d => d["choices"]![0]!["lines"] = new JsonArray());
        Reject(d => d["choices"]![0]!["lines"]![0]!["speaker"] = "fighter");
        Reject(d => d["choices"]![0]!["choices"] = new JsonArray());
        Reject(d =>
        {
            foreach (var line in d["lines"]!.AsArray())
                if ((string?)line!["speaker"] == "keeper") line["speaker"] = "narrator";
        });
        Reject(d =>
        {
            d["type"] = "pair";
            d["trigger"] = "friendship";
            d["lines"] = pair["lines"]!.DeepClone();
        });
    }

    [Fact]
    public async Task ExternalDialogueIsValidatedBeforeSavingAndMissingLevelsDoNotConsumeTime()
    {
        var book = CopyContent();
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
