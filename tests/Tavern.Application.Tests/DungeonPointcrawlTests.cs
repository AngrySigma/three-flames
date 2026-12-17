using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Tavern.Application;
using Tavern.Core.Expeditions;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class DungeonPointcrawlTests : IDisposable
{
    private const string Destination = "keep-them-at-table";
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("pointcrawl-");
    private static readonly string Fixture = FixturePath("shallow");
    private static string FixturePath(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", "pointcrawl-" + name + ".json");
    private static readonly string[] Roster = ["fighter", "cleric", "archer", "specialist"];

    [Fact]
    public async Task DispatchPublishesOnlyReturnedDiscoveriesAndNeverPaysForTheParcelTwice()
    {
        string pack = Path.Combine(directory.FullName, "content.json");
        string save = Path.Combine(directory.FullName, "game.json");
        string copy = Path.Combine(directory.FullName, "copy.json");
        File.Copy(Fixture, pack);
        var game = GameSession.NewWithContent(pack, save, seed: 63);
        var draft = new PartyDraft([.. Roster], ["torch"]);
        Assert.False((await game.CommitAsync(Send(0, draft))).Committed);
        File.Delete(pack);
        game = GameSession.Load(save);
        await Commit(game, new GatherRumours(0));
        Assert.Empty(Knowledge(game).Rooms);
        Assert.Empty(Knowledge(game).Passages);
        Assert.Empty(Knowledge(game).Finds);
        await Hire(game, 1);
        await Commit(game, new StartExpeditionPreparation(2));
        await Commit(game, Send(2, draft));
        await PassTo(game, 4);
        Assert.Null(game.GetDeveloperDungeonDelve(3));
        await game.SaveCopyAsync(copy);

        foreach (var replay in new[] { game, GameSession.Load(copy) })
        {
            await PassTo(replay, 5);
            Assert.Empty(Knowledge(replay).Finds);
            Assert.Empty(Knowledge(replay).Passages);
            Assert.Empty(Assert.Single(replay.GetView().Library).Reports);
            var delve = replay.GetDeveloperDungeonDelve(3)!;
            Assert.Equal(new[] { "move", "take", "move" }, delve.Turns.Select(t => t.Action));
            Assert.Equal(new[] { 5, 4, 3 }, delve.Turns.Select(t => t.LightRemaining));
            Assert.All(delve.Turns, t => Assert.True(t.EncounterCheck));
            await PassTo(replay, 6);
            Assert.Equal("ktt-e01", Assert.Single(Knowledge(replay).Passages).Id);
            Assert.Equal("ktt-horses-stair", Assert.Single(Knowledge(replay).Finds).Id);
            var report = Assert.Single(Assert.Single(replay.GetView().Library).Reports);
            Assert.Equal((112, 48), (report.TreasureSilver, report.Settlement.TavernSilver));
            Assert.All(report.Settlement.Awards, a => Assert.Equal((1m, 16, 28), (a.Shares, a.Silver, a.TreasureXp)));
            Assert.NotNull(JournalProse.Render(replay.GetView(), new(3, 0)));
        }
        Assert.Equal(File.ReadAllBytes(save), File.ReadAllBytes(copy));

        game = GameSession.Load(save);
        await Commit(game, new StartExpeditionPreparation(6));
        await Commit(game, Send(6, new([.. Roster], ["lantern"])));
        await PassTo(game, 10);
        var second = game.GetDeveloperDungeonDelve(7)!;
        Assert.Equal(3, second.World.Objects.Single(o => o.Id == "ktt-horses-stair").Claim);
        Assert.Equal(new[] { "move", "move", "move", "search", "take", "rest", "move", "move" },
            second.Turns.Select(t => t.Action));
        Assert.Equal(16, second.Turns[^1].LightRemaining);
        var reserve = Assert.Single(game.GetView().Library[1].Reports);
        Assert.Equal((84, 36), (reserve.TreasureSilver, reserve.Settlement.TavernSilver));
        Assert.All(reserve.Settlement.Awards, a => Assert.Equal((1m, 12, 21), (a.Shares, a.Silver, a.TreasureXp)));
        Assert.DoesNotContain(reserve.Returned.SelectMany(m => m.Loot), item => item.Id == "ktt-horses-stair");
        await Commit(game, new StartExpeditionPreparation(10));
        await Commit(game, Send(10, new([.. Roster], ["lantern"])));
        await PassTo(game, 14);
        Assert.Equal(0, Assert.Single(GameSession.Load(save).GetView().Library[2].Reports).TreasureSilver);
    }

    [Theory]
    [InlineData("leave-bound", "retreat-with-cuff", false, false)]
    [InlineData("open-from-post", "retreat-with-cuff", true, false)]
    [InlineData("open-from-post", "refasten-original", false, false)]
    [InlineData("open-from-post", "fit-blank", true, true)]
    public async Task BindingChangesKeepOriginalAndBlankAsSeparatePhysicalObjects(
        string openingChoice, string followUp, bool tookCuff, bool fittedBlank)
    {
        var fixture = JsonNode.Parse(File.ReadAllText(FixturePath("bindings")))!;
        KeepOnly(fixture["stages"]![0]!["options"]!.AsArray(), openingChoice);
        KeepOnly(fixture["stages"]![1]!["options"]!.AsArray(), followUp);
        string site = Path.Combine(directory.FullName, "bindings.json");
        File.WriteAllText(site, fixture.ToJsonString());
        string save = Path.Combine(directory.FullName, "town.json");
        var game = GameSession.NewWithContent(site, save, seed: fittedBlank ? 15ul : 4ul);
        await Commit(game, new GatherRumours(0));
        await Hire(game, 1);
        await Commit(game, new StartExpeditionPreparation(2));
        await Commit(game, Send(2, new([.. Roster], ["lantern"])));
        await PassTo(game, 6);
        game = GameSession.Load(save);
        var delve = game.GetDeveloperDungeonDelve(3)!;
        var cuff = delve.World.Objects.Single(o => o.Id == "ktt-demo-silver-cuff");
        var blank = delve.World.Objects.Single(o => o.Id == "ktt-demo-blank");
        Assert.Equal(tookCuff ? null : "ktt-demo-ward", cuff.Room);
        Assert.Equal(tookCuff ? 3 : null, cuff.Claim);
        if (!tookCuff) Assert.False(cuff.Exposed);
        Assert.Equal("ktt-demo-ward", blank.Room);
        Assert.Equal(fittedBlank, blank.Bound);
        Assert.Null(blank.Claim);
        Assert.Equal(fittedBlank, delve.World.Flags.Contains("ktt-demo-blank-in-place"));
        var report = Assert.Single(game.GetView().Library[0].Reports);
        Assert.Equal(tookCuff ? 84 : 0, report.TreasureSilver);
        Assert.Equal(tookCuff ? 1 : 0, report.Returned.SelectMany(m => m.Loot).Count(i => i.Id == cuff.Id));
        if (tookCuff)
        {
            await Commit(game, new StartExpeditionPreparation(6));
            await Commit(game, Send(6, new([.. Roster], ["lantern"])));
            await PassTo(game, 10);
            Assert.DoesNotContain(game.GetView().Library[1].Reports.SelectMany(r => r.Returned).SelectMany(m => m.Loot),
                i => i.Id == cuff.Id);
        }

        static void KeepOnly(JsonArray options, string id)
        {
            for (int i = options.Count - 1; i >= 0; i--)
                if (options[i]!["id"]!.GetValue<string>() != id) options.RemoveAt(i);
        }
    }

    [Theory]
    [InlineData(859, false, 3, 6, 7)]
    [InlineData(47, true, 1, 2, -1)]
    public async Task ThirdWrestleAndSharedRescueDamageResolveBeforeTheReliefSets(
        int seed, bool injured, int held, int reliefWounds, int captiveWounds)
    {
        string save = Path.Combine(directory.FullName, "embrace.json");
        var game = GameSession.NewWithContent(FixturePath("embrace"), save, seed: (ulong)seed);
        await Commit(game, new GatherRumours(0));
        await Hire(game, 1);
        await Commit(game, new StartExpeditionPreparation(2));
        await Commit(game, new Dispatch(2, new([.. Roster], ["lantern"]), Destination, ExpeditionOrder.Explore));
        await PassTo(game, 4);
        if (injured)
        {
            // The keyed rescue blow starts with a mobile but exhausted, wounded lead.
            var boundary = JsonNode.Parse(File.ReadAllText(save))!;
            var fighter = boundary["state"]!["expeditions"]![0]!["main"]!["members"]!.AsArray()
                .Single(m => m!["id"]!.GetValue<string>() == "fighter")!;
            fighter["health"]!["wounds"] = 3;
            fighter["health"]!["stamina"] = 0;
            File.WriteAllText(save, boundary.ToJsonString());
            game = GameSession.Load(save);
        }
        await PassTo(game, 6);
        game = GameSession.Load(save);
        var delve = game.GetDeveloperDungeonDelve(3)!;
        var embrace = Assert.Single(delve.Embraces);
        Assert.Equal(("fighter", held, reliefWounds, captiveWounds, false),
            (embrace.Captive, embrace.HeldTurns, embrace.ReliefWounds, embrace.CaptiveWounds, embrace.Set));
        Assert.Equal(injured ? 4 : null, embrace.SharedDamage);
        var returned = Assert.Single(game.GetView().Library[0].Reports).Returned.Single(m => m.Id == "fighter");
        Assert.Equal(captiveWounds, returned.Health.Wounds);
        Assert.Equal(!injured, returned.Health.Mobile);
        Assert.Equal(injured, delve.World.BrokenReliefs.Contains("ktt-embrace"));
        Assert.Empty(game.GetView().Memorial);
    }

    [Fact]
    public async Task FinishedReliefCanBeRecognizedAndItsSeparateJournalDelivered()
    {
        string save = Path.Combine(directory.FullName, "relief.json");
        var game = GameSession.NewWithContent(FixturePath("embrace"), save, seed: 453);
        await Commit(game, new GatherRumours(0));
        await Hire(game, 1);
        await Commit(game, new StartExpeditionPreparation(2));
        await Commit(game, new Dispatch(2, new([.. Roster], ["lantern"]), Destination, ExpeditionOrder.Explore));
        await PassTo(game, 6);
        var embrace = Assert.Single(game.GetDeveloperDungeonDelve(3)!.Embraces);
        Assert.Equal(("fighter", 3, true), (embrace.Captive, embrace.HeldTurns, embrace.Set));
        Assert.Equal(Whereabouts.ReportedMissing, game.GetView().Roster.Single(a => a.Person.Id == embrace.Captive).Status);
        Assert.Empty(game.GetView().Memorial);

        await Commit(game, new StartExpeditionPreparation(6));
        var searchDraft = new PartyDraft(["cleric", "archer", "specialist"], [])
            { SupplyQuantities = [new("lantern", 1)] };
        await Commit(game, new SearchExpedition(6, 3, searchDraft));
        await PassTo(game, 9);
        game = GameSession.Load(save);
        Assert.Empty(game.GetView().Memorial);
        Assert.Single(game.GetView().Library[0].Reports);
        await PassTo(game, 10);
        game = GameSession.Load(save);
        Assert.Equal("fighter", Assert.Single(game.GetView().Memorial).AdventurerId);
        Assert.DoesNotContain(3, game.GetView().SearchableDepartures);
        var recovered = Assert.Single(game.GetView().Library[0].Reports.Where(r => r.JournalDelivery != null));
        Assert.Equal("fighter", recovered.JournalDelivery!.BearerId);
        Assert.Equal(7, recovered.JournalDelivery.FinderDepartureTick);
        var finder = Assert.Single(game.GetView().Library[1].Reports);
        Assert.Contains(finder.Log, o => o.Action == "DungeonDeathIdentified" && o.Subject == "fighter");
        Assert.Equal("expedition-journal-3", Assert.Single(finder.Returned.SelectMany(m => m.Loot)).Id);
    }

    [Fact]
    public async Task DeadlineRescueAndLateSkeletonUseTheSameSavedOrigin()
    {
        string save = Path.Combine(directory.FullName, "capture.json");
        var game = GameSession.NewWithContent(FixturePath("supper"), save, seed: 15);
        await Commit(game, new GatherRumours(0));
        await Hire(game, 1);
        await Commit(game, new StartExpeditionPreparation(2));
        await Commit(game, new Dispatch(2, new([.. Roster], ["lantern"]), Destination, ExpeditionOrder.Explore));
        await PassTo(game, 5);
        Assert.Empty(Knowledge(game).Rescues);
        Assert.Empty(game.GetView().Library[0].Reports);
        game = GameSession.Load(save);
        await PassTo(game, 6);
        var lead = Assert.Single(Knowledge(game).Rescues);
        Assert.Equal(new DungeonKnownRescue(3, "fighter", "ktt-supper-hall"), lead);
        Assert.Contains("ktt-service-reply-cue", Knowledge(game).CueIds);
        Assert.Contains("ktt-cup-leak-cue", Knowledge(game).CueIds);
        Assert.Equal(Whereabouts.ReportedMissing, game.GetView().Roster.Single(a => a.Person.Id == lead.PersonId).Status);

        var searchDraft = new PartyDraft(["cleric", "archer", "specialist"], [])
            { SupplyQuantities = [new("lantern", 1)] };
        string late = Path.Combine(directory.FullName, "late.json");
        await game.SaveCopyAsync(late);

        await PassTo(game, 10);
        await Commit(game, new StartExpeditionPreparation(10));
        await Commit(game, new SearchExpedition(10, 3, searchDraft));
        await PassTo(game, 12);
        string copy = Path.Combine(directory.FullName, "rescue-copy.json");
        await game.SaveCopyAsync(copy);
        var replay = GameSession.Load(copy);
        foreach (var run in new[] { game, replay })
        {
            await PassTo(run, 13);
            var trip = run.GetDeveloperDungeonDelve(11)!;
            Assert.Equal(13, trip.Tick);
            Assert.Equal(new[] { "move", "show-cover", "move", "repair", "divert", "fill", "rest", "move" },
                trip.Turns.Select(t => t.Action));
            Assert.Equal("ktt-service-sill", trip.Turns[6].Location);
            Assert.DoesNotContain(trip.Turns.Skip(6), t => t.Location == "ktt-e21");
            Assert.Single(Knowledge(run).Rescues);
            await PassTo(run, 14);
            var original = run.GetView().Library[0];
            Assert.Contains(original.Reports.SelectMany(r => r.Returned), m => m.Id == lead.PersonId);
            Assert.Contains(original.Reports.SelectMany(r => r.Log), o => o.Action == "Rescued" && o.Actor == lead.PersonId);
            Assert.Contains(run.GetView().Library[1].Reports.SelectMany(r => r.Log),
                o => o.Action == "FreedCaptive" && o.Subject == lead.PersonId);
            Assert.Empty(Knowledge(run).Rescues);
        }
        Assert.Equal(File.ReadAllBytes(save), File.ReadAllBytes(copy));

        game = GameSession.Load(late);
        await PassTo(game, 11);
        await Commit(game, new StartExpeditionPreparation(11));
        await Commit(game, new SearchExpedition(11, 3, searchDraft));
        await PassTo(game, 13);
        game = GameSession.Load(late);
        Assert.Empty(game.GetView().Memorial);
        Assert.Single(game.GetView().Library[0].Reports);
        await PassTo(game, 14);
        var lateTrip = game.GetDeveloperDungeonDelve(12)!;
        var skeleton = Assert.Single(lateTrip.Fights);
        Assert.True(skeleton.Won);
        Assert.Contains("3-fighter", skeleton.Id);
        Assert.Empty(game.GetView().Library[0].Reports.Where(r => r.JournalDelivery != null));
        await PassTo(game, 15);
        game = GameSession.Load(late);
        var journal = Assert.Single(game.GetView().Library[0].Reports.Where(r => r.JournalDelivery != null));
        Assert.Equal(lead.PersonId, journal.JournalDelivery!.BearerId);
        Assert.Equal(12, journal.JournalDelivery.FinderDepartureTick);
        var returned = Assert.Single(game.GetView().Library[1].Reports);
        Assert.Equal(0, returned.TreasureSilver);
        Assert.Equal(0, returned.Settlement.Awards.Sum(a => a.TreasureXp));
        Assert.True(returned.Settlement.Awards.Sum(a => a.CombatXp) > 0);
        Assert.Equal("expedition-journal-3", Assert.Single(returned.Returned.SelectMany(m => m.Loot)).Id);
    }

    [Theory]
    [InlineData("\"to\": \"ktt-dare-stair\"", "\"to\": \"missing-room\"")]
    [InlineData("\"id\": \"ktt-e02\"", "\"id\": \"ktt-e01\"")]
    [InlineData("\"stage\": \"ktt-search-seam\"", "\"stage\": \"absent-stage\"")]
    [InlineData("\"failure\": { \"effects\"", "\"failure\": { \"next\": \"ktt-search-seam\", \"effects\"")]
    public void RejectsInconsistentGraphsBeforeMakingASave(string original, string invalid)
    {
        string pack = Path.Combine(directory.FullName, "bad.json");
        string save = Path.Combine(directory.FullName, "game.json");
        File.WriteAllText(pack, File.ReadAllText(Fixture).Replace(original, invalid));
        Assert.Throws<InvalidDataException>(() => GameSession.NewWithContent(pack, save));
        Assert.False(File.Exists(save));
    }

    private static DungeonKnowledgeView Knowledge(GameSession game) =>
        game.GetView().Destinations.Single(d => d.Id == Destination).DungeonKnowledge!;

    private static Dispatch Send(int tick, PartyDraft draft) => new(tick, draft, Destination, ExpeditionOrder.Explore)
        { Briefing = new(ExpeditionGoal.GetTheGold) };

    private static async Task Hire(GameSession game, int tick)
    {
        await Commit(game, new StartRecruitment(tick));
        foreach (string member in Roster)
            Assert.Equal(TownOutcome.Hired, (await Commit(game, new Offer(tick, member, OfferTerms.Improved))).Outcome);
        await Commit(game, new FinishRecruitment(tick));
    }

    private static async Task PassTo(GameSession game, int tick)
    {
        while (game.GetView().Time.Tick < tick) await Commit(game, new Pass(game.GetView().Time.Tick));
    }

    private static async Task<CommandResult> Commit(GameSession game, TownCommand command)
    {
        var result = await game.CommitAsync(command);
        Assert.True(result.Committed, result.Error);
        return result;
    }

    public void Dispose() => directory.Delete(true);
}
