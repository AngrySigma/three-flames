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

public sealed class EncounterEquipmentTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("quarry-contact-");
    public void Dispose() => directory.Delete(true);

    [Theory]
    [InlineData(false, "WithdrewBehindStone", "ReadiedShield")]
    [InlineData(true, "WithdrewBehindShield", null)]
    public async Task SuddenContactUsesStartingGearAndPermitsAnAftermathChoice(bool readied, string opening, string? after)
    {
        var report = await Run(36, new(GoblinWeapons.Bows, ShieldStartsReadied: readied));
        string[] actions = report.Log.Select(o => o.Action).ToArray();
        int sight = Array.IndexOf(actions, "SawGoblinBows");
        Assert.True(sight >= 0);
        var aftermath = actions.Skip(sight + 1).TakeWhile(a => a != "ReturnedToEntrance");
        Assert.Equal(after == null ? [opening, "BrokeContact"] : new[] { opening, "BrokeContact", after }, aftermath);
        Assert.DoesNotContain(report.Log.Take(sight), o => o.Subject == "shield");
        Assert.Equal(100, report.Settlement.Awards.Single().TreasureXp);
        var saved = GameSession.Load(Path.Combine(directory.FullName, "copy.json"));
        var shield = Assert.Single(saved.GetDeveloperDecisions(2), d => d.Context == "ShieldReadiness").Selection;
        var ready = shield.EligibleActions.Single(a => a.Id == "Ready");
        Assert.Equal(new[] { "quarry-patrol" }, ready.Contributions.Single(c => c.Source == "VisibleBows").Match!.Sources);
        Assert.Equal(new[] { "shield" }, shield.EligibleActions.SelectMany(a => a.Contributions)
            .Single(c => c.Source == "CurrentEquipment").Match!.Sources);
        Assert.True(shield.IsValidReplay());
    }

    [Theory]
    [InlineData(GoblinWeapons.Bows, "HeardArchersAhead", "ReadiedShield", "WithdrewBehindShield")]
    [InlineData(GoblinWeapons.Melee, "HeardMeleePatrolAhead", null, "WithdrewBehindStone")]
    public async Task WarningAllowsKnownWeaponsToChangeTheOpening(GoblinWeapons weapons, string warning,
        string? decision, string opening)
    {
        var report = await Run(6, new(weapons, AdvanceWarning: true));
        string[] actions = report.Log.Select(o => o.Action).ToArray();
        int heard = Array.IndexOf(actions, warning);
        Assert.True(heard >= 0);
        var sight = Array.FindIndex(actions, a => a.StartsWith("SawGoblin"));
        Assert.Equal(decision == null ? Array.Empty<string>() : [decision], actions[(heard + 1)..sight]);
        Assert.Equal(opening, actions[sight + 1]);
        Assert.Equal((1, 3), ShieldReadiness.Weights(false, false));
        Assert.Equal((5, 3), ShieldReadiness.Weights(false, true));
    }

    [Theory]
    [InlineData(35, false, "EquippedFoundSword", "RepackedSword", 0)]
    [InlineData(10, true, "PackedFoundSword", "RepackedSword", 0)]
    [InlineData(36, true, "PackedFoundSword", "EquippedFoundSword", 0)]
    [InlineData(6, true, "PackedFoundSword", null, 100)]
    public async Task SwordAwardFollowsUseAtDiscoveryWarningOrAftermath(int seed, bool warning,
        string discovery, string? afterContact, int treasureXp)
    {
        var report = await Run((ulong)seed, new(GoblinWeapons.Bows, AdvanceWarning: warning));
        var events = report.Log.ToArray();
        Assert.Equal(discovery, events[Array.FindIndex(events, o => o.Action == "FoundSword") + 1].Action);
        Assert.Equal(afterContact, events.SkipWhile(o => o.Action != "BrokeContact").FirstOrDefault(o => o.Subject == "quarry-magic-sword")?.Action);
        Assert.Equal(discovery == "PackedFoundSword" ? 1 : 0, events.Count(o => o.Action == "PackedFoundSword"));
        if (discovery == "PackedFoundSword" && afterContact == "RepackedSword")
            Assert.Contains(events.SkipWhile(o => o.Action != "HeardArchersAhead").TakeWhile(o => o.Action != "SawGoblinBows"),
                o => o.Action == "EquippedFoundSword");
        if (treasureXp == 0) Assert.Contains(events, o => o.Action == "RepackedSword");
        var sword = Assert.Single(report.Settlement.CommonProperty);
        Assert.Equal(("quarry-magic-sword", treasureXp == 0), (sword.Id, sword.UsedDuringRecovery));
        Assert.Null(report.Returned.Single().ReadiedSwordId);
        Assert.Equal(treasureXp, report.Settlement.Awards.Single().TreasureXp);
    }

    [Fact]
    public async Task RepeatedGearChoicesSurviveReloadInThePrivateTrace()
    {
        var report = await Run(6, new(GoblinWeapons.Bows, AdvanceWarning: true));
        var gear = report.Log.Where(o => o.Subject is "quarry-magic-sword" or "shield").ToArray();
        Assert.Equal(new[] { "FoundSword", "PackedFoundSword", "ReadiedShield" }, gear.Select(o => o.Action));
        Assert.All(gear, o => Assert.Equal("fighter", o.Actor));

        var session = GameSession.Load(Path.Combine(directory.FullName, "copy.json"));
        var decisions = session.GetDeveloperDecisions(2)
            .Where(d => d.Context is "FoundSword" or "ShieldReadiness").ToArray();
        Assert.Equal(new[] { ("FoundSword", "Pack"), ("ShieldReadiness", "Ready"), ("FoundSword", "Pack"),
                ("ShieldReadiness", "Ready"), ("FoundSword", "Pack") },
            decisions.Select(d => (d.Context, d.Selection.Action)));
        Assert.All(decisions, d => Assert.True(d.Selection.IsValidReplay()));
    }

    [Fact]
    public async Task EarlierSavedShieldDecisionsKeepTheirOriginalSourceAfterUpgrade()
    {
        await Run(6, new(GoblinWeapons.Bows, AdvanceWarning: true));
        string path = Path.Combine(directory.FullName, "copy.json");
        var old = JsonNode.Parse(File.ReadAllText(path))!;
        old["save_version"] = 14;
        old["rules_version"] = "weighted-decisions-1";
        foreach (var decision in old["state"]!["expeditions"]![0]!["decisions"]!.AsArray())
            foreach (var action in decision!["selection"]!["eligible_actions"]!.AsArray())
                foreach (var contribution in action!["contributions"]!.AsArray())
                    contribution!.AsObject().Remove("match");
        File.WriteAllText(path, old.ToJsonString());

        var session = GameSession.Load(path);
        Assert.True((await session.CommitAsync(new Pass(7))).Committed);
        var shield = GameSession.Load(path).GetDeveloperDecisions(2).First(d => d.Context == "ShieldReadiness").Selection;
        Assert.Equal("VisibleBows", shield.Source);
        Assert.True(shield.IsValidReplay());
        Assert.All(shield.EligibleActions.SelectMany(a => a.Contributions), c => Assert.Null(c.Match));
    }

    [Fact]
    public async Task WarningCannotReadyAShieldLeftInTown()
    {
        var report = await Run(6, new(GoblinWeapons.Bows, AdvanceWarning: true, ShieldStartsReadied: true),
            shield: false, replayFromV13: true);
        Assert.DoesNotContain(report.Log, o => o.Subject == "shield");
        Assert.Contains(report.Log, o => o.Action == "WithdrewBehindStone");
    }

    [Theory]
    [InlineData(10, true)]
    [InlineData(6, false)]
    public async Task PossiblyCursedBladeOffersAnExplicitRefusalBeforePickup(int seed, bool refused)
    {
        var report = await Run((ulong)seed, new(GoblinWeapons.Bows), shield: false, cursed: true);
        Assert.Equal(refused, report.Log.Any(o => o is { Action: "DeclinedFoundSword", Actor: "fighter", Subject: "quarry-magic-sword" }));
        Assert.Equal(!refused, report.Settlement.CommonProperty.Any(i => i.Id == "quarry-magic-sword"));
        var path = Path.Combine(directory.FullName, "copy.json");
        var game = GameSession.Load(path);
        var trace = game.GetDeveloperDecisions(2);
        var decision = trace.Single(d => d.Context == "PossiblyCursedBlade").Selection;
        Assert.Equal(refused ? "Leave" : "Take", decision.Action);
        Assert.Equal(-1, decision.EligibleActions[0].Contributions.Single().Weight);
        Assert.True(decision.IsValidReplay());
        Assert.Equal(!refused, decision.SourceRoll.HasValue);
        if (refused)
        {
            Assert.Equal(new[] { "FoundSword", "DeclinedFoundSword" },
                report.Log.Where(o => o.Subject == "quarry-magic-sword").Select(o => o.Action));
            Assert.DoesNotContain(trace, d => d.Context == "FoundSword");
            Assert.True((await game.CommitAsync(new StartExpeditionPreparation(7))).Committed);
            var second = new PartyDraft(["fighter"], ["lantern"]) { SupplyQuantities = [new("lamp-oil", 1)] };
            Assert.True((await game.CommitAsync(new Dispatch(7, second))).Committed);
            for (int tick = 8; tick < 13; tick++) await game.CommitAsync(new Pass(tick));
            Assert.Contains(game.GetView().Library.Last().Reports.Single().Log, o => o.Action == "FoundSword");
        }
        var json = JsonNode.Parse(File.ReadAllText(path))!;
        json["state"]!["expeditions"]![0]!["decisions"]![0]!["selection"]!["source"] = "CurseWarning";
        File.WriteAllText(path, json.ToJsonString());
        Assert.Throws<InvalidDataException>(() => GameSession.Load(path));
    }

    private async Task<ReturnReport> Run(ulong seed, QuarryContact contact, bool shield = true, bool cursed = false,
        bool replayFromV13 = false)
    {
        string path = Path.Combine(directory.FullName, "town.json"), copy = Path.Combine(directory.FullName, "copy.json");
        // The refusal course revisits the sword and needs a second paid flask.
        var game = GameSession.New(path, seed, quarryContact: contact, quarrySword: new() { PossiblyCursed = cursed },
            firstPlayable: cursed);
        await game.CommitAsync(new StartRecruitment(0));
        Assert.Equal(TownOutcome.Hired, (await game.CommitAsync(new Offer(0, "fighter", OfferTerms.Improved))).Outcome);
        await game.CommitAsync(new FinishRecruitment(0));
        if (cursed) Assert.True((await game.CommitAsync(new StartExpeditionPreparation(1))).Committed);
        var draft = new PartyDraft(["fighter"], cursed ? ["lantern", "lamp-oil"] : shield ? ["shield", "torch"] : ["torch"]);
        Assert.Equal(TownOutcome.Dispatched, (await game.CommitAsync(new Dispatch(1, draft))).Outcome);
        await game.CommitAsync(new Pass(2));
        await game.CommitAsync(new Pass(3));
        await game.SaveCopyAsync(copy);
        if (replayFromV13)
        {
            var old = JsonNode.Parse(File.ReadAllText(copy))!;
            old["save_version"] = 13;
            old["rules_version"] = "holy-water-1";
            old["state"]!["expeditions"]![0]!.AsObject().Remove("decisions");
            old["state"]!["quarry_sword"]!.AsObject().Remove("possibly_cursed");
            File.WriteAllText(copy, old.ToJsonString());
        }
        foreach (var slot in new[] { path, copy })
        {
            var branch = slot == path ? game : GameSession.Load(slot);
            await branch.CommitAsync(new Pass(4));
            Assert.Empty(branch.GetView().Library.Single().Reports);
            if (slot == copy) branch = GameSession.Load(slot);
            await branch.CommitAsync(new Pass(5));
            await branch.CommitAsync(new Pass(6));
        }
        Assert.Equal(File.ReadAllBytes(path), File.ReadAllBytes(copy));
        var view = GameSession.Load(path).GetView();
        if (!cursed) Assert.Single(view.Stock, i => i.Id == "shield");
        var report = view.Library.Single().Reports.Single();
        Assert.Equal(report.Settlement.CommonProperty.Any(i => i.Id == "quarry-magic-sword"), view.Stock.Any(i => i.Id == "quarry-magic-sword"));
        return report;
    }
}
