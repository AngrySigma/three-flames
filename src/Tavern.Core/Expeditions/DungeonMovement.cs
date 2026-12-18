using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Simulation;
using Tavern.Core.Town;

namespace Tavern.Core.Expeditions;

public sealed record DungeonLightPlan(string Choice, int Current, int Loaded, int Casualty);
public sealed record DungeonLightForecast(string Room, int Available, int ReturnNow, int ReturnLoaded,
    int ReturnCasualty, ImmutableArray<DungeonLightPlan> Advance, int Band);

internal sealed partial class DungeonDelve
{
    private DungeonLightForecast? lightForecast;
    private string Direction(DungeonEdge edge) => edge.Id + ":" + room;

    private bool CanApproach(DungeonEdge edge) => !blocked.Contains(Direction(edge)) && Fits(edge);

    private bool Fits(DungeonEdge edge) => edge.Access switch
    {
        "no-casualty" => MovingGroup.Members.All(m => m.Health.Mobile),
        "small-load" => MovingGroup.Members.All(m => m.Health.Mobile && m.Supplies.All(id => !IsOversized(id))) && Pace >= 60,
        "empty-pack" => MovingGroup.Members.All(m => m.Health.Mobile && m.Loot.IsEmpty &&
            m.Supplies.All(id => !IsOversized(id))),
        _ => true
    };

    private bool IsOversized(string id) =>
        ((!group.MarketGear.IsDefault ? group.MarketGear.FirstOrDefault(i => i.Id == id) : null) ??
            PlaytestEconomy.FindSupply(id))?.Load == LoadKind.Oversized;

    private bool Passable(DungeonEdge edge, string from) => Fits(edge) && !blocked.Contains(edge.Id + ":" + from) &&
        (edge.From != from || edge.InwardFlag == null || flags.Contains(edge.InwardFlag));

    private DungeonEdge? FindRoute(string goal) => Route(goal, room, Math.Max(30, Pace), LightRemaining == 0).First;

    private int LightBand(ImmutableArray<WeightedAction>.Builder choices, string? goal)
    {
        lightForecast = null;
        if (room == site.Approach.To || choices.Count == 0) return 0;
        int pace = Pace;
        int home = Route(site.Approach.To, room, pace).Turns;
        if (home >= 1000) return 0;

        var party = MovingGroup;
        var parcel = new RecoveredLoot("projected-load", LootKind.Equipment, 0);
        int loaded = party.Members.Where(m => m.Health.Mobile).Select(m =>
            PaceOf(party with { Members = party.Members.Replace(m, m with { Loot = m.Loot.Add(parcel) }) }))
            .DefaultIfEmpty(pace).Max();
        int casualty = party.Members.Where(m => m.Health.Mobile).Select(m =>
            PaceOf(party with { Members = party.Members.Replace(m, m with { Health = m.Health with { Mobile = false } }) }))
            .DefaultIfEmpty(pace).Min();

        // For an unknown goal use only the next visible act. A known goal uses
        // the estimated remaining approach and then the full homeward route.
        var forecasts = ImmutableArray.CreateBuilder<DungeonLightPlan>();
        if (goal != null)
        {
            var planned = Route(goal, room, pace);
            if (planned.Turns < 1000)
                forecasts.Add(Forecast(goal, Math.Max(1, planned.Turns), goal, null));
        }
        if (forecasts.Count == 0)
        {
            foreach (var choice in choices)
            {
                var edge = site.Edges.FirstOrDefault(e => e.Id == choice.Id);
                if (edge?.FromRoom(room) is not { } next)
                    forecasts.Add(Forecast(choice.Id, 1, room, null));
                else if (mapped.Contains(edge.Id) || traversed.Contains(edge.Id))
                    forecasts.Add(Forecast(choice.Id, DivideUp(edge.Feet, mapped.Contains(edge.Id) ? pace * 2 : pace), next, edge));
                else
                {
                    // This is a visible but uncharted opening. A known estimate or
                    // one reversible turn gives the forecast its outward horizon.
                    int feet = edge.EstimatedFeet ?? pace;
                    int advance = DivideUp(feet, pace);
                    forecasts.Add(new(choice.Id, Reversible(edge, advance, feet, pace, false, false),
                        Reversible(edge, advance, feet, loaded, true, false), Reversible(edge, advance, feet, casualty, false, true)));
                }
            }
        }

        int now = WithRest(home);
        int loadedNow = BudgetFor(0, room, null, loaded, true, false);
        int casualtyNow = BudgetFor(0, room, null, casualty, false, true);
        int band = LightRemaining <= now ? 3 :
            forecasts.All(plan => plan.Current > LightRemaining) || forecasts.All(plan => plan.Loaded > LightRemaining) ? 2 :
            forecasts.All(plan => plan.Casualty > LightRemaining) ? 1 : 0;
        lightForecast = new(room, LightRemaining, now, loadedNow, casualtyNow, forecasts.ToImmutable(), band);
        return band;

        DungeonLightPlan Forecast(string choice, int advance, string from, DungeonEdge? edge) =>
            new(choice, BudgetFor(advance, from, edge, pace, false, false), BudgetFor(advance, from, edge, loaded, true, false),
                BudgetFor(advance, from, edge, casualty, false, true));

        int BudgetFor(int advance, string from, DungeonEdge? edge, int speed, bool added, bool hurt)
        {
            if (speed == 0) return 1000;
            int back = Route(site.Approach.To, from, speed, added: added, carried: hurt).Turns;
            if (edge != null && edge.FromRoom(from) == room && FitsProjected(edge, added, hurt))
                back = Math.Min(back, Route(site.Approach.To, room, speed, added: added, carried: hurt).Turns +
                    DivideUp(edge.Feet, mapped.Contains(edge.Id) ? speed * 2 : speed));
            return WithRest(advance + back);
        }

        int Reversible(DungeonEdge edge, int advance, int feet, int speed, bool added, bool hurt) =>
            speed == 0 || !FitsProjected(edge, added, hurt) ? 1000 :
                WithRest(advance + DivideUp(feet, speed) + Route(site.Approach.To, room, speed, added: added, carried: hurt).Turns);

        int WithRest(int active) => active <= 0 ? 0 : active >= 1000 ? 1000 : active + (activeTurns + active - 1) / 5;
    }

    private static int DivideUp(int distance, int pace) => (distance + pace - 1) / pace;

    private static bool FitsProjected(DungeonEdge edge, bool added, bool carried) =>
        (!added || edge.Access != "empty-pack") && (!carried || edge.Access == null);

    private (DungeonEdge? First, int Turns) Route(string goal, string start, int pace, bool dark = false,
        bool added = false, bool carried = false)
    {
        var queue = new PriorityQueue<(string Room, DungeonEdge? First), (int Turns, int Order)>();
        var distances = new Dictionary<string, int>(StringComparer.Ordinal) { [start] = 0 };
        int order = 0;
        queue.Enqueue((start, null), (0, order++));
        while (queue.TryDequeue(out var at, out var cost))
        {
            if (cost.Turns != distances[at.Room]) continue;
            if (at.Room == goal) return (at.First, cost.Turns);
            foreach (var edge in site.Edges)
            {
                if (!(mapped.Contains(edge.Id) || traversed.Contains(edge.Id)) ||
                    edge.FromRoom(at.Room) is not { } next || !Passable(edge, at.Room) || !FitsProjected(edge, added, carried)) continue;
                int speed = MovementSpeed(edge, pace, dark);
                int distance = cost.Turns + (edge.Feet + speed - 1) / speed;
                if (distances.TryGetValue(next, out int known) && known <= distance) continue;
                distances[next] = distance;
                queue.Enqueue((next, at.First ?? edge), (distance, order++));
            }
        }
        return (null, 1000);
    }

    private bool Reconnect()
    {
        var exits = site.Edges.Where(e => e.FromRoom(room) != null && CanApproach(e) &&
            !traversedDirections.Contains(Direction(e))).ToArray();
        if (exits.Length == 0) return false;
        ObserveOnce("DungeonReport", "lost-route", "We lost our route and felt for a passage we could place on the map.");
        var choices = exits.Select(e => new WeightedAction(e.Id, 1, [new("ReconnectWithMap", 16)]))
            .Append(new("wait", 1, [])).ToImmutableArray();
        string selection = Decide("DungeonLostRoute", choices);
        if (selection == "wait")
        {
            BeforeTurn();
            EndTurn("wait", room, site.Rooms.First(r => r.Id == room).Wandering);
        }
        else Move(exits.First(e => e.Id == selection));
        return true;
    }

    private bool TryMoveHome(DungeonEdge home)
    {
        string start = room;
        Move(home);
        return room != start || !Passable(home, start);
    }

    private void Move(DungeonEdge edge)
    {
        string from = room;
        string? next = edge.FromRoom(from);
        if (next == null) return;
        traversedDirections.Add(Direction(edge));
        bool wasReturning = goingHome;
        approaching = edge;
        foreach (var trigger in site.Triggers.Where(t => t.Location == edge.Id && t.Activation == "approach" && CanTrigger(t)))
        {
            Trigger(trigger);
            if (Pace == 0 || !wasReturning && goingHome) break;
        }
        approaching = null;
        if (!Passable(edge, from) || Pace == 0 || room != from || (!wasReturning && goingHome)) return;

        int left = edge.Feet;
        bool lit = true;
        walking = edge.Id;
        walkingFeet = 0;
        walkingProfile = WalkingProfile(from, next);
        walkingInterrupted = false;
        while (left > 0 && Pace > 0 && !walkingInterrupted)
        {
            BeforeTurn();
            int pace = Pace;
            if (pace == 0) break;
            int speed = MovementSpeed(edge, pace, light == 0);
            lit &= light > 0;
            left -= speed;
            walkingFeet = Math.Min(edge.Feet, walkingFeet + speed);
            EndTurn("move", edge.Id, walkingProfile, pace);
        }
        if (walkingInterrupted && left > 0) BackOutOfPassage(edge);
        walking = null;
        if (left > 0 || Pace == 0) return;
        room = next;
        traversed.Add(edge.Id);
        if (lit && mapped.Add(edge.Id))
            Observe("DungeonPassageMapped", edge.Id, edge.Cue.Text, mapped: true);
        Arrive(lit);
    }

    private int MovementSpeed(DungeonEdge edge, int pace, bool dark) =>
        (mapped.Contains(edge.Id) ? 2 * pace : pace) / (dark ? 2 : 1);

    private void BackOutOfPassage(DungeonEdge edge)
    {
        while (walkingFeet > 0 && Pace > 0)
        {
            BeforeTurn();
            int pace = Pace;
            if (pace == 0) break;
            int speed = MovementSpeed(edge, pace, light == 0);
            walkingFeet = Math.Max(0, walkingFeet - speed);
            EndTurn("backtrack", edge.Id, walkingProfile, pace);
        }
    }

    private void Arrive(bool litArrival = false)
    {
        var place = site.Rooms.First(r => r.Id == room);
        if ((litArrival || light > 0) && reportedRooms.Add(room))
        {
            witnessed.Add(place.Cue.Id);
            Observe("DungeonRoomMapped", room, place.Cue.Text, mapped: true);
        }
        else Witness(place.Cue);
        foreach (var edge in site.Edges.Where(e => e.FromRoom(room) != null)) Witness(edge.Cue, force: litArrival);
        ResolveRemains();
        string arrived = room;
        foreach (var trigger in site.Triggers.Where(t => t.Location == arrived))
        {
            if (room != arrived || group.Members.IsEmpty) break;
            if ((!trigger.RequiresLight || light > 0 || litArrival) && Meets(trigger.Requires))
                Witness(trigger.Cue, force: litArrival);
            if (trigger.Activation == "entry" && CanTrigger(trigger)) Trigger(trigger);
        }
        foreach (var pickup in site.Pickups.Where(p => Available(p.Id, room) && (light > 0 || litArrival)))
            See(pickup);
        if (Briefing?.ReturnWhenSeenId is { } stop &&
            site.Objectives.Any(o => o.Id == stop && witnessed.Contains(o.Cue)))
            goingHome = true;
    }

    private string? WalkingProfile(string from, string to)
    {
        var here = site.Rooms.First(r => r.Id == from).Wandering;
        var next = site.Rooms.First(r => r.Id == to).Wandering;
        return here == "shallow" || next == "shallow" ? "shallow" : here ?? next;
    }

    private void BeforeTurn(bool emergency = false)
    {
        EnsureLight();
        if (emergency || activeTurns < 5) return;
        activeTurns -= 5;
        bool insidePassage = walking != null && walkingFeet > 0;
        EndTurn("rest", insidePassage ? walking! : room,
            insidePassage ? walkingProfile : site.Rooms.First(r => r.Id == room).Wandering);
        Observe("DungeonReport", "rested", "We stopped for a turn to rest.");
        EnsureLight();
    }

    private void EnsureLight()
    {
        if (light > 0 || group.FindSupply("torch") is not { } torch) return;
        lightSource = torch;
        group = ExpeditionTravel.UseSupply(group, torch, tick, room, "LitTorch");
        trip = trip with { UsedSupplies = trip.UsedSupplies.Add(torch) };
        light = 6;
    }

    private void EndTurn(string action, string location, string? profile, int pace = 0)
    {
        string? source = light > 0 ? lightSource : null;
        if (light > 0) light--;
        if (action != "rest") activeTurns++;
        turns.Add(new DungeonTurn(turns.Count + 1, action, location, light, source, pace, true)
            { PassageFeet = walking == location ? walkingFeet : null });
        Wander(profile);
    }

    private void Wander(string? profile)
    {
        if (profile == null || dice.Roll(6) != 1) return;
        var entries = site.Wandering.First(w => w.Id == profile).Results;
        string result = Decide("DungeonWandering:" + profile,
            entries.Select(w => new WeightedAction(w.Id, w.Weight, [])).ToImmutableArray());
        var encounter = entries.First(w => w.Id == result);
        var approach = encounter.NeedsApproach ? WanderApproach() : null;
        if (encounter.NeedsApproach && approach == null || encounter.Once && !delveWandering.Add(encounter.Id))
        {
            if (encounter.Fallback != null)
                Witness(entries.First(w => w.Id == encounter.Fallback).Cue, repeat: true);
            return;
        }
        Witness(encounter.Cue, repeat: !encounter.Once);
        if (encounter.Stage == null || resolvingWander) return;
        resolvingWander = true;
        wanderApproach = approach?.Id;
        ResolveStages(encounter.Stage);
        wanderApproach = null;
        resolvingWander = false;
    }

    private DungeonEdge? WanderApproach()
    {
        if (walking != null) return site.Edges.First(e => e.Id == walking);
        return site.Edges.Where(e => e.FromRoom(e.From) == room && OpenFrom(e, e.From) ||
            e.FromRoom(e.To) == room && OpenFrom(e, e.To)).MinBy(e => e.Id, StringComparer.Ordinal);

        bool OpenFrom(DungeonEdge edge, string from) => !blocked.Contains(edge.Id + ":" + from) &&
            (from != edge.From || edge.InwardFlag == null || flags.Contains(edge.InwardFlag));
    }

}
