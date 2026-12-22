using System;
using System.IO;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Tavern.Application;
using Tavern.Core.Expeditions;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class RathausTests : IDisposable
{
    private const string PetitionId = "test-small-site-chamber";
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("rathaus-");
    private string Save => Path.Combine(folder.FullName, "town.json");
    private string Copy => Path.Combine(folder.FullName, "copy.json");

    public void Dispose() => folder.Delete(true);

    [Fact]
    public async Task LearnThenClaimOnSeparateVisitsAndReplayBothAfterReload()
    {
        var game = await DispatchSmallSite();
        Assert.False(game.GetView().Rathaus.CanInquire);
        Assert.True(game.GetView().Rathaus.HasNewPetitions);
        Assert.Empty(game.GetView().Rathaus.Petitions);
        await Commit(game, new StartTownVisit(2, Rathaus.SiteId));
        Assert.True(game.GetView().Rathaus.CanInquire);
        Assert.True(game.GetView().Rathaus.HasNewPetitions);
        Assert.Empty(game.GetView().Rathaus.Petitions);
        await RejectWithoutChangingSave(game, Save, Claim(2), "Learn about that petition on an inquiry visit first.");
        await game.SaveCopyAsync(Copy);

        foreach (string path in new[] { Save, Copy })
        {
            game = GameSession.Load(path);
            Assert.Equal(2, game.GetView().Time.Tick);
            Assert.Equal(Rathaus.SiteId, game.GetView().ActiveTownVisit?.Id);
            Assert.True(game.GetView().Rathaus.HasNewPetitions);
            Assert.Empty(game.GetView().Rathaus.Petitions);
            var inquiry = await Commit(game, Inquire(2));
            Assert.Equal((TownOutcome.VisitFinished, 3), (inquiry.Outcome, inquiry.View.Time.Tick));
            Assert.Equal(PetitionId, Assert.Single(inquiry.RathausVisit!.Learned).Id);
            Assert.False(inquiry.RathausVisit.NoNewPetitions);
            Assert.False(inquiry.View.Rathaus.HasNewPetitions);
            var learned = Assert.Single(inquiry.View.Rathaus.Petitions);
            Assert.Equal((3, false), (learned.LearnedTick, learned.CanClaim));
            Assert.Equal(RathausPetitionStatus.Open, learned.Status);
            Assert.Equal(SmallSite.Chamber, learned.Petition.RequiredLocationId);
            Assert.Null(learned.ClaimedTick);

            await Commit(game, new Pass(3));
            Assert.Empty(Assert.Single(game.GetView().Library).Reports);
            Assert.False(Assert.Single(game.GetView().Rathaus.Petitions).CanClaim);
            await Commit(game, new Pass(4));
            var beforeClaim = game.GetView();
            var ready = Assert.Single(beforeClaim.Rathaus.Petitions);
            Assert.True(ready.CanClaim);
            Assert.Equal(RathausPetitionStatus.Open, ready.Status);
            await Commit(game, new StartTownVisit(5, Rathaus.SiteId));
            Assert.Null(game.Validate(Claim(5)));
            game = GameSession.Load(path);
            Assert.Equal((5, Rathaus.SiteId, beforeClaim.TreasuryKreuzer),
                (game.GetView().Time.Tick, game.GetView().ActiveTownVisit?.Id, game.GetView().TreasuryKreuzer));
            Assert.Null(Assert.Single(game.GetView().Rathaus.Petitions).ClaimedTick);

            var reward = await Commit(game, Claim(5));
            Assert.Equal((TownOutcome.VisitFinished, 6), (reward.Outcome, reward.View.Time.Tick));
            Assert.Equal(PetitionId, reward.RathausVisit!.Claimed!.Id);
            Assert.Equal(12, reward.RathausVisit.Claimed.RewardSilver);
            Assert.Equal(beforeClaim.TreasuryKreuzer + 720, reward.View.TreasuryKreuzer);
            var claimed = Assert.Single(GameSession.Load(path).GetView().Rathaus.Petitions);
            Assert.Equal(new RathausRewardReceipt(6, 12), claimed.Reward);
            Assert.Equal(RathausPetitionStatus.Paid, claimed.Status);
            Assert.False(claimed.CanClaim);
            await RejectWithoutChangingSave(game, path, Claim(5), "This action does not belong to the current watch.");
            await Commit(game, new StartTownVisit(6, Rathaus.SiteId));
            await RejectWithoutChangingSave(game, path, Claim(6), "This petition's reward has already been claimed.");
            var nothingNew = await Commit(game, Inquire(6));
            Assert.True(nothingNew.RathausVisit!.NoNewPetitions);
            Assert.Equal(reward.View.TreasuryKreuzer, nothingNew.View.TreasuryKreuzer);
        }
        Assert.Equal(File.ReadAllBytes(Save), File.ReadAllBytes(Copy));
    }

    [Fact]
    public async Task APrivateDiscoveryBecomesAClaimRequirementOnlyAfterTheReportArrives()
    {
        var game = await DispatchSmallSite();
        await Commit(game, new StartTownVisit(2, Rathaus.SiteId));
        await Commit(game, Inquire(2));
        await Commit(game, new Pass(3));
        Assert.NotEmpty(game.GetDeveloperDecisions(2));
        Assert.Empty(Assert.Single(game.GetView().Library).Reports);
        await Commit(game, new StartTownVisit(4, Rathaus.SiteId));
        game = GameSession.Load(Save);
        Assert.False(Assert.Single(game.GetView().Rathaus.Petitions).CanClaim);
        await RejectWithoutChangingSave(game, Save, Claim(4), "This petition's requirement has not been met.");
        var closed = await Commit(game, new FinishTownVisit(4));
        Assert.Null(closed.RathausVisit);
        Assert.Equal(5, Assert.Single(closed.Arrivals).ReturnedAt.Tick);
        var petition = Assert.Single(closed.View.Rathaus.Petitions);
        Assert.True(petition.CanClaim);
        Assert.Null(petition.ClaimedTick);
    }

    [Fact]
    public async Task EarlierSavedRathausVisitCanFinishAnEmptyInquiry()
    {
        var game = GameSession.New(Save, firstPlayable: true);
        Assert.False(game.GetView().Rathaus.CanInquire);
        Assert.False(game.GetView().Rathaus.HasNewPetitions);
        await RejectWithoutChangingSave(game, Save, Inquire(0), "No town visit is open.");
        await Commit(game, new StartTownVisit(0, "smithy"));
        await RejectWithoutChangingSave(game, Save, Inquire(0), "Open a Rathaus visit first.");
        await Commit(game, new FinishTownVisit(0));
        await Commit(game, new StartTownVisit(1, Rathaus.SiteId));
        var file = JsonNode.Parse(File.ReadAllText(Save))!;
        file["save_version"] = 23;
        file["rules_version"] = "expedition-preparation-2";
        file["state"]!.AsObject().Remove("rathaus_petitions");
        File.WriteAllText(Save, file.ToJsonString());

        game = GameSession.Load(Save);
        var opening = game.GetView();
        Assert.Equal((1, Rathaus.SiteId), (opening.Time.Tick, opening.ActiveTownVisit?.Id));
        Assert.True(opening.Rathaus.CanInquire);
        Assert.False(opening.Rathaus.HasNewPetitions);
        var result = await Commit(game, Inquire(1));
        Assert.Equal((2, opening.TreasuryKreuzer), (result.View.Time.Tick, result.View.TreasuryKreuzer));
        Assert.True(result.RathausVisit!.NoNewPetitions);
        Assert.Empty(result.View.Rathaus.Petitions);
        Assert.False(result.View.Rathaus.CanInquire);
    }

    private async Task<GameSession> DispatchSmallSite()
    {
        var game = GameSession.New(Save, seed: 107, firstPlayable: true, rathausFixture: true);
        await Commit(game, new StartRecruitment(0));
        foreach (string id in new[] { "fighter", "cleric" })
            Assert.Equal(TownOutcome.Hired, (await Commit(game, new Offer(0, id, OfferTerms.Improved))).Outcome);
        await Commit(game, new FinishRecruitment(0));
        await Commit(game, new StartExpeditionPreparation(1));
        await Commit(game, new Dispatch(1, new PartyDraft(["fighter", "cleric"], ["torch", "rope"]),
            SmallSite.Id, ExpeditionOrder.Explore));
        return game;
    }

    private static FinishTownVisit Inquire(int tick) => new(tick) { RathausAction = new RathausInquiry() };
    private static FinishTownVisit Claim(int tick) => new(tick) { RathausAction = new ClaimRathausReward(PetitionId) };

    private static async Task<CommandResult> Commit(GameSession game, TownCommand command)
    {
        var result = await game.CommitAsync(command);
        Assert.True(result.Committed, result.Error);
        return result;
    }

    private static async Task RejectWithoutChangingSave(GameSession game, string path, TownCommand command, string error)
    {
        var before = File.ReadAllBytes(path);
        var result = await game.CommitAsync(command);
        Assert.False(result.Committed);
        Assert.Equal(error, result.Error);
        Assert.Equal(before, File.ReadAllBytes(path));
    }
}
