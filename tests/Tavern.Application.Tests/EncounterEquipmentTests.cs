using System;
using System.IO;
using System.Linq;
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
    [InlineData(true, "WithdrewBehindShield", "KeptShieldReadied")]
    public async Task SuddenContactUsesStartingGearAndPermitsAnAftermathChoice(bool readied, string opening, string after)
    {
        var report = await Run(36, new(GoblinWeapons.Bows, ShieldStartsReadied: readied));
        string[] actions = report.Log.Select(o => o.Action).ToArray();
        int sight = Array.IndexOf(actions, "SawGoblinBows");
        Assert.True(sight >= 0);
        Assert.Equal(new[] { opening, "BrokeContact", after, "PackedFoundSword" }, actions.Skip(sight + 1).Take(4));
        Assert.DoesNotContain(report.Log.Take(sight), o => o.Subject == "shield");
        Assert.Equal(100, report.Settlement.Awards.Single().TreasureXp);
    }

    [Theory]
    [InlineData(GoblinWeapons.Bows, "HeardArchersAhead", "ReadiedShield", "WithdrewBehindShield")]
    [InlineData(GoblinWeapons.Melee, "HeardMeleePatrolAhead", "KeptShieldPacked", "WithdrewBehindStone")]
    public async Task WarningAllowsKnownWeaponsToChangeTheOpening(GoblinWeapons weapons, string warning,
        string decision, string opening)
    {
        var report = await Run(6, new(weapons, AdvanceWarning: true));
        string[] actions = report.Log.Select(o => o.Action).ToArray();
        int heard = Array.IndexOf(actions, warning);
        Assert.True(heard >= 0);
        Assert.Equal(decision, actions[heard + 1]);
        Assert.Equal(opening, actions[heard + 4]);
        Assert.Equal((1, 3), ShieldReadiness.Weights(false, false));
        Assert.Equal((5, 3), ShieldReadiness.Weights(false, true));
    }

    [Theory]
    [InlineData(35, false, "EquippedFoundSword", "RepackedSword", 0)]
    [InlineData(10, true, "PackedFoundSword", "RepackedSword", 0)]
    [InlineData(36, true, "PackedFoundSword", "EquippedFoundSword", 0)]
    [InlineData(6, true, "PackedFoundSword", "PackedFoundSword", 100)]
    public async Task SwordAwardFollowsUseAtDiscoveryWarningOrAftermath(int seed, bool warning,
        string discovery, string afterContact, int treasureXp)
    {
        var report = await Run((ulong)seed, new(GoblinWeapons.Bows, AdvanceWarning: warning));
        var events = report.Log.ToArray();
        Assert.Equal(discovery, events[Array.FindIndex(events, o => o.Action == "FoundSword") + 1].Action);
        Assert.Equal(afterContact, events.SkipWhile(o => o.Action != "BrokeContact").First(o => o.Subject == "quarry-magic-sword").Action);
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
    public async Task WarningCannotReadyAShieldLeftInTown()
    {
        var report = await Run(6, new(GoblinWeapons.Bows, AdvanceWarning: true, ShieldStartsReadied: true), shield: false);
        Assert.DoesNotContain(report.Log, o => o.Subject == "shield");
        Assert.Contains(report.Log, o => o.Action == "WithdrewBehindStone");
    }

    private async Task<ReturnReport> Run(ulong seed, QuarryContact contact, bool shield = true)
    {
        string path = Path.Combine(directory.FullName, "town.json"), copy = Path.Combine(directory.FullName, "copy.json");
        var game = GameSession.New(path, seed, quarryContact: contact);
        await game.CommitAsync(new StartRecruitment(0));
        Assert.Equal(TownOutcome.Hired, (await game.CommitAsync(new Offer(0, "fighter", OfferTerms.Improved))).Outcome);
        await game.CommitAsync(new FinishRecruitment(0));
        var draft = new PartyDraft(["fighter"], shield ? ["shield", "lantern"] : ["lantern"]);
        Assert.Equal(TownOutcome.Dispatched, (await game.CommitAsync(new Dispatch(1, draft))).Outcome);
        await game.CommitAsync(new Pass(2));
        await game.CommitAsync(new Pass(3));
        await game.SaveCopyAsync(copy);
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
        Assert.Single(view.Stock, i => i.Id == "shield");
        Assert.Single(view.Stock, i => i.Id == "quarry-magic-sword");
        return view.Library.Single().Reports.Single();
    }
}
