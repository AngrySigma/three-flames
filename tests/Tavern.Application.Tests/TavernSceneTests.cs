using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Tavern.Application;
using Tavern.Core.Expeditions;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class TavernSceneTests : IDisposable
{
    private readonly DirectoryInfo dir = Directory.CreateTempSubdirectory("tavern-scenes-");
    private string Save => Path.Combine(dir.FullName, "game.json");
    public void Dispose() => dir.Delete(true);

    private static async Task Commit(GameSession game, TownCommand command)
    {
        var result = await game.CommitAsync(command);
        Assert.True(result.Committed, result.Error);
    }

    private async Task<GameSession> ReturnFromQuarries(ulong seed, int count)
    {
        var game = GameSession.NewBundledCampaign(seed: seed);
        await Commit(game, new StartRecruitment(0));
        foreach (var a in game.GetView().Applicants.Where(a => a.Person.Level == 1).Take(4))
            await Commit(game, new Offer(0, a.Person.Id, OfferTerms.Improved));
        await Commit(game, new FinishRecruitment(0));
        for (int visit = 0; visit < count; visit++)
        {
            var view = game.GetView();
            int tick = view.Time.Tick;
            var ids = view.Roster.Where(h => h.Status == Whereabouts.InTown && h.Condition?.Mobile == true)
                .Select(h => h.Person.Id);
            await Commit(game, new StartExpeditionPreparation(tick));
            await Commit(game, new Dispatch(tick, new PartyDraft([.. ids], ["lantern"]),
                visit == 0 ? "thuins-old-quarry" : "ktt-old-quarry", ExpeditionOrder.Explore));
            for (int i = 1; i <= 3; i++) await Commit(game, new Pass(tick + i));
        }
        await game.SaveCopyAsync(Save);
        return GameSession.Load(Save);
    }

    [Fact]
    public async Task FirstFuneralNeedsAWitnessAndCanOnlyHappenOnce()
    {
        Assert.NotNull(GameSession.NewBundledCampaign().Validate(new HoldFuneral(0)));
        var game = await ReturnFromQuarries(93, 2);
        Assert.Single(game.GetView().Memorial);
        Assert.True(game.GetView().CanHoldFuneral);
        await Commit(game, new HoldFuneral(9));
        game = GameSession.Load(Save);
        Assert.Equal(10, game.GetView().Time.Tick);
        Assert.NotNull(game.Validate(new HoldFuneral(10)));
        Assert.Contains(game.GetView().Notices, n => n.Title == "A place left empty");
    }
}
