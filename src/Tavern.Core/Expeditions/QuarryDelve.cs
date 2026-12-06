using System;
using System.Linq;
using System.Collections.Immutable;
using Tavern.Core.Simulation;
using Tavern.Core.Town;

namespace Tavern.Core.Expeditions;

// Authored fixture: an alerted wolf ambushes the front rank at a fork. Its short
// exit passage opens outdoors; the other passage bends past the quarry workings.
internal static class QuarryDelve
{
    private const string Fork = "quarry-fork";
    private const string Entrance = "quarry-entrance";

    internal static TravelGroup Resolve(TravelGroup group, int tick, TownState opening, TryRecoverItem tryRecover,
        ref Expedition trip, ref Dice dice)
    {
        bool light = group.Members.Any(m => m.Supplies.Contains("torch") || m.Supplies.Contains("lantern"));
        if (group.Members.Any(m => m.Supplies.Contains("torch")))
        {
            group = ExpeditionTravel.UseSupply(group, "torch", tick, Entrance);
            trip = trip with { UsedSupplies = trip.UsedSupplies.Add("torch") };
        }
        if (opening.QuarryLightRoute is { } route)
            return QuarryLightDelve.Resolve(group.Observe(tick, "Entered", Entrance, mapped: light && route.LightTurns > 0),
                route, light, tick, ref trip, ref dice);
        group = group.Observe(tick, "Entered", Entrance, mapped: light)
            .Observe(tick, "ReachedFork", Fork, mapped: light);
        group = LostJournal.PickUpAt(group, opening, Fork, tick, tryRecover);
        if (opening.QuarryContact is { } contact)
        {
            if (light)
            {
                group = FindSword(group, opening, tick, tryRecover, ref trip, ref dice, out var choice);
                if (choice != null) trip = trip with { SwordChoice = choice };
            }
            group = GoblinContact.Resolve(group, opening, contact, tick, ref trip, ref dice);
            return ReturnToEntrance(group, tick, light);
        }
        group = group.Observe(tick, "WolfAmbush", Fork);

        var front = group.Members[0];
        var health = front.Health;
        // The alerted wolf gets the only action of the surprise round. Its first
        // unsaved bite bypasses Stamina and drains the same amount of Stamina.
        var defender = TownFixtures.FindApplicant(front.Id)!;
        bool armoured = defender.Equipped.Any(item => item.Load == LoadKind.HeavyArmour);
        int protection = defender.Role == FormationRole.MagicUser ? 10 : 11;
        if (dice.Roll(20) + 2 >= protection && (!armoured || dice.Roll(6) > 3))
        {
            int damage = dice.Roll(8);
            int wounds = health.Wounds - damage;
            front = front with { Health = health with { Wounds = wounds,
                Stamina = Math.Max(0, health.Stamina - damage), Mobile = wounds > 0 } };
            group = group with { Members = group.Members.SetItem(0, front) };
            group = group.Observe(tick, "WolfBite", Fork, front.Id, value: wounds);
        }
        else group = group.Observe(tick, "BiteAvoided", Fork, front.Id);

        // A newly crossed personal threshold or loss of half the party calls
        // for morale at round end. A solitary mobile rescuer can flee together
        // with the casualty under the bring-everyone-back order.
        string? breaking = null;
        int lost = group.Members.Count(m => !m.Health.Mobile);
        bool collectiveBreak = false;
        foreach (var m in group.Members.Where(m => m.Health.Mobile))
        {
            int checks = lost * 2 >= group.Members.Length ? 1 : 0;
            if (m.Id == front.Id && health.Wounds * 2 > health.MaxWounds && m.Health.Wounds * 2 <= health.MaxWounds)
                checks++;
            for (int i = 0; i < checks; i++)
            {
                if (dice.Roll(6) + dice.Roll(6) <= opening.Negotiations[m.Id].BaseMorale) continue;
                collectiveBreak = true;
                if (trip.Fugitive == null && group.Members.Count(p => p.Health.Mobile) > 1) breaking ??= m.Id;
            }
        }

        if (breaking != null)
        {
            var runner = group.Members.First(m => m.Id == breaking);
            group = group.Observe(tick, "FledAtRoundStart", Fork, runner.Id);
            var side = group with { Members = [runner] };
            group = group with { Members = group.Members.Remove(runner) };
            side = Escape(side, tick, CarryPace(side, out _), runner.Id, ref trip, ref dice);
            trip = trip with { Fugitive = side };
        }

        if (front.Health.Wounds <= -4 && group.Members.Contains(front))
        {
            group = group.Observe(tick, "Died", Fork, front.Id) with { Members = group.Members.Remove(front) };
            trip = trip with { UsedSupplies = trip.UsedSupplies.AddRange(front.Supplies) };
        }
        if (group.Members.All(m => !m.Health.Mobile))
            return group with { Activity = Activity.Stranded };

        int pace = CarryPace(group, out string? rescuer);
        if (rescuer != null)
        {
            group = group.Observe(tick, "PickedUpCasualty", Fork, rescuer, subject: group.Members.First(m => !m.Health.Mobile).Id);
            // Put down shared baggage if it prevents carrying the casualty out.
            foreach (var item in group.Members.SelectMany(m => m.Supplies).OrderByDescending(id => id == "pole").ToArray())
            {
                if (pace > 0) break;
                group = ExpeditionTravel.UseSupply(group, item, tick, Fork, "Dropped");
                trip = trip with { UsedSupplies = trip.UsedSupplies.Add(item) };
                pace = CarryPace(group, out _);
            }
        }
        if (pace == 0) return group with { Activity = Activity.Stranded };

        // Authored encounter weights: a wolf defending its den puts little
        // pressure on a healthy party; a casualty heavily favours withdrawal.
        bool retreat = collectiveBreak || Expedition.Decide(ref trip, tick, "WolfRetreat", null,
            [new("Retreat", 3, lost > 0 ? [new("PartyLoss", 96)] : []), new("Hold", 1, [])], ref dice).Action == "Retreat";
        if (retreat)
        {
            group = group.Observe(tick, "PartyFlightAtRoundStart", Fork);
            group = Escape(group, tick, pace, null, ref trip, ref dice);
        }
        else
        {
            // The den guardian backs off when challenged beyond its ambush.
            group = group.Observe(tick, "HeldGround", Fork);
            // Fixture Morale 7. A failed check is a qualifying victory over
            // this hostile 2 HD wolf. A voluntary withdrawal pays no combat XP.
            if (dice.Roll(6) + dice.Roll(6) > 7)
            {
                group = group.Observe(tick, "WolfBroke", Fork) with
                {
                    Victories = group.Victories.Add(new("den-wolf", group.Members.Select(m => m.Id).ToImmutableArray(), [2]))
                };
            }
            else group = group.Observe(tick, "WolfWithdrew", Fork);
            group = EncounterEquipment.Reconsider(group, opening, false, tick, Fork, ref trip, ref dice);
            // A single qualifying coin hoard is accessible once the den clears.
            // Its carrier owns the recovery until their group reaches town.
            const string cache = "quarry-coin-hoard";
            var carrier = group.Members.FirstOrDefault(m => m.Health.Mobile && TownFixtures.FindApplicant(m.Id)!.Role != FormationRole.Support);
            if (carrier != null && tryRecover(cache))
                group = group.Observe(tick, "RecoveredHoard", Fork, carrier.Id) with
                {
                    Members = group.Members.Replace(carrier, carrier with { Loot = carrier.Loot.Add(new(cache, LootKind.Coins, 140)) })
                };
            if (light)
            {
                group = FindSword(group, opening, tick, tryRecover, ref trip, ref dice, out var choice);
                if (choice != null) trip = trip with { SwordChoice = choice };
            }
            group = ReturnToEntrance(group, tick, light);
        }
        bool rest = group.Members.Any(m => !m.Health.Mobile || m.Health.NeedsTreatment);
        if (rest)
            group = group with { Activity = Activity.EntranceRest, WatchesLeft = 1 };
        return group;
    }

    private static TravelGroup ReturnToEntrance(TravelGroup group, int tick, bool light) =>
        group.Observe(tick, "ReturnedToEntrance", Entrance, mapped: light)
            with { Activity = Activity.HomewardRoad, WatchesLeft = Expedition.RoadWatches };

    // The light reveals an unfamiliar blade at the fork. Once settled it
    // stays the tavern's property, including when issued on a subsequent trip.
    private static TravelGroup FindSword(TravelGroup group, TownState town, int tick, TryRecoverItem tryRecover, ref Expedition trip, ref Dice dice, out FoundSwordChoice? choice)
    {
        choice = null;
        const string id = "quarry-magic-sword";
        var mobile = group.Members.Where(m => m.Health.Mobile);
        var fighter = mobile.FirstOrDefault(m => TownFixtures.FindApplicant(m.Id)!.Class == "Fighter");
        var carrier = fighter ?? mobile.FirstOrDefault(m => TownFixtures.FindApplicant(m.Id)!.Role != FormationRole.Support);
        if (carrier == null || !tryRecover(id, claim: false)) return group;
        group = group.Observe(tick, "FoundSword", Fork, carrier.Id, subject: id);
        if (town.QuarrySword.PossiblyCursed)
        {
            // Provisional artifact encounter. This choice happens before anyone takes the blade.
            var decision = Expedition.Decide(ref trip, tick, "PossiblyCursedBlade", carrier.Id,
                [new("Take", 2, [new("CurseWarning", -1)]), new("Leave", 1, [])], ref dice);
            if (decision.Action == "Leave")
                return group.Observe(tick, "DeclinedFoundSword", Fork, carrier.Id, subject: id);
        }
        tryRecover(id);

        var finder = carrier with { Loot = carrier.Loot.Add(new(id, LootKind.MagicSword, 100)) };
        group = group with
            { Members = group.Members.Replace(carrier, finder) };
        if (fighter == null) return group.Observe(tick, "PackedFoundSword", Fork, finder.Id, subject: id);
        return EncounterEquipment.ConsiderSword(group, finder, id, town, tick, Fork, ref trip, ref dice, out choice, newlyFound: true);
    }

    private static TravelGroup Escape(TravelGroup group, int tick, int pace, string? runner, ref Expedition trip, ref Dice dice)
    {
        group = group.Observe(tick, "RunningPace", Fork, runner, value: pace);
        // Two traversable passages from the fork. The short passage opens at
        // the entrance. The descending gallery opens at a different surface exit.
        var route = Expedition.Decide(ref trip, tick, "EscapeRoute", runner,
            [new("Entrance", 1, []), new("Gallery", 1, [])], ref dice);
        if (route.Action == "Entrance")
            return group.Observe(tick, "CrossedEntrance", Entrance, runner)
                .Observe(tick, "DungeonChaseEnded", Entrance, runner)
                with { Activity = Activity.HomewardRoad, WatchesLeft = Expedition.RoadWatches };

        group = group.Observe(tick, "RanThrough", "quarry-gallery", runner);
        int margin = dice.Roll(20) + pace / 10 - dice.Roll(20) - 9;
        group = group.Observe(tick, margin > 0 ? "GainedGround" : "WolfFollowed", "quarry-gallery", runner)
            .Observe(tick, "CrossedEntrance", "spillway", runner)
            .Observe(tick, "DungeonChaseEnded", "spillway", runner);
        return group with { Activity = Activity.KilnTrail, WatchesLeft = 2, SurfaceExit = "spillway" };
    }

    internal static int CarryPace(TravelGroup group, out string? rescuer)
    {
        var casualty = group.Members.FirstOrDefault(m => !m.Health.Mobile);
        var movers = group.Members.Where(m => m.Health.Mobile).OrderBy(Load).ToArray();
        rescuer = casualty == null || movers.Length == 0 ? null : movers[0].Id;
        if (movers.Length == 0) return 0;
        var points = movers.Select(Load).ToArray();
        if (casualty != null)
        {
            // One rescuer carries the person. The companions can share the
            // remaining weight, including the casualty's armour (§10.3).
            points[0]++;
            for (int i = 0; i < Load(casualty); i++)
                points[Array.IndexOf(points, points.Min())]++;
        }
        return PartyPreparation.FeetPerTurn(points.Max());
    }

    private static int Load(Traveller m)
    {
        var person = TownFixtures.FindApplicant(m.Id)!;
        var supplies = m.Supplies.Select(id => TownFixtures.Supplies.FirstOrDefault(s => s.Id == id)
            ?? (id == HolyWaterRitual.FinishedVial.Id ? HolyWaterRitual.FinishedVial : TownFixtures.RecoveredSword(id)));
        return PartyPreparation.LoadPoints(person, supplies.Concat(m.Loot.Where(i => i.Kind == LootKind.MagicSword)
            .Select(i => TownFixtures.RecoveredSword(i.Id))));
    }
}
