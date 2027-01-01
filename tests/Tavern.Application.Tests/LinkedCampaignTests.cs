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

public sealed class LinkedCampaignTests : IDisposable
{
    private const string Small = "thuins-old-quarry", Large = "ktt-old-quarry";
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("sterzing-campaign-");
    private string Save => Path.Combine(directory.FullName, "town.json");
    private GameSession Start(ulong seed = 4) => GameSession.NewCampaign(Path.Combine(AppContext.BaseDirectory, "content"), Save, seed);
    public void Dispose() => directory.Delete(true);

    [Fact]
    public async Task BundledCampaignMatchesDiskAndPreservesBothRumoursFromOneWatch()
    {
        var disk = Start(59);
        var embedded = GameSession.NewBundledCampaign(seed: 59);
        var path = Path.Combine(directory.FullName, "embedded.json");
        await embedded.SaveCopyAsync(path);
        Assert.Equal(File.ReadAllBytes(Save), File.ReadAllBytes(path));
        var result = await disk.CommitAsync(new GatherRumours(0));
        Assert.True(result.Committed);
        var heard = GameSession.Load(Save).GetView().Rumours;
        Assert.Equal(new[] { "thuins-haulers-rumour", "rf-baggage-rumour" }, heard.Select(r => r.Hearing.Id));
        Assert.All(heard, r => Assert.Equal(1, r.Hearing.Tick));
    }

    [Fact]
    public async Task OrdinaryFirstTripsUsuallyFightTheWarnedDogButCanStillPassPeacefully()
    {
        int visits = 0, fights = 0;
        for (ulong seed = 1; seed <= 96; seed++)
        {
            var game = ScriptedCrew.FundedCampaign(seed: seed);
            Assert.True((await game.CommitAsync(new StartRecruitment(0))).Committed);
            foreach (var applicant in game.GetView().Applicants.Where(a => a.Person.Level == 1).Take(4))
                Assert.True((await game.CommitAsync(new Offer(0, applicant.Person.Id, OfferTerms.Improved))).Committed);
            var view = (await game.CommitAsync(new FinishRecruitment(0))).View;
            if (view.Roster.Length < 3) continue;

            var party = new PartyDraft([.. view.Roster.Select(h => h.Person.Id)], ["lantern", "lamp-oil", "rations"]);
            var order = new ExpeditionBriefing(ExpeditionGoal.Explore);
            Assert.True((await game.CommitAsync(new StartExpeditionPreparation(1))).Committed);
            if (game.PreviewParty(party, Small, order).Party == null) continue;
            Assert.True((await game.CommitAsync(new Dispatch(1, party, Small, ExpeditionOrder.Explore)
                { Briefing = order })).Committed);
            for (int tick = 2; tick <= 4; tick++) await PassOnJourney(game, tick);

            var log = game.GetView().Library[0].Reports.SelectMany(report => report.Log).ToList();
            Assert.Contains(log, o => o.Action == "ReadSplitBlockMarker");
            int warning = log.FindIndex(o => o.Action == "HeardDogWarning");
            Assert.True(warning >= 0);
            int meeting = log.FindIndex(o => o.Opening != null);
            if (meeting >= 0)
            {
                Assert.True(meeting > warning);
                Assert.Equal("thuins-bay-dog", log[meeting].Subject);
                fights++;
            }
            else
                Assert.Contains(log, o => o.Action is "BayDogDistracted" or "ChoseRecess" or "TurnedBack");
            visits++;
        }
        Assert.True(visits >= 30);
        Assert.InRange((double)fights / visits, 0.80, 0.99);
    }

    [Fact]
    public async Task FoodUsesOneSupplyForOneOpeningAndLeavesTheDogAtHome()
    {
        await Recruit(2);
        var game = ScriptedCrew.LaterWatch(Save);
        async Task Commit(TownCommand command)
        {
            if (game.GetView().Visitor is { } guest)
                Assert.True((await game.CommitAsync(new AnswerIntroduction(command.ExpectedTick, guest.Id, false))).Committed);
            var result = await game.CommitAsync(command);
            Assert.True(result.Committed, result.Error);
            game = GameSession.Load(Save);
        }
        async Task Visit(bool bait)
        {
            var view = game.GetView();
            int tick = view.Time.Tick;
            var party = new PartyDraft([.. view.Roster.Where(h => h.Status == Whereabouts.InTown &&
                h.Condition?.Mobile == true).Select(h => h.Person.Id)], bait ? ["lantern", "rations"] : ["lantern"]) { SupplyQuantities = [new("lamp-oil", 1)] };
            await Commit(new StartExpeditionPreparation(tick));
            await Commit(new Dispatch(tick, party, Small, ExpeditionOrder.Explore)
                { Briefing = new(ExpeditionGoal.GetTheGold, Caution: ExpeditionCaution.Cautious) });
            for (int i = 0; i < 3; i++) await Commit(new Pass(game.GetView().Time.Tick));
        }
        await Visit(true);
        var view = game.GetView();
        var report = Assert.Single(view.Library[0].Reports);
        Assert.Contains(report.Log, o => o.Action == "BayDogDistracted");
        Assert.Contains(report.Log, o => o.Subject == "thuins-haulers-pay" && o.Action == "PackedCoins");
        var offered = Assert.Single(report.Log.Where(o => o.Action == "OfferedBayDogFood"));
        Assert.DoesNotContain(offered.Subject, report.Returned.SelectMany(m => m.Supplies));
        Assert.DoesNotContain(report.Log, o => o.Action is "DogSlain" or "DogBroke" or "DogBite");
        Assert.False(view.Destinations.Single(d => d.Id == Small).SiteKnowledge!.ReportedClearBay);
        await Visit(false);
        var next = Assert.Single(game.GetView().Library[1].Reports);
        Assert.Contains(next.Log, o => o.Action == "HeardDogWarning");
        Assert.DoesNotContain(next.Log, o => o.Action is "OfferedBayDogFood" or "BayDogDistracted" ||
            o.Subject == "thuins-haulers-pay" && o.Action == "PackedCoins");
        var save = JsonNode.Parse(File.ReadAllText(Save))!;
        var log = save["state"]!["expeditions"]![0]!["entry"]!["reports"]![0]!["log"]!.AsArray();
        log.Single(o => o!["action"]!.GetValue<string>() == "BayDogDistracted")!["action"] = "BayDogRefused";
        File.WriteAllText(Save, save.ToJsonString());
        Assert.Throws<InvalidDataException>(() => GameSession.Load(Save));
    }

    [Fact]
    public async Task CaptiveAndReliefInOneDelveLeaveOnlyOneRecoverableJournalAfterDeadline()
    {
        var game = Start(5);
        async Task Commit(TownCommand command)
        {
            if (game.GetView().Visitor is { } guest)
                Assert.True((await game.CommitAsync(new AnswerIntroduction(command.ExpectedTick, guest.Id, false))).Committed);
            var result = await game.CommitAsync(command);
            Assert.True(result.Committed, result.Error);
        }
        async Task Buy(int tick, string item, int price)
        {
            await Commit(new StartTownVisit(tick, "market"));
            await Commit(new FinishTownVisit(tick) { MarketPurchase = new(item, 1, price) });
        }
        async Task Travel(int tick, string destination, params string[] tools)
        {
            var party = new PartyDraft(["recruit-2", "recruit-4", "recruit-3", "recruit-1"], [.. tools])
            {
                SupplyQuantities = destination == Small
                    ? [new("lantern", 1), new("lamp-oil", 1), new("torch", 2), new("rations", 4), new("rope", 1)]
                    : [new("lantern", 1), new("lamp-oil", 1), new("torch", 4), new("rations", 4), new("rope", 1), new("pole", 1)]
            };
            await Commit(new StartExpeditionPreparation(tick));
            await Commit(new Dispatch(tick, party, destination, ExpeditionOrder.Explore)
                { Briefing = new(ExpeditionGoal.Explore, Caution: ExpeditionCaution.Usual) });
            await Commit(new Pass(tick + 1));
            if (destination == Large)
            {
                // Keep the witness test independent of the odds of meeting two rare
                // hazards on the same route. Chain the real embrace to the failed
                // service order in the test pack. Both victims and rolls remain live.
                var checkpoint = JsonNode.Parse(File.ReadAllText(Save))!;
                var state = checkpoint["state"]!;
                state["expeditions"]!.AsArray().Last()!["random_state"] = tick == 9 ? 1 : 18179;
                if (tick == 15)
                {
                    // Put the hall at the end of the first passage so earlier treasure
                    // preferences cannot divert the party before the order.
                    state["dungeon"]!["edges"]![0]!["to"] = "ktt-supper-hall";
                    var order = state["dungeon"]!["stages"]!.AsArray()
                        .Single(st => st!["id"]!.ToString() == "ktt-give-order")!;
                    order["options"]![0]!["failure"]!["effects"]!.AsArray().Add(
                        new JsonObject { ["kind"] = "embrace", ["id"] = "ktt-embrace" });
                }
                File.WriteAllText(Save, checkpoint.ToJsonString());
                game = GameSession.Load(Save);
            }
            for (int i = 2; i <= 3; i++) await Commit(new Pass(tick + i));
            game = GameSession.Load(Save);
        }
        await Commit(new StartRecruitment(0));
        foreach (int i in new[] { 2, 3, 4, 1 }) await Commit(new Offer(0, $"recruit-{i}", OfferTerms.Standard));
        await Commit(new FinishRecruitment(0));
        game = ScriptedCrew.LaterWatch(Save);
        await Buy(1, "lantern", 180);
        await Buy(2, "rope", 180);
        await Travel(3, Small);
        await Buy(7, "crowbar", 120);
        await Buy(8, "pole", 57);
        await Travel(9, Large, "market-crowbar@1");
        await Buy(13, "mirror-steel", 57);
        await Buy(14, "spike-iron", 15);
        await Travel(15, Large, "market-crowbar@1", "market-mirror-steel@1", "market-spike-iron@1");
        for (int t = 19; t < 26; t++) await Commit(new Pass(t));
        game = GameSession.Load(Save);
        var save = JsonNode.Parse(File.ReadAllText(Save))!;
        var trip = save["state"]!["expeditions"]![2]!;
        var remains = Assert.IsType<JsonArray>(trip["dungeon_remains"]);
        Assert.Equal(2, remains.Count);
        var bearer = Assert.Single(remains, x => x!["journal"]!.GetValue<bool>())!;
        Assert.Equal("skeleton", bearer["kind"]!.GetValue<string>());
        Assert.Equal(bearer["person_id"]!.GetValue<string>(), trip["journal"]!["log"]!.AsArray().Last()!["actor"]!.GetValue<string>());
        remains.Single(x => x != bearer)!["journal"] = true;
        File.WriteAllText(Save, save.ToJsonString());
        Assert.Throws<InvalidDataException>(() => GameSession.Load(Save));
    }

    [Fact]
    public async Task StartingKnowledgeAndTownRumoursCannotBypassTheMarker()
    {
        var game = Start();
        for (int i = 0; i < 10; ++i)
        {
            var view = game.GetView();
            var expected = view.Rumours.Where(r => r.Hearing.Id is "wiesen-dairymaid" or "trestle-timberman"
                or "reed-bank-fisher" or "rf-baggage-rumour" or "rf-porter-rumour").Select(r => r.Subject).Append(Small).Distinct().Order().ToArray();
            Assert.Equal(expected, view.Destinations.Select(d => d.Id).Order());
            Assert.Equal(expected, view.RegionalMap.Routes.Select(r => r.DestinationId).Order());
            Assert.Contains("thuins-mouth", view.KnownLocations);
            Assert.DoesNotContain("ktt-mouth", view.KnownLocations);
            Assert.NotEmpty(view.EquipmentSellers);
            Assert.Empty(view.Applicants);
            if (view.Visitor is { } visitor)
            {
                Assert.Equal("scholar", visitor.Id);
                Assert.True((await game.CommitAsync(new AnswerIntroduction(view.Time.Tick, visitor.Id, false))).Committed);
            }
            Assert.True((await game.CommitAsync(new GatherRumours(view.Time.Tick))).Committed);
            game = GameSession.Load(Save);
        }
        Assert.NotEmpty(game.GetView().Rumours);
    }

    private async Task<GameSession> Recruit(ulong seed)
    {
        var game = ScriptedCrew.FundedCampaign(Save, seed);
        Assert.True((await game.CommitAsync(new StartRecruitment(0))).Committed);
        foreach (var a in game.GetView().Applicants.Where(a => a.Person.Level == 1).Take(4))
            Assert.True((await game.CommitAsync(new Offer(0, a.Person.Id, OfferTerms.Improved))).Committed);
        Assert.True((await game.CommitAsync(new FinishRecruitment(0))).Committed);
        return GameSession.Load(Save);
    }

    [Fact]
    public void FreshCampaignHasTenThousandInFiniteQuarryParcels()
    {
        _ = Start();
        var dungeon = JsonNode.Parse(File.ReadAllText(Save))!["state"]!["dungeon"]!;
        Assert.Equal(Large, dungeon["id"]!.GetValue<string>());
        var parcels = dungeon["pickups"]!.AsArray().Where(p => p!["silver"]!.GetValue<int>() > 0)
            .ToDictionary(p => p!["id"]!.GetValue<string>(), p => p!["silver"]!.GetValue<int>());
        Assert.Equal(54, parcels.Count);
        Assert.Equal(10_000, parcels.Values.Sum());
        Assert.All(parcels.Values, silver => Assert.InRange(silver, 1, 490));
    }

    private static async Task PassOnJourney(GameSession game, int tick)
    {
        if (game.GetView().Visitor is { } guest)
            Assert.True((await game.CommitAsync(new AnswerIntroduction(tick, guest.Id, false))).Committed);
        Assert.True((await game.CommitAsync(new Pass(tick))).Committed);
    }

    [Fact]
    public async Task Seed41CloakroomTheftImmediatelyStartsOneStatueFight()
    {
        var game = await Recruit(41);
        foreach (string destination in new[] { Small, Large, Large })
        {
            var view = game.GetView();
            int tick = view.Time.Tick;
            var party = new PartyDraft([.. view.Roster.Where(h => h.Status == Whereabouts.InTown &&
                h.Condition?.Mobile == true).Select(h => h.Person.Id)], ["lantern"]) { SupplyQuantities = [new("lamp-oil", 1)] };
            Assert.True((await game.CommitAsync(new StartExpeditionPreparation(tick))).Committed);
            Assert.True((await game.CommitAsync(new Dispatch(tick, party, destination, ExpeditionOrder.Explore)
                { Briefing = new(ExpeditionGoal.Explore) })).Committed);
            for (int i = 1; i <= 3; i++)
                await PassOnJourney(game, tick + i);
            game = GameSession.Load(Save);
        }

        var delve = game.GetDeveloperDungeonDelve(10)!;
        var statue = Assert.Single(delve.World.Furnishings, f => f.Room == "ktt-cloakroom");
        Assert.True(statue.Statue);
        Assert.Equal(10, statue.Claim);
        var fight = Assert.Single(delve.Fights, f => f.Id == statue.Id);
        Assert.False(fight.Wandering);
        var log = game.GetView().Library[2].Reports.SelectMany(r => r.Log).ToList();
        int taken = log.FindIndex(o => o.Action == "DungeonPickupTaken" && o.Subject == statue.Find!.Id);
        int warning = log.FindIndex(o => o.Subject == statue.Id + "-guard");
        Assert.True(warning >= 0 && warning < taken);
        Assert.Equal((18, 3, 13, 11), (statue.Living!.SubjectRoll, statue.Living.DetailRoll, statue.Living.MaterialRoll, statue.Living.Wounds));
        Assert.Equal((statue.Claimant, 20), (log[taken].Actor, log[taken].Value));
        Assert.Equal(statue.Id + "-attack", log[taken + 1].Subject);
        var journal = JournalProse.Render(game.GetView(), new(10, 0))!;
        var lines = journal.Days.SelectMany(d => d.Watches).SelectMany(w => w.Lines).ToList();
        int clasp = lines.FindIndex(l => l.Contains("took a silver crescent clasp"));
        Assert.True(clasp >= 0 && clasp < lines.FindIndex(l => l.Contains("The statue attacked")));
    }

    [Fact]
    public async Task BathScoreboardLeadsToOneSearchableDepositInAnExistingRoom()
    {
        await Recruit(138);
        var game = ScriptedCrew.LaterWatch(Save);
        for (int visit = 0; visit < 4; visit++)
        {
            var view = game.GetView();
            var party = new PartyDraft([.. view.Roster.Where(h => h.Status == Whereabouts.InTown &&
                h.Condition?.Mobile == true).Select(h => h.Person.Id)], ["lantern"]) { SupplyQuantities = [new("lamp-oil", 1)] };
            int tick = view.Time.Tick;
            Assert.True((await game.CommitAsync(new StartExpeditionPreparation(tick))).Committed);
            Assert.True((await game.CommitAsync(new Dispatch(tick, party, visit == 0 ? Small : Large, ExpeditionOrder.Explore)
                { Briefing = new(ExpeditionGoal.Explore, Caution: ExpeditionCaution.Bold) })).Committed);
            for (int i = 0; i < 3; i++)
                await PassOnJourney(game, tick + i + 1);
            game = GameSession.Load(Save);
        }
        var reports = game.GetView().Library.SelectMany(e => e.Reports).SelectMany(r => r.Log).ToList();
        int bearing = reports.FindIndex(o => o.Subject == "ktt-bath-silt-bearing");
        int sift = reports.FindIndex(o => o.Subject == "ktt-sift-bath-silt-cue");
        Assert.True(bearing >= 0 && sift > bearing);
        var find = Assert.Single(reports, o => o.Action == "DungeonPickupTaken" && o.Subject == "ktt-horses-basin-silt");
        Assert.Equal("ktt-baths", find.Location);
        Assert.Equal(126, find.Value);
        var destination = game.GetView().Destinations.Single(d => d.Id == Large);
        Assert.DoesNotContain(destination.Briefings.IndividualInstructions, o => o.SubjectId == find.Subject);
        Assert.Contains(destination.RecordedBriefings.IndividualInstructions, o => o.SubjectId == find.Subject);
        Assert.Empty(game.GetView().OtherRecoveredProperty.Select(i => i.Id)
            .Intersect(game.GetView().Stock.Select(i => i.Id)));

        var visits = game.GetView().Library.Skip(1).Select(e => e.Reports.SelectMany(r => r.Returned)
            .SelectMany(m => m.Loot).Where(i => i.SilverValue > 0).Select(i => i.Id).ToArray()).ToArray();
        Assert.True(visits.Count(v => v.Length > 0) >= 2);
        var recovered = visits.SelectMany(v => v).ToArray();
        Assert.Equal(recovered.Length, recovered.Distinct().Count());
    }

    [Fact]
    public async Task OnlyAnAccountFromTheForkOpensTheSecondDungeonInTheSameTown()
    {
        var game = await Recruit(4);
        int Tick() => game.GetView().Time.Tick;
        async Task Commit(TownCommand command)
        {
            if (game.GetView().Visitor is { } guest)
                Assert.True((await game.CommitAsync(new AnswerIntroduction(command.ExpectedTick, guest.Id, false))).Committed);
            var result = await game.CommitAsync(command);
            Assert.True(result.Committed, result.Error);
            game = GameSession.Load(Save);
        }

        PartyDraft Party() => new([.. game.GetView().Roster.Where(h => h.Status == Whereabouts.InTown)
            .Select(h => h.Person.Id)], ["lantern"]) { SupplyQuantities = [new("lamp-oil", 1)] };
        await Commit(new StartExpeditionPreparation(Tick()));
        foreach (string hidden in new[] { Large, "reifenstein", "small-site", "old-quarry" })
            Assert.False((await game.CommitAsync(new Dispatch(Tick(), Party(), hidden, ExpeditionOrder.Explore))).Committed);
        await Commit(new Dispatch(Tick(), Party(), Small, ExpeditionOrder.Explore));
        int departure = Tick();
        await Commit(new Pass(Tick()));
        await Commit(new Pass(Tick()));
        Assert.Equal(new[] { Small }, game.GetView().Destinations.Select(d => d.Id).Order());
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
