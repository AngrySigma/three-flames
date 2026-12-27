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
    internal const string Fork = "quarry-fork";
    private const string Entrance = "quarry-entrance";

    internal static TravelGroup? Resolve(TravelGroup group, int tick, TownState opening, TryRecoverItem tryRecover,
        VisitMissingExpedition visit, bool side,
        ref Expedition trip, ref Dice dice)
    {
        string? torch = group.FindSupply("torch");
        bool light = torch != null || group.FindSupply("lantern") != null;
        int spellTurns = light ? 0 : SpellPreparation.Illuminate(opening, ref group, tick, Entrance, ref trip, ref dice);
        light |= spellTurns > 0;
        if (torch != null)
        {
            group = ExpeditionTravel.UseSupply(group, torch, tick, Entrance);
            trip = trip with { UsedSupplies = trip.UsedSupplies.Add(torch) };
        }
        if (opening.QuarryLightRoute is { } route)
        {
            if (spellTurns > 0) route = route with { LightTurns = spellTurns };
            return QuarryLightDelve.Resolve(group.Observe(tick, "Entered", Entrance, mapped: light && route.LightTurns > 0),
                route, opening, light, tick, ref trip, ref dice);
        }
        group = group.Observe(tick, "Entered", Entrance, mapped: light)
            .Observe(tick, "ReachedFork", Fork, mapped: light);
        group = LostJournal.PickUpAt(group, opening.Expeditions, Fork, tick, tryRecover);
        if (!side && opening.QuarrySurrender is { } surrender)
            return trip.SearchTarget is int target ? QuarryCapture.Search(group, target, tick, light, visit, tryRecover)
                : QuarryCapture.Resolve(group, surrender, tick, light, ref trip, ref dice);
        if (!side && opening.QuarryWithdrawal is { } withdrawal &&
            CoveredWithdrawal.TryResolve(group, withdrawal, opening, tick, ref trip, ref dice) is { } covered)
            return covered;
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
        group = QuarryWolfCombat.Resolve(group, opening, tick, light, side, ref trip, ref dice, out bool cleared);
        if (cleared)
        {
            group = EncounterEquipment.Reconsider(group, opening, false, tick, Fork, ref trip, ref dice);
            // A single qualifying coin hoard is accessible once the den clears.
            // Its carrier owns the recovery until their group reaches town.
            const string cache = "quarry-coin-hoard";
            var carrier = group.Members.FirstOrDefault(m => m.Health.Mobile && opening.Applicant(m.Id)!.Role != FormationRole.Support);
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
            group = PrepareToCarry(group, opening, tick, ref trip, out int pace);
            if (pace == 0) return group with { Activity = Activity.Stranded };
            group = ReturnToEntrance(group, tick, light);
        }
        if (group.Activity == Activity.Stranded) return group;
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
        var fighter = mobile.FirstOrDefault(m => town.Applicant(m.Id)!.Class == "Fighter");
        var carrier = fighter ?? mobile.FirstOrDefault(m => town.Applicant(m.Id)!.Role != FormationRole.Support);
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

    internal static TravelGroup Escape(TravelGroup group, int tick, int pace, string? runner, ref Expedition trip,
        ref Dice dice, bool coordinated = false, int? startingLead = null, int round = 0, bool? gallery = null)
    {
        group = group.Observe(tick, "RunningPace", Fork, runner, value: pace);
        // Two traversable passages from the fork. The short passage opens at
        // the entrance. The descending gallery opens at a different surface exit.
        bool knowsEntranceRoute = group.Log.Any(o => o is { Action: "ReachedFork", Location: Fork, Mapped: true });
        bool viaGallery = gallery ?? (!(coordinated && knowsEntranceRoute) &&
            Expedition.Decide(ref trip, tick, "EscapeRoute", runner,
                [new("Entrance", 1, []), new("Gallery", 1, [])], ref dice).Action == "Gallery");
        string passage = viaGallery ? "quarry-gallery" : Fork;
        if (viaGallery) group = group.Observe(tick, "RanThrough", passage, runner);
        if (viaGallery || startingLead.HasValue)
        {
            var pursuit = PursuitStep.RollStep(tick, round, group, pace, startingLead ?? 0, opposed: true, ref dice);
            if (startingLead.HasValue) trip = trip with { Pursuit = trip.Pursuit.Add(pursuit) };
            group = group.Observe(tick, pursuit.LeadAfter > pursuit.LeadBefore ? "GainedGround" : "WolfFollowed", passage, runner);
        }
        group = ReachSurface(group, tick, viaGallery, runner);
        return group.Observe(tick, "DungeonChaseEnded", group.SurfaceExit, runner);
    }

    internal static TravelGroup ReachSurface(TravelGroup group, int tick, bool gallery, string? runner = null)
    {
        string exit = gallery ? "spillway" : Entrance;
        return group.Observe(tick, "CrossedEntrance", exit, runner) with
        {
            Activity = gallery ? Activity.KilnTrail : Activity.HomewardRoad,
            WatchesLeft = gallery ? 2 : Expedition.RoadWatches, SurfaceExit = exit
        };
    }

    internal static TravelGroup Withdraw(TravelGroup group, TownState town, int tick, string? runner, ref Expedition trip,
        ref Dice dice, bool coordinated = false)
    {
        group = PrepareToCarry(group, town, tick, ref trip, out int pace);
        return pace > 0 ? Escape(group, tick, pace, runner, ref trip, ref dice, coordinated)
            : group with { Activity = Activity.Stranded };
    }

    internal static TravelGroup PrepareToCarry(TravelGroup group, TownState town, int tick, ref Expedition trip, out int pace)
    {
        pace = CarryPace(group, town, out string? rescuer);
        if (rescuer != null)
        {
            group = group.Observe(tick, "PickedUpCasualty", Fork, rescuer,
                subject: group.Members.First(m => !m.Health.Mobile).Id);
            foreach (var item in group.Members.SelectMany(m => m.Supplies).OrderByDescending(id => PlaytestEconomy.SupplyKind(id) == "pole").ToArray())
            {
                if (pace > 0) break;
                group = ExpeditionTravel.UseSupply(group, item, tick, Fork, "Dropped");
                trip = trip with { UsedSupplies = trip.UsedSupplies.Add(item) };
                pace = CarryPace(group, town, out _);
            }
        }
        return group;
    }

    internal static int CarryPace(TravelGroup group, TownState town, out string? rescuer, bool includeCoinPurses = false, bool carryDungeonLoot = false)
    {
        var casualties = group.Members.Where(m => !m.Health.Mobile && !(carryDungeonLoot && m.Health.CanCrawl));
        if (!carryDungeonLoot) casualties = casualties.Take(1);
        int Load(Traveller member) => TravellerLoad(member, town, group.MarketGear, includeCoinPurses, carryDungeonLoot);
        var movers = group.Members.Where(m => m.Health.Mobile).OrderBy(Load).ToArray();
        var crawlers = carryDungeonLoot ? group.Members.Where(m => m.Health.CanCrawl).ToArray() : [];
        rescuer = !casualties.Any() || movers.Length == 0 ? null : movers[0].Id;
        if (movers.Length == 0) return crawlers.Length > 0 && !casualties.Any() && crawlers.All(m => Load(m) < 5) ? 30 : 0;
        var points = movers.Select(Load).ToArray();
        foreach (var casualty in casualties)
        {
            // One rescuer carries the person. The companions can share the
            // remaining weight, including the casualty's armour (§10.3).
            points[Array.IndexOf(points, points.Min())]++;
            for (int i = 0; i < Load(casualty); i++)
                points[Array.IndexOf(points, points.Min())]++;
        }
        int pace = PartyPreparation.FeetPerTurn(points.Max());
        return crawlers.Length == 0 ? pace : crawlers.Any(m => Load(m) >= 5) ? 0 : Math.Min(30, pace);
    }

    internal static int TravellerLoad(Traveller m, TownState town, ImmutableArray<Item> marketGear, bool includeCoinPurses, bool carryDungeonLoot)
    {
        var person = m.WithCurrentKit(town);
        var supplies = m.Supplies.Select(id => (marketGear.IsDefault ? null : marketGear.FirstOrDefault(item => item.Id == id))
            ?? PlaytestEconomy.FindSupply(id)
            ?? town.DungeonProp(id)
            ?? town.RecoveredPersonalGear(id)
            ?? (id == HolyWaterRitual.FinishedVial.Id ? HolyWaterRitual.FinishedVial : TownFixtures.RecoveredSword(id)));
        var loot = m.Loot.Where(i => i.Kind == LootKind.MagicSword || (includeCoinPurses && i.Kind == LootKind.Coins) ||
                (carryDungeonLoot && i.Kind is LootKind.Equipment or LootKind.Valuable))
            .Select(i => town.RecoveredPersonalGear(i.Id) ?? new Item(i.Id, i.Id, LoadKind.Ordinary));
        return PartyPreparation.LoadPoints(person, supplies.Concat(loot));
    }
}
