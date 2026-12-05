using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Tavern.Application;
using Tavern.Core.Expeditions;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class ExpeditionSessionTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("three-flames-expedition-");
    public void Dispose() => directory.Delete(true);

    private async Task<GameSession> Depart(ulong seed)
    {
        var g = GameSession.New(Path.Combine(directory.FullName, "live.json"), seed);
        Assert.Equal(TownOutcome.SearchStarted, (await g.CommitAsync(new StartRecruitment(0))).Outcome);
        foreach (var member in new[] { "fighter", "archer" })
            Assert.Equal(TownOutcome.Hired, (await g.CommitAsync(new Offer(0, member, OfferTerms.Improved))).Outcome);
        await g.CommitAsync(new FinishRecruitment(0));
        var draft = new PartyDraft(["fighter", "archer"], ["rope", "torch", "rations"]);
        var dispatch = new Dispatch(1, draft);
        Assert.Null(g.Validate(dispatch));
        var result = await g.CommitAsync(dispatch);
        Assert.Equal(TownOutcome.Dispatched, result.Outcome);
        Assert.All(result.View.Roster, m => Assert.Equal(Whereabouts.Away, m.Status));
        Assert.False((await g.CommitAsync(dispatch with { ExpectedTick = 2 })).Committed);
        Assert.Null(g.PreviewParty(draft).Party);
        Assert.Empty(result.View.Library.Single().Reports);
        Assert.DoesNotContain(result.View.Stock, s => s.Id == "rope");
        return g;
    }

    private static async Task PassTo(GameSession g, int end)
    {
        while (g.GetView().Time.Tick < end)
            Assert.Equal(TownOutcome.Passed, (await g.CommitAsync(new Pass(g.GetView().Time.Tick))).Outcome);
    }

    [Fact]
    public async Task SurfaceCheckpointReplaysTheSevenWatchReturn()
    {
        var live = await Depart(121);
        await PassTo(live, 5);
        Assert.Empty(live.GetView().Library.Single().Reports);
        Assert.Empty(live.GetView().KnownLocations);
        Assert.All(live.GetView().Roster, m => Assert.Null(m.Condition));

        var copy = Path.Combine(directory.FullName, "surface.json");
        await live.SaveCopyAsync(copy);
        var replay = GameSession.Load(copy);
        foreach (var g in new[] { live, replay })
        {
            await PassTo(g, 7);
            Assert.Empty(g.GetView().Library.Single().Reports);
            await PassTo(g, 8);
            var view = g.GetView();
            var entry = Assert.Single(view.Library);
            Assert.Equal(2, entry.DepartureTick);
            var report = Assert.Single(entry.Reports);
            Assert.Equal(8, report.ReturnTick);
            Assert.Equal(2, report.Returned.Length);
            Assert.Empty(report.Missing);
            Assert.False(report.SideReport);
            Assert.Contains(report.Log, o => o.Tick == 5 && o.Action == "WolfBite" && o.Value == -1);
            Assert.Contains(report.Log, o => o.Tick == 5 && o.Action == "PickedUpCasualty" && o.Actor == "archer" && o.Subject == "fighter");
            Assert.Contains(report.Log, o => o.Tick == 5 && o.Action == "DungeonChaseEnded" && o.Location == "quarry-entrance");
            Assert.Contains(report.Log, o => o.Tick == 6 && o.Action == "RegainedMobility" && o.Actor == "fighter");
            Assert.Equal(new[] { 3, 4 }, report.Log.Where(o => o.Action == "TravelOut").Select(o => o.Tick));
            Assert.Equal(new[] { 7, 8 }, report.Log.Where(o => o.Action == "TravelHome").Select(o => o.Tick));
            var fighter = Assert.Single(view.Roster, m => m.Person.Id == "fighter");
            Assert.Equal(-1, fighter.Condition!.Wounds);
            Assert.True(fighter.Condition.Mobile && fighter.Condition.NeedsTreatment);
            Assert.Contains(view.Stock, s => s.Id == "rope");
            Assert.DoesNotContain(view.Stock, s => s.Id is "torch" or "rations");
        }
        Assert.Equal(JsonSerializer.Serialize(live.GetView()), JsonSerializer.Serialize(replay.GetView()));
        Assert.Equal(File.ReadAllText(Path.Combine(directory.FullName, "live.json")), File.ReadAllText(copy));
    }

    [Fact]
    public async Task MissingFighterBringsASeparateDatedAccountToTheSameEntry()
    {
        var g = await Depart(164);
        await PassTo(g, 7);
        var view = g.GetView();
        var main = Assert.Single(Assert.Single(view.Library).Reports);
        Assert.Equal(7, main.ReturnTick);
        Assert.Equal("archer", Assert.Single(main.Returned).Id);
        Assert.Equal("fighter", Assert.Single(main.Missing));
        Assert.Contains(main.Log, o => o.Action == "FledAtRoundStart" && o.Actor == "fighter");
        Assert.DoesNotContain("old-kiln", JsonSerializer.Serialize(view));
        Assert.Equal(Whereabouts.ReportedMissing, view.Roster.Single(m => m.Person.Id == "fighter").Status);
        string copy = Path.Combine(directory.FullName, "missing.json");
        await g.SaveCopyAsync(copy);
        g = GameSession.Load(copy);

        await PassTo(g, 8);
        Assert.DoesNotContain("old-kiln", JsonSerializer.Serialize(g.GetView()));
        // Start another expedition as the independent witness reaches town:
        // the earlier worker must preserve the new dispatch and correct stock.
        var second = await g.CommitAsync(new Dispatch(8, new PartyDraft(["archer"], [])));
        Assert.True(second.Committed);
        var notice = Assert.Single(second.Arrivals);
        Assert.True(notice.SideReport);
        Assert.Equal(9, notice.ReturnedAt.Tick);
        Assert.Equal("fighter", Assert.Single(notice.MemberIds));
        view = second.View;
        Assert.Equal(2, view.Library.Length);
        var reports = view.Library[0].Reports;
        Assert.Equal(2, reports.Length);
        Assert.Equal(JsonSerializer.Serialize(main), JsonSerializer.Serialize(reports[0]));
        Assert.True(reports[1].SideReport);
        Assert.Equal(9, reports[1].ReturnTick);
        Assert.Empty(reports[1].Missing);
        Assert.Contains(reports[1].Log, o => o.Action == "FledAtRoundStart");
        Assert.DoesNotContain(reports[1].Log, o => o.Action == "PartyFlightAtRoundStart");
        Assert.Contains("old-kiln", view.KnownLocations);
        Assert.Empty(view.Library[1].Reports);
    }

    [Fact]
    public async Task ExpiredApplicantsCannotBargainInTheNextSearch()
    {
        var g = GameSession.New(seed: 1555);
        await g.CommitAsync(new StartRecruitment(0));
        await g.CommitAsync(new Offer(0, "fighter", OfferTerms.Standard));
        await g.CommitAsync(new FinishRecruitment(0));
        await g.CommitAsync(new StartRecruitment(1));
        Assert.False((await g.CommitAsync(new Offer(1, "fighter", OfferTerms.Improved))).Committed);
        Assert.Contains(g.GetView().Applicants, a => a.Person.Id == "fighter@2");
        Assert.True((await g.CommitAsync(new Offer(1, "fighter@2", OfferTerms.Improved))).Committed);
        await g.CommitAsync(new FinishRecruitment(1));
        Assert.Equal(2, g.GetView().Time.Tick);
    }

    [Fact]
    public async Task ExistingTownSavePreservesHiresAndTheClock()
    {
        string path = Path.Combine(directory.FullName, "legacy.json");
        File.WriteAllText(path, """
            {"save_version":1,"rules_version":"town-1","content_version":"town-fixtures-1",
             "state":{"tick":3,"campaign_seed":1555,"town_random":13064056694810537617,
                      "negotiations":{"fighter":{"acceptance_roll":10,"morale_roll":13,"terms":1}}}}
            """);
        var g = GameSession.Load(path);
        Assert.Equal("fighter", Assert.Single(g.GetView().Roster).Person.Id);
        Assert.True((await g.CommitAsync(new StartRecruitment(3))).Committed);
        Assert.DoesNotContain(g.GetView().Applicants, a => a.Person.Id == "fighter");
        Assert.True((await g.CommitAsync(new Offer(3, "archer", OfferTerms.Standard))).Committed);
        await g.CommitAsync(new FinishRecruitment(3));
        Assert.Equal(2, GameSession.Load(path).GetView().Roster.Length);
    }
}
