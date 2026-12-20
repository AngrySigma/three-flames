using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Tavern.Application;
using Tavern.Core.Expeditions;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class LinkedCampaignTests : IDisposable
{
    private const string Small = "thuins-old-quarry", Large = "ktt-old-quarry";
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("sterzing-campaign-");
    private string Save => Path.Combine(directory.FullName, "town.json");
    private GameSession Start(ulong seed = 4) => GameSession.NewCampaign(Path.Combine(AppContext.BaseDirectory, "content"), Save, seed);
    public void Dispose() => directory.Delete(true);

    [Fact]
    public async Task StartingKnowledgeAndTownRumoursCannotBypassTheMarker()
    {
        var game = Start();
        for (int i = 0; i < 10; ++i)
        {
            var view = game.GetView();
            Assert.Equal(Small, Assert.Single(view.Destinations).Id);
            Assert.Equal(Small, Assert.Single(view.RegionalMap.Routes).DestinationId);
            Assert.Contains("thuins-mouth", view.KnownLocations);
            Assert.DoesNotContain("ktt-mouth", view.KnownLocations);
            Assert.NotEmpty(view.EquipmentSellers);
            Assert.NotEmpty(view.StandingApplicants);
            Assert.True((await game.CommitAsync(new GatherRumours(view.Time.Tick))).Committed);
            game = GameSession.Load(Save);
        }
        Assert.NotEmpty(game.GetView().Rumours);
    }

    private async Task<GameSession> Recruit(ulong seed)
    {
        var game = Start(seed);
        Assert.True((await game.CommitAsync(new StartRecruitment(0))).Committed);
        foreach (var a in game.GetView().Applicants.Where(a => a.Person.Level == 1).Take(4))
            Assert.True((await game.CommitAsync(new Offer(0, a.Person.Id, OfferTerms.Improved))).Committed);
        Assert.True((await game.CommitAsync(new FinishRecruitment(0))).Committed);
        return GameSession.Load(Save);
    }

    [Fact]
    public async Task BathScoreboardLeadsToOneSearchableDepositInAnExistingRoom()
    {
        var game = await Recruit(902);
        for (int visit = 0; visit < 4; visit++)
        {
            var view = game.GetView();
            var party = new PartyDraft([.. view.Roster.Where(h => h.Status == Whereabouts.InTown &&
                h.Condition?.Mobile == true).Select(h => h.Person.Id)], ["lantern"]);
            int tick = view.Time.Tick;
            Assert.True((await game.CommitAsync(new StartExpeditionPreparation(tick))).Committed);
            Assert.True((await game.CommitAsync(new Dispatch(tick, party, visit == 0 ? Small : Large, ExpeditionOrder.Explore)
                { Briefing = new(ExpeditionGoal.Explore, Caution: ExpeditionCaution.Bold) })).Committed);
            for (int i = 0; i < 3; i++)
                Assert.True((await game.CommitAsync(new Pass(game.GetView().Time.Tick))).Committed);
            game = GameSession.Load(Save);
        }
        var reports = game.GetView().Library.SelectMany(e => e.Reports).SelectMany(r => r.Log).ToList();
        int bearing = reports.FindIndex(o => o.Subject == "ktt-bath-silt-bearing");
        int sift = reports.FindIndex(o => o.Subject == "ktt-sift-bath-silt-cue");
        Assert.True(bearing >= 0 && sift > bearing);
        var find = Assert.Single(reports, o => o.Action == "DungeonPickupTaken" && o.Subject == "ktt-horses-basin-silt");
        Assert.Equal("ktt-baths", find.Location);
        Assert.Equal(126, find.Value);
    }

    [Fact]
    public async Task OnlyAnAccountFromTheForkOpensTheSecondDungeonInTheSameTown()
    {
        var game = await Recruit(4);
        int Tick() => game.GetView().Time.Tick;
        async Task Commit(TownCommand command)
        {
            var result = await game.CommitAsync(command);
            Assert.True(result.Committed, result.Error);
            game = GameSession.Load(Save);
        }

        PartyDraft Party() => new([.. game.GetView().Roster.Where(h => h.Status == Whereabouts.InTown)
            .Select(h => h.Person.Id)], ["lantern"]);
        await Commit(new StartExpeditionPreparation(Tick()));
        foreach (string hidden in new[] { Large, "small-site", "old-quarry" })
            Assert.False((await game.CommitAsync(new Dispatch(Tick(), Party(), hidden, ExpeditionOrder.Explore))).Committed);
        await Commit(new Dispatch(Tick(), Party(), Small, ExpeditionOrder.Explore));
        int departure = Tick();
        await Commit(new Pass(Tick()));
        await Commit(new Pass(Tick()));
        Assert.Equal(Small, Assert.Single(game.GetView().Destinations).Id);
        Assert.Empty(Assert.Single(game.GetView().Library).Reports);
        await Commit(new Pass(Tick()));
        var returned = game.GetView();
        var report = Assert.Single(Assert.Single(returned.Library).Reports);
        Assert.Contains(report.Log, o => o.Action == "ReadSplitBlockMarker" && o.Location == "thuins-cart-fork");
        var prose = JournalProse.Render(returned, new(departure, 0))!;
        Assert.Contains(prose.Days.SelectMany(d => d.Watches).SelectMany(w => w.Lines),
            line => line.Contains("split block", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(2, returned.Destinations.Length);
        Assert.Equal(2, returned.RegionalMap.Routes.Length);
        Assert.Contains("ktt-mouth", returned.KnownLocations);
        Assert.Empty(returned.Destinations.Single(d => d.Id == Large).DungeonKnowledge!.Passages);
        await Commit(new StartExpeditionPreparation(Tick()));
        await Commit(new Dispatch(Tick(), Party(), Large, ExpeditionOrder.Explore));
        for (int i = 0; i < 3; ++i) await Commit(new Pass(Tick()));
        var after = game.GetView();
        Assert.NotEmpty(after.Library.Single(e => e.Destination == Large).Reports);
        Assert.NotEmpty(after.Destinations.Single(d => d.Id == Large).DungeonKnowledge!.Passages);
        Assert.NotEmpty(after.EquipmentSellers);
    }
}
