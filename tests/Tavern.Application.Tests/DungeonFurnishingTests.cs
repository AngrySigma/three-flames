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

public sealed class DungeonFurnishingTests : IDisposable
{
    private const string Destination = "ktt-old-quarry";
    private static readonly string[] Roster = ["fighter", "cleric", "archer", "specialist"];
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("furnishing-");
    private string Save => Path.Combine(directory.FullName, "save.json");

    [Fact]
    public void EveryShippedQuarryEncounterHasAnExplicitContactAndDarkCue()
    {
        var site = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "content", "dungeons", "keep-them-at-table.json")))!;
        var entries = site["triggers"]!.AsArray().Concat(site["wandering"]!.AsArray()
            .SelectMany(table => table!["results"]!.AsArray())).ToArray();
        foreach (var entry in entries)
        {
            string id = entry!["id"]!.GetValue<string>();
            string? kind = entry["contact"]?["kind"]?.GetValue<string>();
            Assert.True(kind is "regular" or "creature" or "hazard", id);
            Assert.False(string.IsNullOrWhiteSpace(entry["cue"]?["dark_text"]?.GetValue<string>()), id);
            if (kind == "hazard")
            {
                Assert.NotNull(entry["stage"]);
                // Wandering results do not have a light prerequisite in the schema.
                if (entry["activation"] != null)
                    Assert.False(entry["requires_light"]?.GetValue<bool>() ?? true, id);
            }
        }
        var kinds = entries.ToDictionary(t => t!["id"]!.GetValue<string>(), t => t!["contact"]!["kind"]!.GetValue<string>());
        foreach (var id in new[] { "ktt-elbow", "ktt-embrace-reach", "ktt-laundry-gap" })
            Assert.Equal("hazard", kinds[id]);
        foreach (var id in new[] { "ktt-fox-room", "ktt-den-fox", "ktt-deep-skeleton", "ktt-staged-bout", "ktt-demo-refit" })
            Assert.Equal("creature", kinds[id]);
        foreach (var id in new[] { "ktt-demo-cuff", "ktt-strongbox", "ktt-drying-frame", "ktt-service-tray-shelf" })
            Assert.Equal("regular", kinds[id]);
    }

    [Fact]
    public async Task LiveQuarryCanRevealAllThreeKindsInTheExistingRooms()
    {
        const ulong seed = 1198;
        string pack = Path.Combine(AppContext.BaseDirectory, "content", "dungeons", "keep-them-at-table.json");
        var game = await HireForPack(pack, seed);
        // The overflow grille into the laundry admits only parties carrying no loot.
        var checkpoint = await Outward(game, 2, avoidLoads: true);
        game = await RunCourse(checkpoint, 3, 267);
        var delve = game.GetDeveloperDungeonDelve(3)!;
        Assert.Equal(17, checkpoint["state"]!["dungeon"]!["rooms"]!.AsArray().Count);
        Assert.Equal(3, delve.World.Furnishings.Length);
        Assert.Equal("ktt-mouth", delve.EndRoom);
        Assert.True(delve.World.Furnishings.Single(f => f.Room == "ktt-cloakroom").Picture);
        Assert.True(delve.World.Furnishings.Single(f => f.Room == "ktt-baths").Statue);
        Assert.Equal(1, delve.World.Furnishings.Single(f => f.Room == "ktt-laundry").Special);
        game = GameSession.Load(Save);
        await PassTo(game, 6);
        Assert.All(delve.World.Furnishings, f => Assert.Contains(f.DisplayId + "-cue", Knowledge(game).CueIds));
    }

    [Theory]
    [InlineData("cloakroom", 1, 1, 0, 2, 1)]
    [InlineData("cloakroom", 89, 5, 0, 2, 1)]
    [InlineData("laundry", 182, 4, 0, 6, 1)]
    [InlineData("baths", 75, 6, 2, 0, 0)]
    [InlineData("cloakroom", 34, 6, 3, 0, 0)]
    [InlineData("laundry", 18, 6, 5, 0, 0)]
    [InlineData("baths", 6, 6, 6, 0, 0)]
    public async Task RowsRespectCompatibilityAndArePrivateUntilWitnessesReturn(string slot, ulong seed,
        int category, int special, int activity, int magic)
    {
        var game = await Begin(slot, seed);
        var checkpoint = await Outward(game, 2);
        // Isolate the arrival cue from combat noise following a theft.
        game = await FindCourse(checkpoint, 3, f => f.Claim == null);
        var first = game.GetDeveloperDungeonDelve(3)!;
        var furnishing = Assert.Single(first.World.Furnishings);
        Assert.Equal(("ktt-" + slot, category, special, activity, magic),
            (furnishing.Room, furnishing.CategoryRoll, furnishing.Special, furnishing.C, furnishing.D));
        Assert.DoesNotContain(furnishing.DisplayId + "-cue", Knowledge(game).CueIds);
        Assert.All(first.Turns, t => Assert.True(t.EncounterCheck));
        Assert.Empty(first.NoiseTrace);
        game = GameSession.Load(Save);
        await PassTo(game, 6);
        Assert.Contains(furnishing.DisplayId + "-cue", Knowledge(game).CueIds);
        Assert.Equal(furnishing, Assert.Single(game.GetDeveloperDungeonDelve(3)!.World.Furnishings));

        checkpoint = await Outward(game, 6);
        game = await FindCourse(checkpoint, 7, f => true);
        var revisited = Assert.Single(game.GetDeveloperDungeonDelve(7)!.World.Furnishings);
        Assert.Equal((furnishing.CategoryRoll, furnishing.A, furnishing.B, furnishing.RawC, furnishing.C,
            furnishing.RawD, furnishing.D, furnishing.E, furnishing.F, furnishing.SpecialRoll, furnishing.Special),
            (revisited.CategoryRoll, revisited.A, revisited.B, revisited.RawC, revisited.C,
                revisited.RawD, revisited.D, revisited.E, revisited.F, revisited.SpecialRoll, revisited.Special));
        game = GameSession.Load(Save);
        await PassTo(game, 10);
        Assert.Contains(furnishing.DisplayId + "-cue", game.GetView().Library[1].Reports.SelectMany(r => r.Log).Select(o => o.Subject));
    }

    [Theory]
    [InlineData(1UL, "ktt-table-cloakroom-find", 14, "furnishing-search")]
    [InlineData(34UL, "ktt-special-spare-number-find", 7, "furnishing-examine")]
    public async Task ExposedFindPersistsAcrossTripsAndIsRecoveredAndSettledOnlyOnce(ulong seed, string findId,
        int value, string accessAction)
    {
        var game = await Begin("cloakroom", seed);
        var checkpoint = await Outward(game, 2);
        game = await FindCourse(checkpoint, 3, f => f.PocketExposed && f.Claim == null);
        var first = game.GetDeveloperDungeonDelve(3)!;
        Assert.Contains(first.Turns, t => t.Action == accessAction);
        Assert.DoesNotContain(first.Turns, t => t.Action == "furnishing-take");
        Assert.Empty(Knowledge(game).Finds);
        game = GameSession.Load(Save);
        await PassTo(game, 6);
        var exposed = Assert.Single(Knowledge(game).Finds);
        Assert.Equal((findId, value, false), (exposed.Id, exposed.Silver, exposed.Collected));
        Assert.Equal(0, game.GetView().Library[0].Reports.Sum(r => r.TreasureSilver));

        checkpoint = await Outward(game, 6);
        game = await FindCourse(checkpoint, 7, f => f.Claim == 7);
        var second = game.GetDeveloperDungeonDelve(7)!;
        var recovered = Assert.Single(second.World.Furnishings);
        Assert.Empty(second.Fights);
        Assert.Contains(recovered.Claimant, Roster);
        Assert.Contains(second.Turns, t => t.Action == "furnishing-take");
        Assert.DoesNotContain(second.Turns, t => t.Action == accessAction && seed == 34);
        Assert.False(Assert.Single(Knowledge(game).Finds).Collected);
        var copy = Path.Combine(directory.FullName, "copy.json");
        await game.SaveCopyAsync(copy);
        game = GameSession.Load(Save);
        var replay = GameSession.Load(copy);
        await PassTo(game, 10);
        await PassTo(replay, 10);
        Assert.Equal(File.ReadAllText(Save), File.ReadAllText(copy));
        Assert.True(Assert.Single(Knowledge(game).Finds).Collected);
        Assert.Equal(value, game.GetView().Library[1].Reports.Sum(r => r.TreasureSilver));

        checkpoint = await Outward(game, 10);
        game = await FindCourse(checkpoint, 11, f => f.Claim == 7 && f.Claimant == recovered.Claimant);
        await PassTo(game, 14);
        Assert.Equal(recovered, Assert.Single(game.GetDeveloperDungeonDelve(11)!.World.Furnishings));
        Assert.Equal(value, game.GetView().Library.SelectMany(e => e.Reports).Sum(r => r.TreasureSilver));
        Assert.Single(game.GetView().Library.SelectMany(e => e.Reports).SelectMany(r => r.Log),
            o => o.Action == "DungeonPickupTaken" && o.Subject == findId);
    }

    [Theory]
    [InlineData(165, 15, 3, 10)] // invulnerable astrologer
    [InlineData(21, 9, 8, 400)] // monumental guard
    [InlineData(343, 20, 3, 35)] // malformed cube
    [InlineData(244, 19, 3, 20)] // six-armed woman
    public async Task LivingStatueTheftUsesRolledProfileAndPublishesOnlyOnReturn(ulong seed, int subject, int hd, int price)
    {
        var game = await Begin("cloakroom", seed, living: true);
        game = await FindCourse(await Outward(game, 2), 3, f => f.Claim != null);
        var delve = game.GetDeveloperDungeonDelve(3)!;
        var slot = Assert.Single(delve.World.Furnishings);
        var profile = Assert.IsType<LivingStatue>(slot.Living);
        Assert.Equal((subject, hd, price), (profile.SubjectRoll, profile.HitDice, profile.Silver));
        Assert.False(slot.MovingLoop);
        Assert.False(slot.Picture);
        var fight = Assert.Single(delve.Fights);
        Assert.Equal(slot.Id, fight.Id);
        Assert.Equal(slot.StatueWounds, fight.WoundsRemaining);
        Assert.Empty(Knowledge(game).Finds);
        if (seed == 165) Assert.Equal(profile.Wounds, fight.WoundsRemaining);
        if (seed == 244) Assert.True(fight.EnemyAttacks > fight.Rounds);
        game = GameSession.Load(Save);
        Assert.Equal(slot, Assert.Single(game.GetDeveloperDungeonDelve(3)!.World.Furnishings));
        await PassTo(game, 6);
        var item = Assert.Single(Knowledge(game).Finds);
        Assert.Equal((slot.Find!.Name, price, true), (item.Name, item.Silver, item.Collected));
        if (seed == 165)
            Assert.Contains(game.GetView().Library.Single().Reports.SelectMany(r => r.Log),
                o => o.DungeonText?.Contains("astrologer cast") == true);
    }

    [Fact]
    public async Task MagicalOfferingIsRecoveredAsOneSwordInsteadOfCash()
    {
        var game = await Begin("cloakroom", 8082, living: true);
        game = await FindCourse(await Outward(game, 2), 3, f => f.Claim != null);
        await PassTo(game, 6);
        var view = GameSession.Load(Save).GetView();
        var sword = Assert.Single(view.CommonProperty, i => i.Kind == LootKind.MagicSword);
        Assert.Equal(240, sword.SilverValue);
        Assert.Contains(view.Stock, i => i.Id == sword.Id);
        Assert.Equal(0, view.Library.Single().Reports.Sum(r => r.TreasureSilver));
    }

    private async Task<GameSession> AwakenForRevisit(ulong seed)
    {
        var checkpoint = await Outward(await Begin("cloakroom", seed, living: true), 2);
        // The invulnerable astrologer survives. Use a course where the whole
        // party can also travel again after its first exchange.
        if (seed == 165)
        {
            var game = await RunCourse(checkpoint, 3, 1);
            Assert.Equal(3, Assert.Single(game.GetDeveloperDungeonDelve(3)!.World.Furnishings).Claim);
            return game;
        }
        return await FindCourse(checkpoint, 3, f => f.Claim != null && f.StatueWounds == 0);
    }

    [Theory]
    [InlineData(165)] // survives
    [InlineData(1322)] // reassembles
    public async Task ReturningToAnAwakenedStatueCannotRepeatTheReward(ulong seed)
    {
        var game = await AwakenForRevisit(seed);
        var original = Assert.Single(game.GetDeveloperDungeonDelve(3)!.World.Furnishings);
        await PassTo(game, 6);
        var next = await Outward(GameSession.Load(Save), 6);
        game = await RunCourse(next, 7, 0);
        var second = game.GetDeveloperDungeonDelve(7)!;
        Assert.Single(second.Fights);
        Assert.Equal(original.Living, Assert.Single(second.World.Furnishings).Living);
        await PassTo(game, 10);
        var reports = GameSession.Load(Save).GetView().Library.SelectMany(e => e.Reports).ToArray();
        Assert.Single(reports.SelectMany(r => r.Log), o => o.Action == "DungeonPickupTaken");
        Assert.Equal(original.Find!.Silver, reports.Sum(r => r.TreasureSilver));
        Assert.Empty(reports.Where(r => r.ReturnTick == 10).SelectMany(r => r.Settlement.CreditedFights));
        if (seed == 1322)
            Assert.Contains(reports.SelectMany(r => r.Log), o => o.Subject == original.Id + "-rebuilt");
    }

    [Theory]
    [InlineData(914, "bronze", false)]
    [InlineData(1317, "obsidian", true)]
    public async Task OnlyShatteringObsidianDealsSplinterDamage(ulong seed, string material, bool cuts)
    {
        var game = await Begin("cloakroom", seed, living: true);
        game = await FindCourse(await Outward(game, 2), 3, f => f.StatueWounds == 0);
        await PassTo(game, 6);
        var log = game.GetView().Library.Single().Reports.SelectMany(r => r.Log).ToArray();
        Assert.Contains(log, o => o.DungeonText?.Contains(material + " statue") == true);
        var hits = log.Where(o => o.DungeonText?.Contains("Splinters of obsidian") == true);
        if (cuts) Assert.InRange(Assert.Single(hits).Value!.Value, 1, 4);
        else Assert.Empty(hits);
    }

    [Theory]
    [InlineData(165)]
    [InlineData(1322)]
    public async Task DarkReturnCanMeetOrMissAnAwakenedStatueEvenAfterReassembly(ulong seed)
    {
        var game = await AwakenForRevisit(seed);
        await PassTo(game, 6);
        var checkpoint = await Outward(GameSession.Load(Save), 6, lit: false);
        bool met = false, missed = false;
        for (ulong state = 0; state < 80 && !(met && missed); state++)
        {
            game = await RunCourse(checkpoint, 7, state);
            var delve = game.GetDeveloperDungeonDelve(7)!;
            if (!delve.Turns.Any(t => t.Location == "ktt-test-passage")) continue;
            var slot = Assert.Single(delve.World.Furnishings);
            Assert.NotNull(slot.Claim);
            if (delve.Fights.IsEmpty)
            {
                Assert.True(slot.StatueWounds > 0);
                missed = true;
            }
            else
            {
                Assert.Equal(slot.Id, Assert.Single(delve.Fights).Id);
                met = true;
            }
        }
        Assert.True(met && missed);
    }

    [Fact]
    public async Task BumpingADormantStatueNeverStartsCombatOrRevealsTreasure()
    {
        var checkpoint = await Outward(await Begin("cloakroom", 165, living: true), 2, lit: false);
        bool bumped = false, missed = false;
        for (ulong state = 0; state < 80 && !(bumped && missed); state++)
        {
            var game = await RunCourse(checkpoint, 3, state);
            var delve = game.GetDeveloperDungeonDelve(3)!;
            if (!delve.Turns.Any(t => t.Location == "ktt-test-passage")) continue;
            Assert.Empty(delve.Fights);
            await PassTo(game, 6);
            var log = game.GetView().Library.Single().Reports.SelectMany(r => r.Log).ToArray();
            Assert.Contains(log, o => o.Subject == "ktt-cloakroom-cue");
            Assert.DoesNotContain(log, o => o.Subject == "ktt-table-cloakroom-cue" || o.Action == "DungeonPickupTaken");
            Assert.Empty(Knowledge(game).Finds);
            if (log.Any(o => o.Subject == "ktt-table-cloakroom-bump")) bumped = true;
            else missed = true;
        }
        Assert.True(bumped && missed);
    }

    [Theory]
    [InlineData(true, "ktt-fox-aisle-stage", "ktt-fox-room-cue")]
    [InlineData(false, "ktt-laundry-fall", "ktt-laundry-gap-cue")]
    public async Task AuthoredContactInDarknessCanHitOrMiss(bool fox, string stage, string cue)
    {
        var game = await Begin("laundry", 1, darkEncounter: fox ? "fox" : "gap");
        var checkpoint = await Outward(game, 2, lit: false);
        bool met = false, missed = false;
        for (ulong state = 0; state < 80 && !(met && missed); state++)
        {
            game = await RunCourse(checkpoint, 3, state);
            var delve = game.GetDeveloperDungeonDelve(3)!;
            bool contact = game.GetDeveloperDecisions(3).Any(d => d.Context == "DungeonStage:" + stage ||
                fox && d.Context.StartsWith("DungeonStage:ktt-fox-", StringComparison.Ordinal));
            if (!contact && !delve.Turns.Any(t => t.Location == "ktt-e04")) continue;
            await PassTo(game, 6);
            var log = game.GetView().Library.SelectMany(e => e.Reports).SelectMany(r => r.Log).ToArray();
            if (delve.EndRoom != "ktt-mouth")
            {
                // A fox can cut off the only route back. The party knows about it,
                // but the keeper has not yet received that journal.
                Assert.True(fox && contact);
                Assert.DoesNotContain(log, o => o.Subject == cue);
                var stranded = JsonNode.Parse(File.ReadAllText(Save))!["state"]!["expeditions"]![0]!["main"]!;
                Assert.Contains(stranded["log"]!.AsArray(), o => o!["subject"]?.GetValue<string>() == cue);
                continue;
            }
            Assert.Equal(contact, log.Any(o => o.Subject == cue));
            if (!fox)
            {
                var impacts = log.Where(o => o.Subject == "ktt-laundry-fall-impact");
                if (contact) Assert.InRange(Assert.Single(impacts).Value!.Value, 1, 4);
                else Assert.Empty(impacts);
            }
            met |= contact;
            missed |= !contact;
        }
        Assert.True(met && missed);
    }

    [Fact]
    public async Task UnfamiliarTravellerCanTalkInTheDarkWithoutStartingCombat()
    {
        var checkpoint = await Outward(await Begin("laundry", 1, darkEncounter: "traveller"), 2, lit: false);
        bool talked = false, missed = false, passed = false;
        for (ulong state = 0; state < 160 && !(talked && missed && passed); state++)
        {
            var game = await RunCourse(checkpoint, 3, state);
            var delve = game.GetDeveloperDungeonDelve(3)!;
            Assert.Empty(delve.Fights);
            await PassTo(game, 6);
            var log = GameSession.Load(Save).GetView().Library.Single().Reports.SelectMany(r => r.Log).ToArray();
            Assert.DoesNotContain(log, o => o.DungeonText == "A traveller in a blue coat.");
            bool heard = log.Any(o => o.Subject == "traveller-cue");
            bool spoke = log.Any(o => o.Subject == "conversation");
            bool left = log.Any(o => o.Subject == "passed-by");
            Assert.Equal(heard, spoke ^ left);
            talked |= spoke;
            missed |= !heard;
            passed |= left;
        }
        Assert.True(talked && missed && passed);
    }

    [Fact]
    public async Task ATrapCanFireEvenWhenAllVisibleResponsesNeedLight()
    {
        var checkpoint = await Outward(await Begin("laundry", 1, darkEncounter: "trap"), 2, lit: false);
        for (ulong state = 0; state < 20; state++)
        {
            var game = await RunCourse(checkpoint, 3, state);
            var choices = game.GetDeveloperDecisions(3);
            Assert.DoesNotContain(choices, d => d.Context == "DungeonStage:inspect-trap");
            if (!choices.Any(d => d.Context == "DungeonStage:ktt-laundry-fall")) continue;
            await PassTo(game, 6);
            Assert.Contains(game.GetView().Library.Single().Reports.SelectMany(r => r.Log),
                o => o.Subject == "ktt-laundry-fall-impact");
            return;
        }
        Assert.Fail("No dark contact triggered the trap.");
    }

    [Fact]
    public async Task LitArrivalAvoidsLaundryFall()
    {
        var game = await Begin("laundry", 1, darkEncounter: "gap");
        game = await RunCourse(await Outward(game, 2), 3, 0);
        Assert.Contains(game.GetDeveloperDungeonDelve(3)!.Turns, t => t.Location == "ktt-e04");
        Assert.DoesNotContain(game.GetDeveloperDecisions(3), d => d.Context == "DungeonStage:ktt-laundry-fall");
        await PassTo(game, 6);
        Assert.DoesNotContain(game.GetView().Library.Single().Reports.SelectMany(r => r.Log),
            o => o.Subject is "ktt-laundry-gap-cue" or "ktt-laundry-fall-impact");
    }

    [Fact]
    public async Task AStatueCannotBecomeAPictureOnReload()
    {
        var game = await Begin("cloakroom", 165, living: true);
        await FindCourse(await Outward(game, 2), 3, f => f.Living != null && f.Claim == null);
        var saved = JsonNode.Parse(File.ReadAllText(Save))!;
        var slot = saved["state"]!["expeditions"]![0]!["dungeon_delve"]!["world"]!["furnishings"]![0]!.AsObject();
        slot.Remove("living");
        foreach (string field in new[] { "category_roll", "a", "b", "raw_c", "c", "raw_d", "d", "e", "f" })
            slot[field] = 1;
        File.WriteAllText(Save, saved.ToJsonString());
        Assert.Throws<InvalidDataException>(() => GameSession.Load(Save));
    }

    [Fact]
    public async Task LivingStatueRejectsAlteredRollsAndExcessWounds()
    {
        var game = await Begin("cloakroom", 165, living: true);
        await FindCourse(await Outward(game, 2), 3, f => f.Claim != null);
        var saved = JsonNode.Parse(File.ReadAllText(Save))!;
        var slot = saved["state"]!["expeditions"]![0]!["dungeon_delve"]!["world"]!["furnishings"]![0]!;
        var profile = slot["living"]!;
        int wounds = profile["wounds"]!.GetValue<int>();
        slot["statue_wounds"] = wounds + 1;
        File.WriteAllText(Save, saved.ToJsonString());
        Assert.Throws<InvalidDataException>(() => GameSession.Load(Save));
        profile["wounds"] = wounds + 1;
        File.WriteAllText(Save, saved.ToJsonString());
        Assert.Throws<InvalidDataException>(() => GameSession.Load(Save));
    }

    [Fact]
    public async Task EarlierClaimsWithoutAStatueOutcomeLoadAndInvalidWoundsAreRejected()
    {
        var game = await Begin("cloakroom", 41);
        game = await RunCourse(await Outward(game, 2), 3, 1);
        await PassTo(game, 6);
        await RunCourse(await Outward(game, 6), 7, 0);
        var save = JsonNode.Parse(File.ReadAllText(Save))!;
        var slot = save["state"]!["expeditions"]![1]!["dungeon_delve"]!["world"]!["furnishings"]![0]!.AsObject();
        slot["statue_wounds"] = 7;
        File.WriteAllText(Save, save.ToJsonString());
        Assert.Throws<InvalidDataException>(() => GameSession.Load(Save));
        slot.Remove("statue_wounds");
        File.WriteAllText(Save, save.ToJsonString());
        game = GameSession.Load(Save);
        var legacy = Assert.Single(game.GetDeveloperDungeonDelve(7)!.World.Furnishings);
        Assert.Equal(7, legacy.Claim);
        Assert.Null(legacy.StatueWounds);
    }

    [Fact]
    public async Task WithdrawBeforePickupLeavesThePocketIntactForAHomewardTheft()
    {
        var game = await Begin("cloakroom", 41, homeRoute: true);
        game = await RunCourse(await Outward(game, 2), 3, 17);
        var interrupted = game.GetDeveloperDungeonDelve(3)!;
        Assert.Contains(interrupted.Turns, t => t.Action == "furnishing-take");
        Assert.Empty(interrupted.Fights);
        Assert.True(Assert.Single(interrupted.World.Furnishings) is { PocketExposed: true, Claim: null, StatueWounds: null });
        await PassTo(game, 6);
        Assert.False(Assert.Single(Knowledge(game).Finds).Collected);
        game = await RunCourse(await Outward(game, 6, explore: true), 7, 162);
        Assert.Contains(game.GetDeveloperDecisions(7), d => d.Context == "DungeonHomeDetour" &&
            d.Selection.Action == "furnishing:ktt-table-cloakroom:steal-and-fight");
        var home = game.GetDeveloperDungeonDelve(7)!;
        Assert.Equal(7, Assert.Single(home.World.Furnishings).Claim);
        Assert.Equal("ktt-table-cloakroom", Assert.Single(home.Fights).Id);
        Assert.Equal("ktt-mouth", home.EndRoom);
        await PassTo(GameSession.Load(Save), 10);
    }

    [Fact]
    public async Task SilverLoopHoldsTheStatueStillDuringPickup()
    {
        var game = await Begin("laundry", 213);
        game = await RunCourse(await Outward(game, 2), 3, 3);
        var delve = game.GetDeveloperDungeonDelve(3)!;
        var bound = Assert.Single(delve.World.Furnishings);
        Assert.True(bound.Occupied);
        Assert.False(bound.Open);
        Assert.Equal(3, bound.Claim);
        Assert.Null(bound.StatueWounds);
        Assert.Empty(delve.Fights);
        await PassTo(GameSession.Load(Save), 6);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LeavingTheSilverKeepsItForALaterPartyAndTheFightSettlesOnce(bool victory)
    {
        var game = await Begin("cloakroom", 41);
        game = await RunCourse(await Outward(game, 2), 3, 1);
        var leave = Assert.Single(game.GetDeveloperDecisions(3), d => d.Selection.Action == "furnishing:ktt-table-cloakroom:leave");
        Assert.Contains(leave.Selection.EligibleActions, a => a.Id == "furnishing:ktt-table-cloakroom:steal-and-fight");
        var first = game.GetDeveloperDungeonDelve(3)!;
        var dormant = Assert.Single(first.World.Furnishings);
        Assert.True(dormant.PocketExposed);
        Assert.Null(dormant.Claim);
        Assert.Null(dormant.StatueWounds);
        Assert.Empty(first.Fights);
        Assert.DoesNotContain(first.Turns, t => t.Action == "furnishing-take");
        Assert.Empty(Knowledge(game).Finds);
        await PassTo(game, 6);
        Assert.False(Assert.Single(Knowledge(game).Finds).Collected);
        var log = game.GetView().Library[0].Reports.SelectMany(r => r.Log).ToList();
        int warning = log.FindIndex(o => o.Subject == dormant.Id + "-guard");
        Assert.True(warning >= 0 && warning < log.FindIndex(o => o.Subject == dormant.Id + "-left"));

        game = await RunCourse(await Outward(GameSession.Load(Save), 6), 7, victory ? 0UL : 6UL);
        var second = game.GetDeveloperDungeonDelve(7)!;
        var claimed = Assert.Single(second.World.Furnishings);
        Assert.Equal(7, claimed.Claim);
        var fight = Assert.Single(second.Fights);
        Assert.Equal((dormant.Id, victory), (fight.Id, fight.Won));
        Assert.Equal(fight.WoundsRemaining, claimed.StatueWounds);
        Assert.Equal(victory, fight.WoundsRemaining == 0);
        var pickup = Assert.Single(second.Turns, t => t.Action == "furnishing-take");
        Assert.Equal(pickup.Number, Assert.Single(second.NoiseTrace).AfterTurn);
        Assert.False(Assert.Single(Knowledge(game).Finds).Collected);
        game = GameSession.Load(Save);
        await PassTo(game, 10);
        Assert.True(Assert.Single(Knowledge(game).Finds).Collected);

        game = await RunCourse(await Outward(game, 10), 11, 0);
        Assert.Equal(claimed, Assert.Single(game.GetDeveloperDungeonDelve(11)!.World.Furnishings));
        Assert.Empty(game.GetDeveloperDungeonDelve(11)!.Fights);
        await PassTo(game, 14);
        var reports = game.GetView().Library.SelectMany(e => e.Reports).ToArray();
        Assert.Equal(14, reports.Sum(r => r.TreasureSilver));
        Assert.Equal(victory ? 10 : 0, reports.SelectMany(r => r.Settlement.Awards).Sum(a => a.CombatXp));
        Assert.Single(reports.SelectMany(r => r.Log), o => o.Action == "DungeonPickupTaken");
        Assert.Single(reports.SelectMany(r => r.Log), o => o.Subject == claimed.Id + "-attack");
        string cue = reports.Last().Log.Single(o => o.Subject == claimed.Id + "-cue").DungeonText!;
        Assert.Contains(victory ? "broken" : "still stands", cue);
    }

    [Fact]
    public async Task BellChecksNoiseOnceEvenWhenLaterPartiesCloseAndReopenItsLoop()
    {
        var game = await Begin("laundry", 9);
        var checkpoint = await Outward(game, 2);
        game = await FindCourse(checkpoint, 3, f => f.Open && f.Rang);
        var delve = game.GetDeveloperDungeonDelve(3)!;
        Assert.Equal(1, delve.NoiseChecks);
        var noise = Assert.Single(delve.NoiseTrace);
        Assert.Equal("furnishing-open", delve.Turns.Single(t => t.Number == noise.AfterTurn).Action);
        game = GameSession.Load(Save);
        await PassTo(game, 6);
        Assert.Single(game.GetView().Library[0].Reports.SelectMany(r => r.Log), o => o.Subject == "ktt-special-bell-tester-ring");

        checkpoint = await Outward(game, 6);
        game = await FindCourse(checkpoint, 7, f => !f.Open && f.Rang);
        delve = game.GetDeveloperDungeonDelve(7)!;
        Assert.Contains(delve.Turns, t => t.Action == "furnishing-close");
        Assert.Empty(delve.NoiseTrace);
        game = GameSession.Load(Save);
        await PassTo(game, 10);

        checkpoint = await Outward(game, 10);
        game = await FindCourse(checkpoint, 11, f => f.Open && f.Rang);
        delve = game.GetDeveloperDungeonDelve(11)!;
        Assert.Contains(delve.Turns, t => t.Action == "furnishing-open");
        Assert.Empty(delve.NoiseTrace);
        game = GameSession.Load(Save);
        await PassTo(game, 14);
        Assert.Single(game.GetView().Library.SelectMany(e => e.Reports).SelectMany(r => r.Log),
            o => o.Subject == "ktt-special-bell-tester-ring");
    }

    [Fact]
    public async Task APassageCrossedInDarknessLeavesTheSlotUnassignedUntilALitVisit()
    {
        var game = await Begin("cloakroom", 1);
        var checkpoint = await Outward(game, 2, lit: false);
        var trip = checkpoint["state"]!["expeditions"]!.AsArray().Last()!;
        trip["random_state"] = 0;
        File.WriteAllText(Save, checkpoint.ToJsonString());
        game = GameSession.Load(Save);
        await PassTo(game, 5);
        var dark = game.GetDeveloperDungeonDelve(3)!;
        Assert.Empty(dark.World.Furnishings);
        Assert.Contains(dark.Turns, t => t.Location == "ktt-test-passage");
        await PassTo(game, 6);
        Assert.Contains(game.GetView().Library[0].Reports.SelectMany(r => r.Log), o => o.Subject == "ktt-cloakroom-cue");
        Assert.DoesNotContain("ktt-table-cloakroom-cue", Knowledge(game).CueIds);
        checkpoint = await Outward(game, 6);
        game = await FindCourse(checkpoint, 7, f => f.Picture);
        Assert.Equal(1, Assert.Single(game.GetDeveloperDungeonDelve(7)!.World.Furnishings).CategoryRoll);
        game = GameSession.Load(Save);
        await PassTo(game, 10);
        Assert.Contains("ktt-table-cloakroom-cue", Knowledge(game).CueIds);
    }

    [Theory]
    [InlineData(10UL, 1, "furnishing-search", "ktt-table-cloakroom-empty")]
    [InlineData(15UL, 2, "furnishing-examine", "ktt-table-cloakroom-label")]
    [InlineData(8UL, 3, "furnishing-search", "ktt-table-cloakroom-tally")]
    public async Task OrdinaryInformationAndEmptyPocketsHaveNoResaleValue(ulong seed, int row, string action, string cue)
    {
        var game = await Begin("cloakroom", seed);
        var checkpoint = await Outward(game, 2);
        game = await FindCourse(checkpoint, 3, f => f.F == row && (row == 2 || f.PocketExposed), action);
        game = GameSession.Load(Save);
        await PassTo(game, 6);
        Assert.Contains(game.GetView().Library[0].Reports.SelectMany(r => r.Log), o => o.Subject == cue);
        Assert.Empty(Knowledge(game).Finds);
        Assert.Equal(0, game.GetView().Library[0].Reports.Sum(r => r.TreasureSilver));
        if (row == 2) Assert.Contains("ktt-table-cloakroom-examination", Knowledge(game).CueIds);
    }

    [Fact]
    public async Task MissingStitchReceiptRemainsExposedAsLocalInformation()
    {
        var game = await Begin("laundry", 18);
        var checkpoint = await Outward(game, 2);
        game = await FindCourse(checkpoint, 3, f => f.ReceiptExposed);
        game = GameSession.Load(Save);
        await PassTo(game, 6);
        Assert.Contains("ktt-special-missing-stitch-receipt", Knowledge(game).CueIds);
        Assert.Empty(Knowledge(game).Finds);

        checkpoint = await Outward(game, 6);
        game = await FindCourse(checkpoint, 7, f => f.ReceiptExposed);
        Assert.DoesNotContain(game.GetDeveloperDungeonDelve(7)!.Turns, t => t.Action == "furnishing-examine");
        game = GameSession.Load(Save);
        await PassTo(game, 10);
        Assert.Contains(game.GetView().Library[1].Reports.SelectMany(r => r.Log), o => o.Subject == "ktt-special-missing-stitch-receipt");
        Assert.Equal(0, game.GetView().Library.SelectMany(e => e.Reports).Sum(r => r.TreasureSilver));
    }

    [Fact]
    public async Task LastHeatBearingUnlocksTheAuthoredSiltSearchAndItsSingleDeposit()
    {
        var game = await Begin("baths", 75, includeSilt: true);
        var checkpoint = await Outward(game, 2);
        game = await FindCourse(checkpoint, 3, f => f.Special == 2, "furnishing-examine",
            world => world.Objects.Single().Claim == 3);
        var delve = game.GetDeveloperDungeonDelve(3)!;
        Assert.Equal("ktt-horses-basin-silt", Assert.Single(delve.World.Objects).Id);
        Assert.True(delve.Turns.Single(t => t.Action == "furnishing-examine").Number < delve.Turns.First(t => t.Action == "search").Number);
        game = GameSession.Load(Save);
        await PassTo(game, 6);
        Assert.Contains("ktt-bath-silt-bearing", Knowledge(game).CueIds);
        Assert.True(Assert.Single(Knowledge(game).Finds).Collected);
        Assert.Equal(126, game.GetView().Library[0].Reports.Sum(r => r.TreasureSilver));

        checkpoint = await Outward(game, 6);
        game = await FindCourse(checkpoint, 7, f => f.Special == 2);
        Assert.Equal(3, Assert.Single(game.GetDeveloperDungeonDelve(7)!.World.Objects).Claim);
        await PassTo(game, 10);
        Assert.Equal(126, game.GetView().Library.SelectMany(e => e.Reports).Sum(r => r.TreasureSilver));
    }

    private async Task<GameSession> Begin(string slot, ulong seed, bool includeSilt = false, bool homeRoute = false, bool living = false,
        string? darkEncounter = null)
    {
        var fixture = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "pointcrawl-shallow.json"))
            .Replace("keep-them-at-table", Destination).Replace("ktt-approach", "ktt-quarry-approach"))!;
        string room = "ktt-" + slot;
        fixture["rooms"] = JsonNode.Parse($$$"""
            [{"id":"ktt-mouth","name":"Mouth","cue":{"id":"ktt-mouth-cue","text":"The mouth is open."},"wandering":"shallow"},
             {"id":"{{{room}}}","name":"{{{slot}}}","cue":{"id":"{{{room}}}-cue","text":"A recess is visible.","dark_text":"We felt the wall of the recess."},"wandering":"shallow"}]
            """);
        fixture["edges"] = JsonNode.Parse($$$"""
            [{"id":"ktt-test-passage","from":"ktt-mouth","to":"{{{room}}}","feet":30,"estimated_feet":30,
              "cue":{"id":"ktt-test-passage-cue","text":"A short passage leads inward.","dark_text":"A short passage leads inward."}}]
            """);
        if (living) fixture["living_statues"] = true;
        fixture["furnishing_slots"] = new JsonArray(JsonValue.Create(room));
        foreach (string field in new[] {"flags", "pickups", "triggers", "stages"}) fixture[field] = new JsonArray();
        if (homeRoute)
        {
            fixture["rooms"]!.AsArray().Add(JsonNode.Parse("""
                {"id":"ktt-end","name":"End","cue":{"id":"ktt-end-cue","text":"The path stops here."}}
                """));
            fixture["edges"]!.AsArray().Add(JsonNode.Parse("""
                {"id":"ktt-deep","from":"ktt-cloakroom","to":"ktt-end","feet":30,
                 "cue":{"id":"ktt-deep-cue","text":"A passage leads deeper."}}
                """));
            fixture["wandering"]![0]!["results"]![0]!["stage"] = "ktt-retreat";
            fixture["stages"] = JsonNode.Parse("""
                [{"id":"ktt-retreat","options":[{"id":"flee","weight":1,"turns":0,
                  "result":{"effects":[{"kind":"withdraw","id":"leave"}]}}]}]
                """);
        }
        if (darkEncounter != null)
        {
            var authored = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "content", "dungeons", "keep-them-at-table.json")))!;
            JsonNode Take(string field, string id) =>
                authored[field]!.AsArray().Single(o => o!["id"]!.GetValue<string>() == id)!.DeepClone();
            fixture["edges"]![0]!["id"] = "ktt-e04";
            fixture["edges"]![0]!["cue"]!["id"] = "ktt-e04-cue";
            fixture["furnishing_slots"] = new JsonArray();
            if (darkEncounter == "traveller")
            {
                fixture["triggers"] = JsonNode.Parse("""
                    [{"id":"traveller","location":"ktt-mouth","activation":"entry","requires_light":false,
                      "stage":"pass-by","cue":{"id":"traveller-cue","text":"A traveller in a blue coat.","dark_text":"Footsteps stopped nearby."},
                      "contact":{"kind":"creature","reactions":{"talkative":"talk","helpful":"talk"}}}]
                    """);
                fixture["stages"] = JsonNode.Parse("""
                    [{"id":"pass-by","options":[{"id":"pass","weight":1,"turns":0,
                      "result":{"effects":[{"kind":"report","id":"passed-by","value":"We passed in silence."}]}}]},
                     {"id":"talk","options":[{"id":"talk","weight":1,"turns":0,
                      "result":{"effects":[{"kind":"report","id":"conversation","value":"We exchanged news of the road."}]}}]}]
                    """);
            }
            else if (darkEncounter == "fox")
            {
                fixture["flags"] = new JsonArray("ktt-fox-room-cleared", "ktt-den-cleared", "ktt-fox-feeding");
                fixture["cues"] = new JsonArray(Take("cues", "ktt-fox-clear-cue"));
                fixture["triggers"] = new JsonArray(Take("triggers", "ktt-fox-room"));
                fixture["stages"] = new JsonArray(Take("stages", "ktt-fox-aisle-stage"), Take("stages", "ktt-fox-fight-stage"),
                    Take("stages", "ktt-fox-yields"));
                fixture["opponents"] = new JsonArray(Take("opponents", "ktt-fox"));
            }
            else
            {
                fixture["triggers"] = new JsonArray(Take("triggers", "ktt-laundry-gap"));
                fixture["stages"] = new JsonArray(Take("stages", "ktt-laundry-fall"));
                if (darkEncounter == "trap")
                {
                    var gap = fixture["triggers"]![0]!;
                    gap["dark_only"] = false;
                    gap["contact"]!["dark_stage"] = "ktt-laundry-fall";
                    gap["stage"] = "inspect-trap";
                    fixture["stages"]!.AsArray().Add(JsonNode.Parse("""
                        {"id":"inspect-trap","options":[{"id":"inspect","weight":1,"turns":0,
                         "requires_light":true,"result":{"effects":[]}}]}
                        """));
                }
            }
        }
        if (includeSilt)
        {
            var authored = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "content", "dungeons", "keep-them-at-table.json")))!;
            fixture["flags"] = new JsonArray(JsonValue.Create("ktt-silt-exposed"));
            fixture["pickups"] = new JsonArray(authored["pickups"]!.AsArray().Single(o => o!["id"]!.GetValue<string>() == "ktt-horses-basin-silt")!.DeepClone());
            fixture["cues"] = new JsonArray(authored["cues"]!.AsArray().Where(o => o!["id"]!.GetValue<string>() is "ktt-bath-silt-bearing" or "ktt-silt-open-cue").Select(o => o!.DeepClone()).ToArray());
            fixture["triggers"] = new JsonArray(authored["triggers"]!.AsArray().Single(o => o!["id"]!.GetValue<string>() == "ktt-sift-bath-silt")!.DeepClone());
            fixture["stages"] = new JsonArray(authored["stages"]!.AsArray().Single(o => o!["id"]!.GetValue<string>() == "ktt-sift-bath-silt-stage")!.DeepClone());
        }
        string pack = Path.Combine(directory.FullName, "pack.json");
        File.WriteAllText(pack, fixture.ToJsonString());
        return await HireForPack(pack, seed);
    }

    private async Task<GameSession> HireForPack(string pack, ulong seed)
    {
        var game = GameSession.NewWithContent(pack, Save, seed: 63);
        await Commit(game, new GatherRumours(0));
        // Keep the initial rumour and hiring course fixed independently of the furnishing seed.
        var hiring = JsonNode.Parse(File.ReadAllText(Save))!;
        hiring["state"]!["campaign_seed"] = seed;
        hiring["state"]!["town_random"] = 4;
        // The lockpicking preference leaves the scripted furnishing choices neutral.
        foreach (string id in Roster) hiring["state"]!["personalities"]![id] = (int)Personality.LightTouch;
        File.WriteAllText(Save, hiring.ToJsonString());
        game = GameSession.Load(Save);
        await Commit(game, new StartRecruitment(1));
        foreach (string id in Roster)
            Assert.Equal(TownOutcome.Hired, (await Commit(game, new Offer(1, id, OfferTerms.Improved))).Outcome);
        await Commit(game, new FinishRecruitment(1));
        return game;
    }

    private async Task<JsonNode> Outward(GameSession game, int tick, bool avoidLoads = false, bool lit = true, bool explore = false)
    {
        await Commit(game, new StartExpeditionPreparation(tick));
        var draft = new PartyDraft([.. Roster], lit ? ["lantern"] : [])
            { SupplyQuantities = lit ? [new("lamp-oil", 1)] : [] };
        if (avoidLoads) draft = draft with { SupplyQuantities = draft.SupplyQuantities.Add(new("torch", 3)) };
        await Commit(game, new Dispatch(tick, draft, Destination, ExpeditionOrder.Explore)
            { Briefing = avoidLoads
                ? new(ExpeditionGoal.Explore, GoalVariation.AvoidAddedLoads, ExpeditionCaution.Bold)
                : new(explore ? ExpeditionGoal.Explore : ExpeditionGoal.GetTheGold) });
        await PassTo(game, tick + 2);
        return JsonNode.Parse(File.ReadAllText(Save))!;
    }

    private async Task<GameSession> RunCourse(JsonNode checkpoint, int departure, ulong state)
    {
        var trip = checkpoint["state"]!["expeditions"]!.AsArray().Last()!;
        trip["random_state"] = state;
        File.WriteAllText(Save, checkpoint.ToJsonString());
        var game = GameSession.Load(Save);
        await PassTo(game, departure + 2);
        return game;
    }

    private async Task<GameSession> FindCourse(JsonNode checkpoint, int departure, Func<DungeonFurnishing, bool> predicate,
        string? action = null, Func<DungeonWorld, bool>? worldPredicate = null)
    {
        for (ulong state = 0; state < 200; state++)
        {
            var game = await RunCourse(checkpoint, departure, state);
            var delve = game.GetDeveloperDungeonDelve(departure)!;
            if (delve.World.Furnishings.Any(predicate) && delve.Turns.Any(t => t.Location == "ktt-test-passage") &&
                (action == null || delve.Turns.Any(t => t.Action == action)) && (worldPredicate == null || worldPredicate(delve.World))) return game;
        }
        throw new InvalidOperationException("No matching furnishing course.");
    }

    private static DungeonKnowledgeView Knowledge(GameSession game) => game.GetView().Destinations.Single(d => d.Id == Destination).DungeonKnowledge!;
    private static async Task PassTo(GameSession game, int tick)
    {
        while (game.GetView().Time.Tick < tick) await Commit(game, new Pass(game.GetView().Time.Tick));
    }

    private static async Task<CommandResult> Commit(GameSession game, TownCommand command)
    {
        var result = await game.CommitAsync(command);
        Assert.True(result.Committed, result.Error);
        return result;
    }

    public void Dispose() => directory.Delete(true);
}
