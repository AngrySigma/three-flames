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

public sealed class TownReviewTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("town-review-");
    private string Save => Path.Combine(directory.FullName, "town.json");

    public void Dispose() => directory.Delete(true);

    [Fact]
    public async Task RecruitmentIdentityFollowsTheSamePersonAcrossCohortsAndReload()
    {
        var game = GameSession.New(Save, seed: 107, firstPlayable: true);
        await Commit(game, new StartRecruitment(0), TownOutcome.SearchStarted);
        var first = game.GetView().Applicants.Select(a => a.Person).ToArray();
        Assert.All(first, person => Assert.Matches(@"^[A-Z][a-z]+ [A-Z][a-z]+$", person.Name));
        Assert.All(first, person => Assert.NotNull(person.PortraitVariant));
        Assert.Equal(first.Select(p => (p.Name, p.PortraitVariant)),
            GameSession.Load(Save).GetView().Applicants.Select(a => (a.Person.Name, a.Person.PortraitVariant)));
        var firstFighter = first.Single(p => p.Id == "fighter");
        Assert.Equal(("Jakob Egger", (RecruitPortraitVariant?)RecruitPortraitVariant.Male),
            (firstFighter.Name, firstFighter.PortraitVariant));
        var archer = first.Single(p => p.Id == "archer");
        Assert.Equal(("Klara Egger", (RecruitPortraitVariant?)RecruitPortraitVariant.Female), (archer.Name, archer.PortraitVariant));
        var hire = await Commit(game, new Offer(0, "fighter", OfferTerms.Improved), TownOutcome.Hired);
        Assert.Equal(firstFighter, Assert.Single(hire.View.Roster).Person);
        await Commit(game, new FinishRecruitment(0), TownOutcome.SearchFinished);

        await Commit(game, new StartRecruitment(1), TownOutcome.SearchStarted);
        var next = game.GetView().Applicants.Select(a => a.Person).ToArray();
        Assert.All(next, person => Assert.EndsWith("@2", person.Id));
        Assert.Equal(12, first.Concat(next).Select(p => p.Name).Distinct().Count());
        var reopened = GameSession.Load(Save).GetView();
        Assert.Equal(next.Select(p => (p.Name, p.PortraitVariant)),
            reopened.Applicants.Select(a => (a.Person.Name, a.Person.PortraitVariant)));
        Assert.Equal(Assert.Single(hire.View.Roster).Person, Assert.Single(reopened.Roster).Person);
    }

    [Fact]
    public async Task PaidVisitClosesOneWatchAndFreeSitesCanBeInspectedWithoutOpeningIt()
    {
        var game = GameSession.New(Save);
        var sites = game.GetView().CitySites;
        Assert.Equal(new[] { "tavern", "graveyard" }, sites.Where(site => site.WatchCost == 0).Select(site => site.Id));
        Assert.Equal(7, sites.Count(site => site.WatchCost == 1));
        Assert.False((await game.CommitAsync(new StartTownVisit(0, "graveyard"))).Committed);
        Assert.False((await game.CommitAsync(new StartTownVisit(0, "unknown"))).Committed);
        Assert.False((await game.CommitAsync(new FinishTownVisit(0))).Committed);

        var start = await Commit(game, new StartTownVisit(0, "smithy"), TownOutcome.VisitStarted);
        Assert.Equal((0, TownActivity.TownVisit, "smithy"),
            (start.View.Time.Tick, start.View.Activity, start.View.ActiveTownVisit?.Id));
        string copy = Path.Combine(directory.FullName, "copy.json");
        await game.SaveCopyAsync(copy);
        foreach (var replay in new[] { game, GameSession.Load(copy) })
        {
            Assert.Equal("smithy", replay.GetView().ActiveTownVisit?.Id);
            Assert.False((await replay.CommitAsync(new Pass(0))).Committed);
            Assert.False((await replay.CommitAsync(new StartTownVisit(0, "market"))).Committed);
            Assert.False((await replay.CommitAsync(new StartRecruitment(0))).Committed);
            var finish = await Commit(replay, new FinishTownVisit(0), TownOutcome.VisitFinished);
            Assert.Equal((1, TownActivity.Town), (finish.View.Time.Tick, finish.View.Activity));
            Assert.Null(finish.View.ActiveTownVisit);
            Assert.False((await replay.CommitAsync(new FinishTownVisit(0))).Committed);
        }
        Assert.Equal(File.ReadAllBytes(Save), File.ReadAllBytes(copy));
    }

    [Theory]
    [InlineData(20, "quarry-fixtures-8", false)]
    [InlineData(21, "authored-quarry-1", true)]
    [InlineData(22, "quarry-fixtures-8", false)]
    [InlineData(22, "authored-quarry-1", true)]
    public void LoadsPriorSaveEnvelopesWithoutTheNewTownFields(int version, string content, bool authored)
    {
        if (authored)
            GameSession.NewWithContent(Path.Combine(AppContext.BaseDirectory, "thuins-old-quarry.json"), Save);
        else
            GameSession.New(Save);
        var previous = JsonNode.Parse(File.ReadAllText(Save))!;
        previous["save_version"] = version;
        previous["rules_version"] = version == 22 ? "town-visits-1" : "first-playable-1";
        previous["content_version"] = content;
        previous["state"]!.AsObject().Remove("active_town_visit");
        previous["state"]!.AsObject().Remove("retainer_assignments");
        File.WriteAllText(Save, previous.ToJsonString());

        var opened = GameSession.Load(Save).GetView();
        Assert.Equal(TownActivity.Town, opened.Activity);
        Assert.Null(opened.ActiveTownVisit);
        Assert.Equal(9, opened.CitySites.Length);
    }

    [Fact]
    public async Task SheetsExposeClassTargetsAndRetainersStayUnderTheirOwnEmployerAcrossReload()
    {
        var game = GameSession.New(Save, seed: 37, firstPlayable: true);
        await Commit(game, new StartRecruitment(0), TownOutcome.SearchStarted);
        var fighter = game.GetView().Applicants.Single(a => a.Person.Id == "fighter").Person;
        var cleric = game.GetView().Applicants.Single(a => a.Person.Id == "cleric").Person;
        Assert.Equal(new AbilityScores(8, 10, 12, 14, 11, 10), fighter.Abilities);
        Assert.Equal(new SavingThrows(14, 12, 15, 13, 16), fighter.SavingThrows);
        Assert.Equal(new AbilityScores(11, 10, 14, 9, 12, 13), cleric.Abilities);
        Assert.Equal(new SavingThrows(13, 10, 15, 12, 15), cleric.SavingThrows);
        Assert.Equal(14, cleric.SavingThrowsAgainst(magical: true).Paralyse);
        Assert.Equal(11, cleric.SavingThrowsAgainst(magical: false).Device);
        foreach (string id in new[] { "fighter", "cleric", "archer", "specialist" })
            await Commit(game, new Offer(0, id, OfferTerms.Improved), TownOutcome.Hired);
        await Commit(game, new Offer(0, "linkboy", OfferTerms.Improved) { EmployerId = "cleric" }, TownOutcome.Hired);
        await Commit(game, new FinishRecruitment(0), TownOutcome.SearchFinished);
        await Commit(game, new StartRecruitment(1), TownOutcome.SearchStarted);
        await Commit(game, new Offer(1, "linkboy@2", OfferTerms.Improved) { EmployerId = "cleric" }, TownOutcome.Hired);
        await Commit(game, new FinishRecruitment(1), TownOutcome.SearchFinished);
        await Commit(game, new StartRecruitment(2), TownOutcome.SearchStarted);
        Assert.False((await game.CommitAsync(new Offer(2, "linkboy@3", OfferTerms.Improved) { EmployerId = "cleric" })).Committed);
        await Commit(game, new Offer(2, "linkboy@3", OfferTerms.Improved), TownOutcome.Hired);
        await Commit(game, new FinishRecruitment(2), TownOutcome.SearchFinished);
        Assert.False((await game.CommitAsync(new AssignRetainer(3, "linkboy@3", "cleric"))).Committed);
        await Commit(game, new AssignRetainer(3, "linkboy@3", "fighter"), TownOutcome.RetainerAssigned);
        game = GameSession.Load(Save);

        var view = game.GetView();
        Assert.Equal(3, view.Time.Tick);
        Assert.Equal("fighter", view.Roster.Single(h => h.Person.Id == "linkboy@3").EmployerId);
        Assert.Equal("cleric", view.Roster.Single(h => h.Person.Id == "linkboy").EmployerId);
        Assert.Equal(2, view.Roster.Single(h => h.Person.Id == "cleric").RetainerAllowance);
        Assert.Equal(cleric.SavingThrows, view.Roster.Single(h => h.Person.Id == "cleric").Person.SavingThrows);
        Assert.Equal("A retainer can only depart with their employer.", game.PreviewParty(new(["fighter", "linkboy"], [])).Error);
        Assert.Equal("An adventurer can only occupy one place.", game.PreviewParty(new(["cleric", "linkboy", "linkboy"], [])).Error);
        Assert.NotNull(game.PreviewParty(new(["fighter", "cleric", "linkboy", "linkboy@2", "linkboy@3"], [])).Party);

        string[] travelling = ["fighter", "cleric", "archer", "specialist", "linkboy"];
        var draft = new PartyDraft([.. travelling], ["lantern", "lamp-oil"]);
        await Commit(game, new StartExpeditionPreparation(3), TownOutcome.PreparationStarted);
        var preview = game.PreviewParty(draft, SmallSite.Id).Party!;
        Assert.Equal("linkboy", Assert.Single(preview.EmployerGroups.Single(group => group.EmployerId == "cleric").RetainerIds));
        await Commit(game, new Dispatch(3, draft, SmallSite.Id, ExpeditionOrder.Explore), TownOutcome.Dispatched);
        var departed = Assert.Single(GameSession.Load(Save).GetView().Library);
        Assert.Equal(travelling.Order(), departed.Roster.Order());
        Assert.Equal(4, departed.DepartureTick);
        Assert.Equal("linkboy", Assert.Single(departed.EmployerGroups.Single(group => group.EmployerId == "cleric").RetainerIds));
    }

    private static async Task<CommandResult> Commit(GameSession game, TownCommand command, TownOutcome expected)
    {
        var result = await game.CommitAsync(command);
        Assert.True(result.Outcome == expected, $"Expected {expected}, got {result.Outcome}: {result.Error}");
        return result;
    }
}
