using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Simulation;

namespace Tavern.Core.Expeditions;

internal sealed partial class DungeonDelve
{
    private readonly List<DungeonFurnishing> furnishings;
    private readonly HashSet<string> furnishingActions = new(StringComparer.Ordinal);
    private DungeonFurnishing? LocalFurnishing => furnishings.FirstOrDefault(f => f.Room == room);

    private void EncounterFurnishing(bool lit)
    {
        if (!site.FurnishingSlots.Contains(room)) return;
        var furnishing = LocalFurnishing;
        if (furnishing?.BrokenAt is int broken && furnishing.StatueWounds == 0 && (long)tick >= broken + 4L)
        {
            furnishing = furnishing with { StatueWounds = furnishing.Living!.Wounds };
            UpdateFurnishing(furnishing);
            if (lit) Observe("DungeonReport", furnishing.Id + "-rebuilt", "The scattered fragments had joined together again.");
        }

        if (lit) SeeFurnishing(litArrival: true);
        if (furnishing is { Living: not null, Claim: not null })
        {
            if (furnishing.StatueWounds > 0 && DungeonContact.Creature.Meets(lit, ref contactDice))
                FightStatue(furnishing);
            return;
        }

        if (lit || !site.LivingStatues) return;
        // Preview the stable room roll without reserving a special or revealing the room.
        furnishing ??= DungeonFurnishing.Roll(room, town.CampaignSeed, furnishings, living: true, roomSpecials: site.RoomSpecials);
        if (!DungeonContact.Regular.Meets(false, ref contactDice)) return;
        string detail = furnishing.Statue ? "We bumped against a figure on a plinth. It stood quite still." :
            furnishing.Picture ? "Our fingers brushed the rough paint of a picture on the wall." :
            "We felt something set into the wall of the recess.";
        Observe("DungeonReport", furnishing.Id + "-bump", detail);
    }

    private void SeeFurnishing(bool litArrival = false)
    {
        if ((!litArrival && light == 0) || !site.FurnishingSlots.Contains(room) || !group.Members.Any(m => m.Health.Mobile)) return;
        var furnishing = LocalFurnishing;
        bool first = furnishing == null;
        if (furnishing == null)
        {
            // Independent, stable dice streams preserve the ordinary wandering
            // sequence when all a party does is witness an arrival. The named
            // special reservation itself is decided in actual arrival order.
            furnishing = DungeonFurnishing.Roll(room, town.CampaignSeed, furnishings, site.LivingStatues, site.RoomSpecials);
            furnishings.Add(furnishing);
        }
        Witness(new(furnishing.DisplayId + "-cue", furnishing.ArrivalText(first)), force: true);
        if (furnishing.ReceiptExposed)
            Witness(new(furnishing.DisplayId + "-receipt", furnishing.SpecialExaminationText()), force: true);
        if (furnishing.Living != null && furnishing.Claim != null) return;
        if (!furnishing.PocketExposed) return;
        if (AvailableFurnishingFind(furnishing)) SeeFurnishingFind(furnishing);
        else if (furnishing.Claim != null)
            ObserveOnce("DungeonReport", furnishing.Id + "-depleted", "The opening beside the furnishing is empty.");
        else if (furnishing.Special == 0 && furnishing.F == 3)
            Witness(new(furnishing.Id + "-tally", furnishing.TallyText()), force: true);
        else
            ObserveOnce("DungeonReport", furnishing.Id + "-empty", "The exposed pocket is empty.");
    }

    private void SeeFurnishingFind(DungeonFurnishing furnishing)
    {
        var item = furnishing.Find!;
        ObserveOnce("DungeonPickupSeen", item.Id, "We found " + item.Name + ".", value: item.Silver);
        if (furnishing.Living is { } living)
        {
            if (living.Enchantment != StatueEnchantment.None)
                Witness(new(furnishing.Id + "-enchantment", living.Sign), force: true);
            ObserveOnce("DungeonReport", furnishing.Id + "-guard",
                "The figure shifted when we touched the treasure. Taking it would set the statue loose.");
        }
        else if (furnishing.GuardsFind)
            ObserveOnce("DungeonReport", furnishing.Id + "-guard",
                "The statue's fingers curled as we reached for the silver. We'd have to fight it or leave the silver where it lay.");
        else if (furnishing.Statue)
            ObserveOnce("DungeonReport", furnishing.Id + "-bound", "The silver loop pinned the statue's wrist. We could take the silver safely.");
    }

    private static string FurnishingAction(DungeonFurnishing furnishing, string action) => "furnishing:" + furnishing.Id + ":" + action;
    private static string FurnishingTakeAction(DungeonFurnishing furnishing) =>
        FurnishingAction(furnishing, furnishing.GuardsFind ? "steal-and-fight" : "take");

    private IEnumerable<WeightedAction> FurnishingChoices()
    {
        if (light == 0 || LocalFurnishing is not { } furnishing || furnishing.StatueWounds == 0 ||
            !group.Members.Any(m => m.Health.Mobile)) yield break;
        if (furnishing.Living != null && furnishing.Claim != null) yield break;
        string examine = FurnishingAction(furnishing, "examine"), search = FurnishingAction(furnishing, "search");
        if (furnishing.Special != 1 && !(furnishing.Special == 3 && furnishing.PocketExposed) && !furnishing.ReceiptExposed &&
            !furnishingActions.Contains(examine)) yield return new(examine, 2, []);
        if (furnishing.Special == 0 && furnishing.HasPocket && !furnishing.PocketExposed)
            yield return new(search, furnishingActions.Contains(search) ? 1 : 3, []);
        if (furnishing.MovingLoop)
        {
            string loop = FurnishingAction(furnishing, furnishing.Open ? "close" : "open");
            if (!furnishingActions.Contains(loop)) yield return new(loop, 1, []);
        }
        if (!ConsideringFurnishingFind(furnishing) || FurnishingCarrier(furnishing) is not { } carrier) yield break;
        var take = TakeChoice(FurnishingTakeAction(furnishing), furnishing.Find!, carrier);
        if (!furnishing.GuardsFind) yield return take;
        else
        {
            yield return Discourage(take, "StatueFight", 4);
            yield return new(FurnishingAction(furnishing, "leave"), 4, Preference("safe"));
        }
    }

    private bool ConsideringFurnishingFind(DungeonFurnishing furnishing) =>
        AvailableFurnishingFind(furnishing) && !furnishingActions.Contains(FurnishingAction(furnishing, "leave"));

    private bool AvailableFurnishingFind(DungeonFurnishing furnishing) => furnishing.PocketExposed && furnishing.Claim == null &&
        furnishing.Find is { } find && tryRecover(find.Id, claim: false);

    private Traveller? FurnishingCarrier(DungeonFurnishing furnishing, bool mustReachHome = false) =>
        furnishing.Find is { } find ? PickupCarrier(find, mustReachHome) : null;

    private void PerformFurnishing(string choice)
    {
        if (LocalFurnishing is not { } furnishing) return;
        string action = choice[(choice.LastIndexOf(':') + 1)..];
        if (action == "leave")
        {
            furnishingActions.Add(choice);
            Observe("DungeonReport", furnishing.Id + "-left", furnishing.Living == null ? "We left the silver under the statue's hand." : "We left the treasure in place.");
            return;
        }
        if (action == "steal-and-fight") action = "take";
        string at = room;
        bool returning = goingHome;
        BeforeTurn();
        if (room != at || Pace == 0 || !returning && goingHome || light == 0) return;
        EndTurn("furnishing-" + action, room, site.Rooms.First(r => r.Id == room).Wandering);
        if (room != at || Pace == 0 || !returning && goingHome || !group.Members.Any(m => m.Health.Mobile)) return;
        furnishingActions.Add(choice);
        switch (action)
        {
            case "examine": ExamineFurnishing(furnishing); break;
            case "search":
                if (ResolveCheck(new("search"), null).Passed) ExposeFurnishingPocket(furnishing);
                else Observe("DungeonReport", furnishing.Id + "-search", "We searched the marked pocket without opening it.");
                break;
            case "open":
                UpdateFurnishing(furnishing with { Open = true, Rang = furnishing.Rang || furnishing.Special == 1 });
                Observe("DungeonReport", furnishing.DisplayId + "-open", "We opened the captive loop from its clear side. The short stroke began immediately.");
                if (furnishing.Special == 1 && !furnishing.Rang)
                {
                    Observe("DungeonReport", furnishing.DisplayId + "-ring", "The finger rang the bell once. Its cracked rim then settled against the base.");
                    NoiseCheck();
                }
                break;
            case "close":
                UpdateFurnishing(furnishing with { Open = false });
                Observe("DungeonReport", furnishing.DisplayId + "-close", "After watching the stroke, we closed the loop at the side catch.");
                break;
            case "take": TakeFurnishingFind(furnishing); break;
        }
    }

    private void ExamineFurnishing(DungeonFurnishing furnishing)
    {
        if (furnishing.Special == 0)
        {
            Witness(new(furnishing.Id + "-examination", furnishing.ExaminationText()), force: true);
            if (furnishing.Living != null && !furnishing.PocketExposed)
                ExposeFurnishingPocket(furnishing);
            if (furnishing.F == 2) Witness(new(furnishing.Id + "-label", furnishing.LabelText()), force: true);
        }
        else if (furnishing.Special == 2 && site.Cues.FirstOrDefault(c => c.Id == "ktt-bath-silt-bearing") is { } bearing)
        {
            // The score board points to the existing bath deposit. It does not award a second find.
            Witness(bearing, force: true);
        }
        else if (furnishing.Special == 3)
        {
            Observe("DungeonReport", furnishing.DisplayId + "-strip", "We lifted the crooked number strip.");
            ExposeFurnishingPocket(furnishing);
        }
        else if (furnishing.Special == 4)
        {
            Witness(new("ktt-service-reply-cue", furnishing.SpecialExaminationText()), force: true);
        }
        else if (furnishing.Special == 5)
        {
            UpdateFurnishing(furnishing with { ReceiptExposed = true });
            Witness(new(furnishing.DisplayId + "-receipt", furnishing.SpecialExaminationText()), force: true);
        }
        else Witness(new(furnishing.DisplayId + "-examination", furnishing.SpecialExaminationText()), force: true);
    }

    private void ExposeFurnishingPocket(DungeonFurnishing furnishing)
    {
        furnishing = furnishing with { PocketExposed = true };
        UpdateFurnishing(furnishing);
        if (AvailableFurnishingFind(furnishing)) SeeFurnishingFind(furnishing);
        else if (furnishing.F == 3) Witness(new(furnishing.Id + "-tally", furnishing.TallyText()), force: true);
        else Observe("DungeonReport", furnishing.Id + "-empty", "We opened the marked pocket and found it empty.");
    }

    private void TakeFurnishingFind(DungeonFurnishing furnishing)
    {
        if (!AvailableFurnishingFind(furnishing) || FurnishingCarrier(furnishing, mustReachHome: goingHome) is not { } bearer ||
            furnishing.Find is not { } find || !tryRecover(find.Id)) return;
        group = group with { Members = group.Members.Replace(bearer, bearer with
            { Loot = bearer.Loot.Add(new(find.Id, furnishing.Living?.Loot ?? LootKind.Valuable, find.Silver)) }) };
        var claimed = furnishing with { Claim = trip.Entry.DepartureTick, Claimant = bearer.Id };
        UpdateFurnishing(claimed);
        Observe("DungeonPickupTaken", find.Id, "{actor} took " + find.Name + ".", bearer.Id, value: find.Silver);
        if (!furnishing.GuardsFind) return;

        Observe("DungeonReport", furnishing.Id + "-attack", furnishing.Living == null ?
            "The statue attacked as soon as the silver left its pocket." : "The statue attacked as soon as the treasure came free.");
        FightStatue(claimed);
    }

    private void FightStatue(DungeonFurnishing claimed)
    {
        if (claimed.StatueWounds is int remaining)
            opponents[claimed.Id] = new(claimed.Id, remaining, false);
        Fight(claimed.StatueOpponent(), claimed.Id, statue: claimed.Living, awardVictory: claimed.BrokenAt == null);
        // Generated opponents belong to their slots, outside the authored opponent list.
        int wounds = opponents[claimed.Id].Remaining;
        UpdateFurnishing(claimed with { StatueWounds = wounds,
            BrokenAt = wounds == 0 && claimed.Living?.Enchantment == StatueEnchantment.Reassembly ? tick : claimed.BrokenAt });
    }

    private void UpdateFurnishing(DungeonFurnishing furnishing) =>
        furnishings[furnishings.FindIndex(f => f.Room == furnishing.Room)] = furnishing;
}
