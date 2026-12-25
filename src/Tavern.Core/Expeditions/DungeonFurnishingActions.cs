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
            ulong salt = room switch
            {
                "ktt-cloakroom" => 0xA0761D6478BD642FUL,
                "ktt-baths" => 0xE7037ED1A0B428DBUL,
                "ktt-laundry" => 0x8EBC6AF09C88C6E3UL,
                _ => throw new InvalidOperationException("Unknown quarry furnishing slot.")
            };
            var tableDice = new Dice(town.CampaignSeed ^ salt);
            furnishing = DungeonFurnishing.Roll(room, ref tableDice, furnishings);
            furnishings.Add(furnishing);
        }
        Witness(new(furnishing.DisplayId + "-cue", furnishing.ArrivalText(first)), force: true);
        if (furnishing.ReceiptExposed)
            Witness(new(furnishing.DisplayId + "-receipt", furnishing.SpecialExaminationText()), force: true);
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
        if (furnishing.GuardsFind)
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
            Observe("DungeonReport", furnishing.Id + "-left", "We left the silver under the statue's hand.");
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
            { Loot = bearer.Loot.Add(new(find.Id, LootKind.Valuable, find.Silver)) }) };
        var claimed = furnishing with { Claim = trip.Entry.DepartureTick, Claimant = bearer.Id };
        UpdateFurnishing(claimed);
        Observe("DungeonPickupTaken", find.Id, "{actor} took " + find.Name + ".", bearer.Id, value: find.Silver);
        if (!furnishing.GuardsFind) return;

        Observe("DungeonReport", furnishing.Id + "-attack", "The statue attacked as soon as the silver left its pocket.");
        Fight(furnishing.StatueOpponent(), furnishing.Id);
        // Generated opponents belong to their slots, outside the authored opponent list.
        UpdateFurnishing(claimed with { StatueWounds = opponents[furnishing.Id].Remaining });
    }

    private void UpdateFurnishing(DungeonFurnishing furnishing) =>
        furnishings[furnishings.FindIndex(f => f.Room == furnishing.Room)] = furnishing;
}
