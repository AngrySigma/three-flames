using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Simulation;
using Tavern.Core.Town;

namespace Tavern.Core.Expeditions;

public sealed record SmallSiteConditions(bool BookInsteadOfCup = false, bool SplitOnWanderingEncounter = false);

public static class SmallSite
{
    public const string Id = "small-site";
    public const string Road = "small-site-road";
    public const string Entrance = "small-site-entrance";
    public const string Fork = "small-site-fork";
    public const string Door = "small-site-door";
    public const string Chamber = "small-site-chamber";
    public const string Landmark = "wayside-marker";

    internal static TravelGroup Delve(TravelGroup group, TownState town, int tick, TryRecoverItem tryRecover,
        ref Expedition trip, ref Dice dice)
    {
        bool lit = ExpeditionLight.LightFixture(town, ref group, ref trip, tick, Entrance, ref dice, out var lantern) > 0;
        group = group.Observe(tick, "Entered", Entrance, mapped: lit);
        if (!lit) return Home(group.Observe(tick, "TurnedBackInDarkness", Entrance), tick);

        group = group.Observe(tick, "ReachedFork", Fork, mapped: true);
        var previous = town.Expeditions.Where(e => e.Entry.Destination == Id)
            .SelectMany(e => e.Decisions).Select(d => d.Door).OfType<DoorResolution>().ToArray();
        bool opened = previous.Any(d => d.Outcome is BashOutcome.Opened or BashOutcome.OpenedWithSurprise);
        opened |= town.Expeditions.Any(e => e.Entry.Destination == Id &&
            e.Decisions.Any(d => d.Context == "ExpeditionSpell" && d.Selection.Action == SpellPreparation.Knock));
        if (opened) group = group.Observe(tick, "FoundDoorOpen", Door, mapped: true);
        else group = group.Observe(tick, "FoundStuckDoor", Door, mapped: true);
        if (!opened && SpellPreparation.TryCast(town, group, SpellPreparation.Knock, tick,
            new("AvoidNoise", 2), true, ref trip, ref dice) is { } caster)
        {
            group = group.Observe(tick, "CastKnock", Door, caster, mapped: true);
            opened = true;
        }
        bool alert = previous.Any(d => d.Outcome == BashOutcome.StayedClosed);

        // The small site allocates two turns to this obstruction before it turns home.
        for (int turn = 1; turn <= 2 && !opened; turn++)
        {
            var oil = group.FindSupply("lamp-oil");
            var actions = DoorPreferences.Options(DoorCondition.Stuck, new([]));
            if (oil == null) actions = actions.RemoveAll(a => a.Id == "Lubricate");
            var options = PersonalChoices.Weigh(actions,
                group.Members.Where(m => m.Health.Mobile && !m.Health.Retired).Select(m => m.Id), town, "SmallSiteDoor", lit);
            var approach = DoorPreferences.Resolve(DoorCondition.Stuck, options, ref dice, encounterChanceInSix: 1, retry: alert);
            if (approach.Bash is { } bash)
            {
                int ranks = group.Members.Where(m => m.Health.CanFight)
                    .Select(m => town.Progress(m.Id).Person.SkillIncreases.TryGetValue(SpecialistSkill.Doors, out int r) ? r : 0)
                    .DefaultIfEmpty().Max();
                approach = approach with { Bash = bash with { ChanceInSix = System.Math.Min(5, bash.ChanceInSix + ranks) } };
            }
            BashOutcome? outcome = approach.Bash?.AgainstOccupants(alert);
            if (approach.Decision.Action == "Lubricate" && oil != null)
            {
                group = ExpeditionTravel.UseSupply(group, oil, tick, Door);
                trip = trip with { UsedSupplies = trip.UsedSupplies.Add(oil) };
                outcome = BashOutcome.Opened;
            }
            var resolution = new DoorResolution(turn, approach.Bash, approach.EncounterRoll, approach.EncounterTriggered, outcome);
            trip = trip with { Decisions = trip.Decisions.Add(new ExpeditionDecision(tick, "SmallSiteDoor", null, approach.Decision) { Door = resolution }) };
            if (approach.Decision.Action == "Leave") break;

            opened = outcome is BashOutcome.Opened or BashOutcome.OpenedWithSurprise;
            if (outcome == BashOutcome.StayedClosed) alert = true;
            group = group.Observe(tick, approach.Bash == null ? "LubricatedDoor" : "BashedDoor", Door, mapped: true)
                .Observe(tick, outcome switch
                {
                    BashOutcome.OpenedWithSurprise => "SurprisedRoomOccupants",
                    BashOutcome.Opened => "OpenedDoor",
                    _ => "DoorStayedShut"
                }, Door, mapped: true);
            if (approach.EncounterTriggered)
            {
                group = ResolveWanderingEncounter(group, town, tick, ref trip, ref dice);
                if (!ExpeditionLight.Retained(group, lantern) &&
                    ExpeditionLight.LightFixture(town, ref group, ref trip, tick, Door, ref dice, out lantern) == 0)
                    return Home(group.Observe(tick, "TurnedBackInDarkness", Door), tick);
            }
        }

        if (opened)
        {
            // The authored occupants yield the passage when approached.
            group = group.Observe(tick, "OccupantsYielded", Door)
                .Observe(tick, "DiscoveredChamber", Chamber, mapped: true, briefingTag: Chamber);
            group = Recover(group, RecoveredLoot.SmallSiteCoins, tick, tryRecover);
            group = Recover(group, town.SmallSite.BookInsteadOfCup
                ? new("small-site-book", LootKind.Book, 70) : RecoveredLoot.SmallSiteCup, tick, tryRecover);
        }
        return Home(group, tick, watches: trip.Fugitive == null ? 1 : 2);
    }

    private static TravelGroup ResolveWanderingEncounter(TravelGroup group, TownState town, int tick, ref Expedition trip, ref Dice dice)
    {
        group = group.Observe(tick, "MetWanderingScouts", Fork);
        if (town.SmallSite.SplitOnWanderingEncounter && trip.Fugitive == null && group.Members.Length > 1)
        {
            // The scouts' sudden approach tests a single exposed member in this authored encounter.
            var runner = group.Members[0];
            if (dice.Roll(6) + dice.Roll(6) > town.Negotiations[runner.Id].BaseMorale)
            {
                group = group.Observe(tick, "FledAtRoundStart", Fork, runner.Id);
                var side = (group with { Members = [runner] })
                    .Observe(tick, "FoundWaysideMarker", Landmark, runner.Id, mapped: true, briefingTag: Landmark);
                trip = trip with { Fugitive = Home(side, tick) };
                group = (group with { Members = group.Members.Remove(runner) }).Observe(tick, "LookedForCompanion", Fork);
            }
        }
        return group.Observe(tick, "WanderingScoutsPassed", Fork);
    }

    private static TravelGroup Recover(TravelGroup group, RecoveredLoot item, int tick, TryRecoverItem tryRecover)
    {
        if (!tryRecover(item.Id)) return group;
        var carrier = group.Members.First(m => m.Health.Mobile);
        return group.Observe(tick, "RecoveredSmallSiteTreasure", Chamber, carrier.Id, subject: item.Id)
            with { Members = group.Members.Replace(carrier, carrier with { Loot = carrier.Loot.Add(item) }) };
    }

    private static TravelGroup Home(TravelGroup group, int tick, int watches = 1) =>
        group.Observe(tick, "ReturnedToEntrance", Entrance)
            with { Activity = Activity.HomewardRoad, WatchesLeft = watches, SurfaceExit = Entrance };
}
