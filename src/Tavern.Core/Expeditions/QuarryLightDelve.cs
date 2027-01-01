using System;
using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Simulation;
using Tavern.Core.Town;

namespace Tavern.Core.Expeditions;

internal static class QuarryLightDelve
{
    internal static TravelGroup Resolve(TravelGroup group, QuarryLightRoute route, TownState town, bool hasLight, int tick,
        ref Expedition trip, ref Dice dice)
    {
        int light = hasLight ? route.LightTurns : 0;
        int pace = QuarryDelve.CarryPace(group, town, out _);
        if (pace == 0) return group with { Activity = Activity.Stranded };
        int turn = 0;
        long distance;
        if (route.KnownExitFeet is int known) distance = known;
        else
        {
            // At the blind fork both corridors are accessible. Only traversal
            // reveals the notched landmark where the party can place itself again.
            group = Reconnect(group, town, route.HeadingHome, tick, pace, ref turn, ref light, ref trip, ref dice);
            distance = 180; // Mapped distance from the notched stone to the entrance.
        }
        bool mapped = !route.KnownExitFeet.HasValue || route.Mapped;
        int rate = pace * (mapped ? 2 : 1);
        var loads = ReturnLoads(group, town, pace, route.HeavierLoadPoints);
        LightBand? previous = null;
        int goal = Math.Min((int)route.ProposedAdvanceTurns, route.GoalTurns ?? route.ProposedAdvanceTurns);
        for (int advanced = 0; advanced <= goal; advanced++)
        {
            int? goalLeft = route.GoalTurns is byte goalTurns ? Math.Max(0, goalTurns - advanced) : null;
            int proposed = advanced == goal ? 0 : route.ProposedAdvanceTurns;
            int available = light + SpellPreparation.ReserveLight(town, group, tick, trip) +
                LightReserve.Turns(group.Members.SelectMany(m => m.Supplies));
            var forecast = LightForecast.Estimate(available, distance, proposed, goalLeft, pace, loads, mapped);
            var choice = forecast.Decide(previous, independentTrigger: false, route.HeadingHome, ref dice);
            previous = forecast.Band;
            if (choice != null)
            {
                trip = trip with { Decisions = trip.Decisions.Add(new ExpeditionDecision(tick, "LightReturn", null, choice)
                    { Light = forecast, ExplorationTurn = turn }) };
                if (choice.Action == "GoHome")
                {
                    group = group.Observe(tick, route.HeadingHome ? "ContinuedHome" : "TurnedHome", "quarry-gallery");
                    break;
                }
            }
            if (advanced == goal)
            {
                if (choice?.Action == "ExploreHere")
                {
                    if (light == 0) light = ExpeditionLight.LightFixture(town, ref group, ref trip, tick, "quarry-gallery", ref dice, out _);
                    group = group.Observe(tick, "ExaminedGallery", "quarry-gallery", mapped: light > 0);
                    light = Math.Max(0, light - 1);
                    turn++;
                }
                break;
            }
            if (light == 0) light = ExpeditionLight.LightFixture(town, ref group, ref trip, tick, "quarry-gallery", ref dice, out _);
            distance += light > 0 ? rate : rate / 2;
            group = group.Observe(tick, "AdvancedInGallery", "quarry-gallery", mapped: light > 0);
            light = Math.Max(0, light - 1);
            turn++;
        }

        // Get home at the party's actual pace; darkness slows any unlit remainder.
        bool litReturn = Walk(distance, rate, ref light, ref turn, town, tick, ref group, ref trip, ref dice);
        return group.Observe(tick, "ReturnedToEntrance", "quarry-entrance", mapped: litReturn, value: turn)
            with { Activity = Activity.HomewardRoad, WatchesLeft = Expedition.RoadWatches };
    }

    private static ImmutableArray<ReturnPace> ReturnLoads(TravelGroup group, TownState town, int pace, int? heavierLoad)
    {
        var rates = ImmutableArray.CreateBuilder<ReturnPace>();
        if (heavierLoad is int load)
            rates.Add(new("HeavierLoad", Math.Min(pace, PartyPreparation.FeetPerTurn(load))));
        if (group.Members.Length > 1 && group.Members.All(m => m.Health.Mobile))
            foreach (var member in group.Members)
            {
                var injured = member with { Health = member.Health with { Mobile = false } };
                var carrying = group with { Members = group.Members.Replace(member, injured) };
                rates.Add(new("Carry:" + member.Id, QuarryDelve.CarryPace(carrying, town, out _)));
            }
        return rates.ToImmutable();
    }

    private static TravelGroup Reconnect(TravelGroup group, TownState town, bool headingHome, int tick, int pace, ref int turn, ref int light,
        ref Expedition trip, ref Dice dice)
    {
        group = group.Observe(tick, "LostRoute", "blind-fork");
        while (true)
        {
            var decision = Expedition.Decide(ref trip, tick, "LostRoute", null,
                [new("SeekMap", 1, [new("Lost", 16)]), new("Wait", 1, [])], ref dice);
            if (decision.Action == "SeekMap") break;
            if (light == 0) light = ExpeditionLight.LightFixture(town, ref group, ref trip, tick, "blind-fork", ref dice, out _);
            group = group.Observe(tick, "WaitedAtFork", "blind-fork");
            light = Math.Max(0, light - 1);
            turn++;
        }
        group = group.Observe(tick, "SeekingMap", "blind-fork", subject: headingHome ? "GoHome" : "Explore");
        var corridor = Expedition.Decide(ref trip, tick, "AccessibleCorridor", null,
            [new("LeftPassage", 1, []), new("RightPassage", 1, [])], ref dice);
        if (corridor.Action == "LeftPassage")
        {
            bool lit = Walk(90, pace, ref light, ref turn, town, tick, ref group, ref trip, ref dice);
            group = group.Observe(tick, "ReachedBlindEnd", "side-passage", mapped: lit);
            Walk(90, pace, ref light, ref turn, town, tick, ref group, ref trip, ref dice); // Retrace the dead end and take the other corridor.
        }
        bool mapped = Walk(90, pace, ref light, ref turn, town, tick, ref group, ref trip, ref dice);
        return group.Observe(tick, "ReconnectedWithMap", "notched-stone", mapped: mapped);
    }

    private static bool Walk(long feet, int pace, ref int light, ref int turn, TownState town, int tick,
        ref TravelGroup group, ref Expedition trip, ref Dice dice)
    {
        // This fixture walks uninterrupted stretches in one operation.
        while ((long)light * pace < feet)
        {
            int extra = ExpeditionLight.LightFixture(town, ref group, ref trip, tick, "quarry-gallery", ref dice, out _);
            if (extra == 0) break;
            light += extra;
        }
        long litFeet = Math.Min(feet, (long)light * pace);
        int litTurns = (int)((litFeet + pace - 1) / pace);
        long darkFeet = feet - litFeet;
        bool mapped = light > 0 && darkFeet == 0;
        light -= litTurns;
        turn += litTurns + (int)((darkFeet + pace / 2 - 1) / (pace / 2));
        return mapped;
    }
}
