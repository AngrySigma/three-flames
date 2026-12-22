using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Tavern.Application;
using Tavern.Core.Simulation;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class TownSessionTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("three-flames-town-");
    private string SavePath => Path.Combine(directory.FullName, "town.json");
    public void Dispose() => directory.Delete(recursive: true);

    [Fact]
    public async Task PassClosesEachWatchOnceAndReloadsAtMorning()
    {
        var game = GameSession.New(SavePath);
        Assert.Empty(game.GetView().Roster);
        foreach (Watch expected in new[] { Watch.Morning, Watch.Afternoon, Watch.Evening, Watch.Night })
        {
            var time = game.GetView().Time;
            Assert.Equal(expected, time.Watch);
            var cmd = new Pass(time.Tick);
            Assert.Null(game.Validate(cmd));
            Assert.Equal(time, game.GetView().Time);
            var commits = await Task.WhenAll(Enumerable.Range(0, 4)
                .Select(_ => Task.Run(() => game.CommitAsync(cmd))));
            Assert.Single(commits, result => result.Committed);
        }
        var reopened = GameSession.Load(SavePath).GetView();
        Assert.Equal(new TownClock(4), reopened.Time);
        Assert.Equal(Watch.Morning, reopened.Time.Watch);
        Assert.Equal(1, reopened.Time.DayIndex);
        Assert.Equal(3, GameSession.Load(SavePath + ".bak").GetView().Time.Tick);
    }

    [Fact]
    public async Task RefusalAndRevisionKeepPrivateRollsAcrossReload()
    {
        var game = GameSession.New(SavePath);
        Assert.Empty(game.GetView().Applicants);
        Assert.False((await game.CommitAsync(new Offer(0, "fighter", OfferTerms.Standard))).Committed);
        await game.CommitAsync(new StartRecruitment(0));
        Assert.Equal(TownOutcome.Refused, (await game.CommitAsync(new Offer(0, "fighter", OfferTerms.Standard))).Outcome);
        string copy = Path.Combine(directory.FullName, "copy.json");
        await game.SaveCopyAsync(copy);
        var originalState = ReadState(SavePath);
        var rolls = originalState.GetProperty("negotiations").GetProperty("fighter");
        Assert.Equal(10, rolls.GetProperty("acceptance_roll").GetInt32());
        Assert.Equal(13, rolls.GetProperty("morale_roll").GetInt32());

        foreach (var branch in new[] { game, GameSession.Load(copy) })
        {
            Assert.Equal(TownOutcome.Refused, (await branch.CommitAsync(new Offer(0, "fighter", OfferTerms.Standard))).Outcome);
            var offer = new Offer(0, "fighter", OfferTerms.Improved);
            var hire = await branch.CommitAsync(offer);
            Assert.Equal(TownOutcome.Hired, hire.Outcome);
            Assert.Equal(1, Assert.Single(hire.View.Roster).Person.Level);
            Assert.DoesNotContain("morale", JsonSerializer.Serialize(hire), StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("roll", JsonSerializer.Serialize(hire), StringComparison.OrdinalIgnoreCase);
            Assert.False((await branch.CommitAsync(offer)).Committed);
            Assert.False((await branch.CommitAsync(new Pass(0))).Committed);
            Assert.Equal(0, branch.GetView().Time.Tick);
            Assert.Equal(TownOutcome.SearchFinished, (await branch.CommitAsync(new FinishRecruitment(0))).Outcome);
            Assert.Empty(branch.GetView().Applicants);
            Assert.Equal(1, branch.GetView().Time.Tick);
        }
        Assert.Equal(File.ReadAllText(SavePath), File.ReadAllText(copy));
        var final = ReadState(copy);
        Assert.Equal(originalState.GetProperty("town_random").GetUInt64(), final.GetProperty("town_random").GetUInt64());
        Assert.Equal(13, final.GetProperty("negotiations").GetProperty("fighter").GetProperty("morale_roll").GetInt32());
    }

    [Fact]
    public async Task FailedAutosaveLeavesTheOfferAvailableAtTheSameWatch()
    {
        var slot = directory.CreateSubdirectory("slot").FullName;
        var path = Path.Combine(slot, "town.json");
        var game = GameSession.New(path);
        await game.CommitAsync(new StartRecruitment(0));
        Directory.Move(slot, slot + ".offline");

        var offer = new Offer(0, "fighter", OfferTerms.Standard);
        await Assert.ThrowsAnyAsync<IOException>(() => game.CommitAsync(offer));
        Assert.Equal(0, game.GetView().Time.Tick);
        Assert.Null(game.GetView().Applicants.Single(a => a.Person.Id == "fighter").LastRefusedTerms);

        Directory.Move(slot + ".offline", slot);
        Assert.Equal(TownOutcome.Refused, (await game.CommitAsync(offer)).Outcome);
        Assert.Equal(0, GameSession.Load(path).GetView().Time.Tick);
        await game.CommitAsync(new FinishRecruitment(0));
        Assert.Equal(1, GameSession.Load(path).GetView().Time.Tick);
    }

    [Fact]
    public async Task PackingPreservesWearersAndTheBestAchievablePaceInTown()
    {
        var game = GameSession.New();
        await game.CommitAsync(new StartRecruitment(0));
        await game.CommitAsync(new Offer(0, "fighter", OfferTerms.Improved));
        await game.CommitAsync(new Offer(0, "archer", OfferTerms.Standard));
        await game.CommitAsync(new FinishRecruitment(0));
        var stock = new PartyDraft(["fighter"], ["rope", "torch", "lantern", "rations", "pole"]);
        Assert.Equal(30, game.PreviewParty(stock).Party!.FeetPerTurn);

        var party = game.PreviewParty(stock with { MemberIds = ["archer", "fighter"] }).Party!;
        Assert.Equal(new[] { "fighter", "archer" }, party.Formation.Select(c => c.Member.Id));
        Assert.Contains(party.Formation[0].Member.Equipped, i => i.Id == "harness");
        Assert.Equal("bow", Assert.Single(party.Formation[1].Member.Equipped).Id);
        Assert.Equal(stock.SupplyIds.Order(), party.Formation.SelectMany(c => c.Supplies).Select(i => i.Id).Order());
        Assert.Equal(90, party.FeetPerTurn);
        Assert.Equal(party.Formation.Min(c => c.FeetPerTurn), party.FeetPerTurn);

        Assert.Null(game.PreviewParty(new(["fighter", "fighter"], ["rope"])).Party);
        Assert.Null(game.PreviewParty(new(["fighter"], ["rope", "rope"])).Party);
        Assert.Null(game.PreviewParty(new(["scholar"], [])).Party);
        Assert.Null(game.PreviewParty(new(["fighter"], ["bow"])).Party);
        Assert.Equal(1, game.GetView().Time.Tick);
        Assert.Equal(2, game.GetView().Roster.Length);
    }

    private static JsonElement ReadState(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        return document.RootElement.GetProperty("state").Clone();
    }
}
