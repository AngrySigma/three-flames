using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Tavern.Application;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class FoundSwordChoiceTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("sword-choice-");
    public void Dispose() => directory.Delete(true);

    [Theory]
    [InlineData(57, false, PerceivedHarm.Unfamiliar, 1, 3, 2, false)]
    [InlineData(57, true, PerceivedHarm.Unfamiliar, 9, 3, 2, true)]
    [InlineData(53, false, PerceivedHarm.Unfamiliar, 1, 3, 1, true)]
    [InlineData(4, false, PerceivedHarm.Ominous, 1, 5, 5, false)]
    public async Task FighterWeighsTheSameFindAndSettlesTheWitnessedAction(int seed, bool dagger, PerceivedHarm risk,
        int equipWeight, int packWeight, int roll, bool equips)
    {
        const string sword = "quarry-magic-sword";
        string path = Path.Combine(directory.FullName, "town.json"), copy = Path.Combine(directory.FullName, "copy.json");
        var game = GameSession.New(path, (ulong)seed, quarrySword: new(dagger, Risk: risk));
        var applicants = (await game.CommitAsync(new StartRecruitment(0))).View.Applicants;
        var weapon = dagger ? MeleeWeapon.Dagger : MeleeWeapon.Sword;
        var gear = applicants.Single(a => a.Person.Id == "fighter").Person.Equipped;
        Assert.Equal(weapon, gear.Single(i => i.MeleeWeapon != MeleeWeapon.None).MeleeWeapon);
        Assert.Equal(TownOutcome.Hired, (await game.CommitAsync(new Offer(0, "fighter", OfferTerms.Improved))).Outcome);
        await game.CommitAsync(new FinishRecruitment(0));
        var draft = new PartyDraft(["fighter"], ["lantern"]);
        Assert.Equal(gear.ToArray(), game.PreviewParty(draft).Party!.Formation.Single().Member.Equipped.ToArray());
        await game.CommitAsync(new Dispatch(1, draft));
        await game.CommitAsync(new Pass(2));
        await game.CommitAsync(new Pass(3));
        await game.SaveCopyAsync(copy);

        foreach (var (branch, slot) in new[] { (game, path), (GameSession.Load(copy), copy) })
        {
            await branch.CommitAsync(new Pass(4));
            var state = JsonNode.Parse(File.ReadAllText(slot))!["state"]!.Deserialize<TownState>(
                new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower })!;
            var trip = Assert.Single(state.Expeditions);
            var choice = Assert.IsType<FoundSwordChoice>(trip.SwordChoice);
            Assert.Equal(("fighter", weapon, equipWeight, packWeight, roll, equips),
                (choice.Actor, choice.Readied, choice.Weights.Equip, choice.Weights.Pack, choice.Roll, choice.Equips));
            if (seed == 57) Assert.Equal(dagger ? "WeaponComparison" : "Base", choice.Source);
            if (risk == PerceivedHarm.Ominous) Assert.Equal("PerceivedHarm", choice.Source);
            var finder = trip.Main!.Members.Single();
            Assert.Equal(equips ? sword : null, finder.ReadiedSwordId);
            Assert.Equal(equips, finder.Loot.Single(i => i.Id == sword).UsedDuringRecovery);
            Assert.Empty(branch.GetView().Library.Single().Reports);

            await branch.CommitAsync(new Pass(5));
            var returned = (await branch.CommitAsync(new Pass(6))).View;
            var report = returned.Library.Single().Reports.Single();
            Assert.Equal(equips, report.Log.Any(e => e.Action == "RepackedSword" && e.Subject == sword));
            Assert.Equal((equips ? 140 : 240, 25), (report.Settlement.Awards.Single().TreasureXp, report.Settlement.Awards.Single().CombatXp));
            Assert.Equal(sword, returned.CommonProperty.Single().Id);
        }
        Assert.Equal(File.ReadAllBytes(path), File.ReadAllBytes(copy));
    }

    [Theory]
    [InlineData(8, "recovery-use-1", "quarry-fixtures-5")]
    [InlineData(9, "sword-choice-1", "quarry-fixtures-6")]
    public async Task EarlierQuarrySaveUsesTheOriginalSwordLoadoutAndUnfamiliarBlade(int version, string rules, string content)
    {
        string path = Path.Combine(directory.FullName, "older-quarry.json");
        var game = GameSession.New(path, 53);
        await game.CommitAsync(new StartRecruitment(0));
        await game.CommitAsync(new Offer(0, "fighter", OfferTerms.Improved));
        await game.CommitAsync(new FinishRecruitment(0));
        await game.CommitAsync(new Dispatch(1, new PartyDraft(["fighter"], ["lantern"])));
        await game.CommitAsync(new Pass(2));
        await game.CommitAsync(new Pass(3));
        var json = JsonNode.Parse(File.ReadAllText(path))!;
        json["save_version"] = version;
        json["rules_version"] = rules;
        json["content_version"] = content;
        var state = json["state"]!;
        state.AsObject().Remove("quarry_contact");
        var expedition = state["expeditions"]![0]!;
        expedition["main"]!["members"]![0]!.AsObject().Remove("shield_readied");
        if (version == 8)
        {
            state.AsObject().Remove("quarry_sword");
            expedition.AsObject().Remove("sword_choice");
        }
        File.WriteAllText(path, json.ToJsonString());

        game = GameSession.Load(path);
        for (int tick = 4; tick < 7; tick++) await game.CommitAsync(new Pass(tick));
        var receipt = GameSession.Load(path).GetView().Library.Single().Reports.Single().Settlement;
        Assert.True(receipt.CommonProperty.Single().UsedDuringRecovery);
        Assert.Equal(140, receipt.Awards.Single().TreasureXp);
    }

    [Fact]
    public void ApparentQualityAndRiskContributeIndependently()
    {
        foreach (var weapon in new[] { MeleeWeapon.Dagger, MeleeWeapon.Sword })
        {
            var worn = FoundSwordWeights.Compare(weapon, SwordAppearance.Worn, PerceivedHarm.Unfamiliar);
            var good = FoundSwordWeights.Compare(weapon, SwordAppearance.GoodLooking, PerceivedHarm.Unfamiliar);
            Assert.True(good.Equip * worn.Pack > worn.Equip * good.Pack);
            Assert.Equal(worn.Caution, good.Caution);

            var safe = FoundSwordWeights.Compare(weapon, SwordAppearance.GoodLooking, PerceivedHarm.NoWarning);
            var ominous = FoundSwordWeights.Compare(weapon, SwordAppearance.GoodLooking, PerceivedHarm.Ominous);
            Assert.Equal(safe.WeaponAdvantage, ominous.WeaponAdvantage);
            Assert.Equal(safe.Equip, ominous.Equip);
            Assert.True(safe.Pack < good.Pack && good.Pack < ominous.Pack);
        }
    }
}
