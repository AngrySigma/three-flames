using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json.Serialization;
using Tavern.Core.Simulation;
using Tavern.Core.Town;

namespace Tavern.Core.Expeditions;

public sealed record DungeonLightPlan(string Choice, int Current, int Loaded, int Casualty);
public sealed record DungeonLightForecast(string Room, int Available, int ReturnNow, int ReturnLoaded,
    int ReturnCasualty, ImmutableArray<DungeonLightPlan> Advance, int Band)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Passage { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? PassageFeet { get; init; }
}

internal sealed partial class DungeonDelve
{
    private DungeonLightForecast? lightForecast;
    private string Direction(DungeonEdge edge) => edge.Id + ":" + room;

    private bool CanApproach(DungeonEdge edge) => !blocked.Contains(Direction(edge)) && Fits(edge);

    private bool HasRigidFreight => MovingGroup.Members.Any(m => !m.Health.Mobile ||
        m.Loot.Any(i => site.Pickups.Any(p => p.Id == i.Id && p.Load == "rigid")) ||
        m.Supplies.Any(id => site.Pickups.Any(p => p.Id == id && p.Load == "rigid")));

    private bool LeaveBlockedFreight()
    {
        if (site.Id != CastleForecast.SiteId || !HasRigidFreight) return false;
        var carried = group.Members.SelectMany(m => m.Supplies.Concat(m.Loot.Select(i => i.Id))).ToHashSet();
        var loads = site.Pickups.Where(p => p.Load == "rigid" && carried.Contains(p.Id)).ToList();
        foreach (var load in loads) PlaceLoose(load.Id);
        return loads.Count > 0;
    }

    private bool Fits(DungeonEdge edge) => (edge.Freight == null || !HasRigidFreight ||
        edge.AllowsFreight(flags)) && edge.Access switch
    {
        "no-casualty" => MovingGroup.Members.All(m => m.Health.Mobile),
        "small-load" => MovingGroup.Members.All(m => m.Health.Mobile && m.Supplies.All(id => !IsOversized(id)) &&
            m.WithCurrentKit(town).Equipped.All(i => i.Load != LoadKind.Oversized)) && Pace >= 60,
        "empty-pack" => MovingGroup.Members.All(m => m.Health.Mobile && m.Loot.IsEmpty) &&
            (released == null || released.Captivity.Group.Members.All(m => m.Supplies.All(id => id == lightSource) &&
                m.WithCurrentKit(town).Equipped.All(i => i.Load != LoadKind.Oversized))),
        _ => true
    };

    private bool IsOversized(string id) =>
        ((!group.MarketGear.IsDefault ? group.MarketGear.FirstOrDefault(i => i.Id == id) : null) ??
            PlaytestEconomy.FindSupply(id) ?? town.RecoveredPersonalGear(id))?.Load == LoadKind.Oversized;

    private void StageGear(bool rack = false)
    {
        foreach (var member in group.Members)
        {
            var armour = member.Armour(town);
            var packed = member.Supplies.Where(id => id != lightSource && id != armour.Worn?.Id &&
                (!rack || IsOversized(id))).ToImmutableArray();
            var person = member.WithCurrentKit(town);
            var longKit = person.Equipped.Where(i => i.Load == LoadKind.Oversized).Select(i => i.Id).ToImmutableArray();
            foreach (string id in packed) Stage(member.Id, id, personal: false, SupplyName(id));
            foreach (string id in longKit) Stage(member.Id, id, personal: true, person.Equipped.First(i => i.Id == id).Name);
            var retained = member with { Supplies = member.Supplies.RemoveRange(packed) };
            if (!longKit.IsEmpty)
                retained = retained with { PersonalKit = person.Equipped.Select(i => i.Id).Except(longKit).ToImmutableArray() };
            if (retained.ReadiedSwordId != null && packed.Contains(retained.ReadiedSwordId)) retained = retained with { ReadiedSwordId = null };
            if (packed.Any(id => PlaytestEconomy.SupplyKind(id) == "shield")) retained = retained with { ShieldReadied = false };
            group = group with { Members = group.Members.Replace(member, retained) };
        }

        void Stage(string owner, string id, bool personal, string name)
        {
            stagedGear.Add(new(owner, id, room, personal));
            Observe("DungeonReport", id, rack ? "{actor} took a numbered tag for " + name + " at the arms rack." :
                "{actor} left " + name + " beside the squeeze.", owner);
        }
    }

    private void RetrieveGear()
    {
        foreach (var item in stagedGear.Where(s => s.Room == room).ToArray())
        {
            var available = group;
            if (!item.Personal && SterzingMarketState.IsMarketInstance(item.Id) &&
                (available.MarketGear.IsDefault || !available.MarketGear.Any(i => i.Id == item.Id)))
            {
                var marketItem = town.Market?.PackableStock(trip.Entry.DepartureTick - 1).FirstOrDefault(i => i.Id == item.Id);
                if (marketItem == null) continue;
                available = available with { MarketGear = (available.MarketGear.IsDefault ? ImmutableArray<Item>.Empty : available.MarketGear).Add(marketItem) };
            }
            foreach (var member in group.Members.Where(m => m.Health.Mobile && (room != "rf-08" || m.Id == item.OwnerId))
                .OrderByDescending(m => m.Id == item.OwnerId))
            {
                var restored = item.Personal
                    ? member.Id == item.OwnerId
                        ? member with { PersonalKit = member.WithCurrentKit(town).Equipped.Select(i => i.Id).Append(item.Id).Distinct().ToImmutableArray() }
                        : member with { Loot = member.Loot.Add(new(TownState.PersonalGearId(item.OwnerId, item.Id), LootKind.Equipment, 0, false)) }
                    : member with { Supplies = member.Supplies.Add(item.Id) };
                var next = available with { Members = available.Members.Replace(member, restored) };
                var movers = released is { } guest ? next with { Members = next.Members.Add(guest.Captivity.Group.Members[0]) } : next;
                if (PaceOf(movers) == 0) continue;
                group = next;
                if (!item.Personal && objects.ContainsKey(item.Id) && town.DungeonProp(item.Id) != null)
                    objects[item.Id] = objects[item.Id] with { Claim = trip.Entry.DepartureTick };
                stagedGear.Remove(item);
                string name = item.Personal ? town.Applicant(item.OwnerId)!.Equipped.First(i => i.Id == item.Id).Name : SupplyName(item.Id);
                Observe("DungeonReport", item.Id, "{actor} collected " + name + " left here.", member.Id);
                break;
            }
        }
    }

    private string SupplyName(string id) =>
        (group.MarketGear.IsDefault ? null : group.MarketGear.FirstOrDefault(i => i.Id == id))?.Name ??
        PlaytestEconomy.FindSupply(id)?.Name ?? town.DungeonProp(id)?.Name ?? town.RecoveredPersonalGear(id)?.Name ?? id;

    // Both approaches to a guard share a clearance flag. Sleep allows crossing
    // until the guard wakes, without writing that flag to the world.
    private readonly Dictionary<string, int> unguardedUntil = new();

    private bool OpenFrom(DungeonEdge edge, string from) => !blocked.Contains(edge.Id + ":" + from) &&
        (edge.GateFrom(from) is not { } gate || flags.Contains(gate) ||
            unguardedUntil.GetValueOrDefault(gate) > turns.Count);

    private bool Passable(DungeonEdge edge, string from) => Fits(edge) && OpenFrom(edge, from);

    private DungeonEdge? FindRoute(string goal) => Route(goal, room, Math.Max(30, Pace), LightRemaining == 0).First;

    // Only consider forks we visited and openings we actually saw. A traversed
    // corridor can lead to another objective, but is never an objective by itself.
    private DungeonRoom? NextFork() => site.Rooms
        .Where(r => r.Id != room && reportedRooms.Contains(r.Id) && site.Edges.Any(e =>
            e.FromRoom(r.Id) != null && !traversed.Contains(e.Id) && witnessed.Contains(e.Cue.Id) &&
            !traversedDirections.Contains(e.Id + ":" + r.Id) && Passable(e, r.Id)))
        .Select(r => (Room: r, Cost: Route(r.Id, room, Pace, LightRemaining == 0).Turns))
        .Where(r => r.Cost < 1000).OrderBy(r => r.Cost).Select(r => r.Room).FirstOrDefault();

    private void RetraceTo(DungeonRoom fork)
    {
        Observe("DungeonReport", "branch-retrace", $"We turned back toward {fork.Name} to try another passage.");
        // Pay normal movement costs. Reconsider at the fork or after an interruption,
        // without redrawing the same Home decision in each corridor.
        while (room != fork.Id && !goingHome && strandedPassage == null && Pace > 0 && turns.Count < 150 &&
            FindRoute(fork.Id) is { } edge)
        {
            string from = room;
            int pace = Pace;
            int wounds = group.Members.Sum(m => m.Health.Wounds);
            Move(edge);
            if (room == from || Pace != pace || group.Members.Sum(m => m.Health.Wounds) != wounds) break;
        }
    }

    private int LoadedPace
    {
        get
        {
            var party = MovingGroup;
            var parcel = new RecoveredLoot("projected-load", LootKind.Equipment, 0);
            return party.Members.Where(m => m.Health.Mobile).Select(m =>
                PaceOf(party with { Members = party.Members.Replace(m, m with { Loot = m.Loot.Add(parcel) }) }))
                .DefaultIfEmpty(Pace).Max();
        }
    }

    private int LightBand(ImmutableArray<WeightedAction>.Builder choices, string? goal, DungeonRoom? fork)
    {
        lightForecast = null;
        if (room == site.Approach.To || choices.Count == 0) return 0;
        int pace = Pace;
        int home = Route(site.Approach.To, room, pace).Turns;
        if (home >= 1000) return 0;

        var party = MovingGroup;
        int loaded = LoadedPace;
        int casualty = party.Members.Where(m => m.Health.Mobile).Select(m =>
            PaceOf(party with { Members = party.Members.Replace(m, m with { Health = m.Health with { Mobile = false } }) }))
            .DefaultIfEmpty(pace).Min();

        // Only the alternative actually following a known goal route uses the
        // remaining approach to that goal. Other alternatives have their own cost.
        var forecasts = ImmutableArray.CreateBuilder<DungeonLightPlan>();
        var planned = goal == null ? (First: (DungeonEdge?)null, Turns: 1000) : Route(goal, room, pace);
        foreach (var choice in choices)
        {
            var edge = site.Edges.FirstOrDefault(e => e.Id == choice.Id);
            if (fork != null)
            {
                // A one-turn advance into an untried opening and one turn back
                // beyond the mapped approach. No knowledge of the room beyond it.
                int approach = Route(fork.Id, room, pace).Turns;
                forecasts.Add(Forecast(choice.Id, approach + 2, fork.Id, null));
            }
            else if (goal != null && edge != null && edge == planned.First)
                forecasts.Add(Forecast(choice.Id, Math.Max(1, planned.Turns), goal, null));
            else if (choice.Id.StartsWith("action:", StringComparison.Ordinal))
                forecasts.Add(Forecast(choice.Id, StageForecastTurns(choice.Id[7..]), room, null));
            else if (choice.Id.EndsWith(":leave", StringComparison.Ordinal))
                forecasts.Add(Forecast(choice.Id, 0, room, null));
            else if (edge?.FromRoom(room) is not { } next)
                forecasts.Add(Forecast(choice.Id, 1, room, null));
            else if (mapped.Contains(edge.Id) || traversed.Contains(edge.Id))
                forecasts.Add(Forecast(choice.Id, DivideUp(edge.Feet, mapped.Contains(edge.Id) ? pace * 2 : pace), next, edge));
            else
            {
                // This is a visible but uncharted opening. A known estimate or
                // one turn gives the forecast its outward horizon.
                int feet = edge.EstimatedFeet ?? pace;
                int advance = DivideUp(feet, pace);
                forecasts.Add(new(choice.Id, Uncharted(edge, next, advance, feet, pace, false, false),
                    Uncharted(edge, next, advance, feet, loaded, true, false), Uncharted(edge, next, advance, feet, casualty, false, true)));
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

        int Uncharted(DungeonEdge edge, string next, int advance, int feet, int speed, bool added, bool hurt)
        {
            if (speed == 0) return 1000;
            int back = Route(site.Approach.To, next, speed, added: added, carried: hurt).Turns;
            if (!edge.OneWay && FitsProjected(edge, added, hurt))
                back = Math.Min(back, DivideUp(feet, speed) + Route(site.Approach.To, room, speed, added: added, carried: hurt).Turns);
            return WithRest(advance + back);
        }

        int WithRest(int active) => active <= 0 ? 0 : active >= 1000 ? 1000 : active + (activeTurns + active - 1) / 5;
    }

    private static int DivideUp(int distance, int pace) => (distance + pace - 1) / pace;

    private bool FitsProjected(DungeonEdge edge, bool added, bool carried) =>
        (!added || edge.Access != "empty-pack") && (!carried || edge.Access == null && edge.AllowsFreight(flags));

    private (DungeonEdge? First, int Turns) Route(string goal, string start, int pace, bool dark = false,
        bool added = false, bool carried = false, bool freight = false)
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
                if (freight && !edge.AllowsFreight(flags) || !(mapped.Contains(edge.Id) || traversed.Contains(edge.Id)) ||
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

    private bool CanAffordHomeDetour()
    {
        if (Pace == 0) return false;
        int homeTurns = Route(site.Approach.To, room, Pace).Turns;
        if (homeTurns >= 1000) return false;
        int active = homeTurns + 2; // One turn to look and one to retrace.
        return LightRemaining >= active + (activeTurns + active - 1) / 5;
    }

    private void Move(DungeonEdge edge, bool homeDetour = false)
    {
        string from = room;
        string? next = edge.FromRoom(from);
        if (next == null) return;
        traversedDirections.Add(Direction(edge));
        bool wasReturning = goingHome;
        approaching = edge;
        foreach (var trigger in site.Triggers.Where(t => t.Location == edge.Id && t.Activation == "approach"))
        {
            // A sleeping guard is absent on both approaches, even on an unlocked way out.
            if ((edge.GateFrom(from) ?? edge.InwardFlag) is { } gate && unguardedUntil.GetValueOrDefault(gate) > turns.Count &&
                trigger.Requires?.Clear.Contains(gate) == true) continue;
            if (!MakesContact(trigger, light > 0)) continue;
            if (!Trigger(trigger))
            {
                approaching = null;
                return;
            }
            if (Pace == 0 || !wasReturning && goingHome) break;
        }
        approaching = null;
        if (!Passable(edge, from) || Pace == 0 || room != from || (!wasReturning && goingHome) ||
            (homeDetour && !CanAffordHomeDetour())) return;
        if (edge.Access == "empty-pack") StageGear();
        if (from == "rf-08" && next is "rf-13" or "rf-17" && !flags.Contains("rf-alarm"))
            StageGear(rack: true);
        int decoy = decoys.FindIndex(d => d.Passage == edge.Id && !d.Crossed && d.DepartureTick == trip.Entry.DepartureTick);
        if (decoy >= 0) decoys[decoy] = decoys[decoy] with { Crossed = true };

        int left = edge.Feet;
        bool lit = true;
        walking = edge.Id;
        walkingFeet = 0;
        walkingProfile = WalkingProfile(from, next);
        walkingInterrupted = false;
        int previousReturn = Route(site.Approach.To, room, Pace).Turns;
        if (previousReturn is > 0 and < 1000) previousReturn = Math.Min(1000, previousReturn + (activeTurns + previousReturn - 1) / 5);
        int previousMargin = LightRemaining - previousReturn;
        while (left > 0 && Pace > 0 && !walkingInterrupted)
        {
            BeforeTurn();
            int pace = Pace;
            if (edge.OneWay && pace > 0 && Fits(edge)) walkingInterrupted = false;
            if (!Fits(edge)) break;
            if (pace == 0 || walkingInterrupted) break;
            if (homeDetour && !CanAffordHomeDetour())
            {
                walkingInterrupted = true;
                break;
            }
            int speed = MovementSpeed(edge, pace, light == 0);
            lit &= light > 0;
            left -= speed;
            walkingFeet = Math.Min(edge.Feet, walkingFeet + speed);
            EndTurn("move", edge.Id, walkingProfile, pace);
            if (left > 0 && !Fits(edge)) break;
            // An uncharted opening is a reversible one-turn look while heading
            // home. The actual segment may end before the next room is reached.
            if (homeDetour && left > 0) walkingInterrupted = true;
            if (edge.OneWay && left > 0 && Pace > 0 && Fits(edge)) walkingInterrupted = false;
            if (left > 0 && Pace > 0 && !goingHome && !walkingInterrupted && !edge.OneWay)
                ReassessInsidePassage(edge, pace, ref previousMargin, ref previousReturn);
        }
        if (left > 0 && walkingFeet > 0 && (edge.OneWay || !Fits(edge)))
        {
            strandedPassage = edge.Id;
            strandedPassageFeet = walkingFeet;
        }
        else if (walkingInterrupted && left > 0)
        {
            BackOutOfPassage(edge);
            RetrieveGear();
        }
        walking = null;
        if (left > 0 || Pace == 0) return;
        room = next;
        arrivalEdge = edge;
        traversed.Add(edge.Id);
        if (lit && mapped.Add(edge.Id))
            Observe("DungeonPassageMapped", edge.Id, edge.Cue.Text, mapped: true);
        Arrive(lit);
    }

    private void ReassessInsidePassage(DungeonEdge edge, int previousPace, ref int previousMargin, ref int previousReturn)
    {
        int pace = Pace;
        int current = RetreatBudget(pace, added: false, hurt: false);
        if (current >= 1000) return;
        int margin = LightRemaining - current;
        // A newly insufficient actual return is different from the earlier
        // uncertain projection at the opening. Do not redraw on every segment.
        bool insufficient = margin <= 0 && previousMargin > 0;
        bool changedPace = margin <= 0 && pace != previousPace && previousReturn != current;
        previousMargin = margin;
        previousReturn = current;
        if (!insufficient && !changedPace) return;

        var party = MovingGroup;
        int loaded = LoadedPace;
        int casualty = party.Members.Where(m => m.Health.Mobile).Select(m =>
            PaceOf(party with { Members = party.Members.Replace(m, m with { Health = m.Health with { Mobile = false } }) }))
            .DefaultIfEmpty(pace).Min();
        int estimate = mapped.Contains(edge.Id) || traversed.Contains(edge.Id) ? edge.Feet : edge.EstimatedFeet ?? walkingFeet + pace;
        int onward = DivideUp(Math.Max(1, estimate - walkingFeet), MovementSpeed(edge, pace, false));
        lightForecast = new(room, LightRemaining, current, RetreatBudget(loaded, true, false),
            RetreatBudget(casualty, false, true),
            [new(edge.Id, ContinueBudget(pace, false, false), ContinueBudget(loaded, true, false), ContinueBudget(casualty, false, true))], 3)
            { Passage = edge.Id, PassageFeet = walkingFeet };
        priorLightBand = 3;
        if (Decide("DungeonPassageLight", [new("home", 2, [new("LightForCurrentReturn", 6)]), new(edge.Id, 2, [])]) == "home")
        {
            goingHome = true;
            homeWasSelected = true;
            consideredHomeStops.Add(room);
            walkingInterrupted = true;
        }

        int RetreatBudget(int speed, bool added, bool hurt)
        {
            if (speed == 0 || !FitsProjected(edge, added, hurt)) return 1000;
            return WithRest(DivideUp(walkingFeet, MovementSpeed(edge, speed, false)) +
                Route(site.Approach.To, room, speed, added: added, carried: hurt).Turns);
        }

        int ContinueBudget(int speed, bool added, bool hurt)
        {
            if (speed == 0) return 1000;
            int back = Route(site.Approach.To, edge.FromRoom(room)!, speed, added: added, carried: hurt).Turns;
            if (FitsProjected(edge, added, hurt))
                back = Math.Min(back, DivideUp(estimate, MovementSpeed(edge, speed, false)) +
                    Route(site.Approach.To, room, speed, added: added, carried: hurt).Turns);
            return WithRest(onward + back);
        }

        int WithRest(int active) => Math.Min(1000, active + (activeTurns + active - 1) / 5);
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
        RetrieveGear();
        var place = site.Rooms.First(r => r.Id == room);
        if ((litArrival || light > 0) && reportedRooms.Add(room))
        {
            witnessed.Add(place.Cue.Id);
            Observe("DungeonRoomMapped", room, place.Cue.Text, mapped: true);
        }
        else Witness(place.Cue);
        foreach (var edge in site.Edges.Where(e => e.FromRoom(room) != null)) Witness(edge.Cue, force: litArrival);
        if (!group.Members.Any(m => m.Health.Mobile)) return;
        EncounterFurnishing(litArrival || light > 0);
        darkDiscoveries.Clear();
        ResolveRemains(litArrival || light > 0);
        // Follow-up actions on the same object share a single contact per arrival.
        Dictionary<string, bool>? contacts = null;
        string arrived = room;
        foreach (var trigger in site.Triggers.Where(t => t.Location == arrived))
        {
            if (room != arrived || group.Members.IsEmpty) break;
            bool lit = litArrival || light > 0;
            if (trigger.DarkOnly && lit) continue;
            if (!lit && trigger.Contact is { } encounter)
            {
                if (!Meets(trigger.Requires)) continue;
                if (encounter.Group is { } key)
                {
                    contacts ??= new(StringComparer.Ordinal);
                    if (!contacts.TryGetValue(key, out bool met))
                        contacts[key] = met = encounter.Meets(false, ref contactDice);
                    if (!met) continue;
                }
                else if (!encounter.Meets(false, ref contactDice)) continue;

                darkDiscoveries.Add(trigger.Id);
                Witness(trigger.Cue);
                // Feeling a cup on a shelf does not grant sight for identifying it.
                if (trigger.Activation == "entry" && !trigger.RequiresLight && CanTrigger(trigger))
                    Trigger(trigger);
                continue;
            }
            bool contact = trigger.Activation == "entry" && MakesContact(trigger, lit);
            if (!lit && trigger.DarkContactInSix > 0 && !contact) continue;
            if ((!trigger.RequiresLight || lit) && Meets(trigger.Requires))
                Witness(trigger.Cue, force: litArrival);
            if (contact) Trigger(trigger, litArrival);
        }
        foreach (var pickup in site.Pickups.Where(p => Available(p.Id, room) && (light > 0 || litArrival)))
            See(pickup);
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
        if (light > 0) return;
        lightSource = ExpeditionLight.LightLantern(ref group, ref trip, tick, walking ?? room);
        if (lightSource != null)
        {
            light = LightReserve.FlaskTurns;
            return;
        }
        light = SpellPreparation.Illuminate(town, ref group, tick, walking ?? room, ref trip, ref dice);
        if (light > 0)
        {
            lightSource = SpellPreparation.Light;
            return;
        }
        if (group.FindSupply("torch") is not { } torch)
        {
            if (SpellPreparation.TryCast(town, group, "Faerie Fire", tick, new("Darkness", 2),
                false, ref trip, ref dice) is not { } caster) return;
            light = 1;
            lightSource = "Faerie Fire";
            Observe("DungeonReport", "faerie-light", "{actor} cast Faerie Fire for a turn of light.", caster);
            return;
        }
        lightSource = torch;
        group = ExpeditionTravel.UseSupply(group, torch, tick, room, "LitTorch");
        trip = trip with { UsedSupplies = trip.UsedSupplies.Add(torch) };
        light = LightReserve.TorchTurns;
    }

    private void EndTurn(string action, string location, string? profile, int pace = 0)
    {
        string? source = light > 0 ? lightSource : null;
        if (light > 0) light--;
        if (action != "rest") activeTurns++;
        turns.Add(new DungeonTurn(turns.Count + 1, action, location, light, source, pace, true)
            { PassageFeet = walking == location ? walkingFeet : null,
                CrossingOrder = action is "move" or "backtrack" && walking == location &&
                    site.Edges.Any(e => e.Id == walking && e.Access == "empty-pack")
                    ? MovingGroup.Members.Where(m => m.Health.Mobile).Select(m => m.Id).ToImmutableArray() : default });
        LandDiscs();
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
        if (encounter.NeedsApproach && approach == null || encounter.Once && delveWandering.Contains(encounter.Id))
        {
            if (encounter.Fallback != null)
            {
                var sign = entries.First(w => w.Id == encounter.Fallback);
                if (sign.Contact == null || sign.Contact.Meets(light > 0, ref contactDice))
                    Witness(sign.Cue, repeat: true);
            }
            return;
        }
        if (encounter.Contact != null && !encounter.Contact.Meets(light > 0, ref contactDice)) return;
        if (encounter.Once) delveWandering.Add(encounter.Id);
        Witness(encounter.Cue, repeat: !encounter.Once);
        if (encounter.Stage == null || resolvingWander) return;
        resolvingWander = true;
        wanderApproach = approach?.Id;
        ResolveStages(encounter.Contact?.Opening(encounter.Stage, light > 0, ref contactDice) ?? encounter.Stage);
        wanderApproach = null;
        resolvingWander = false;
    }

    private DungeonEdge? WanderApproach()
    {
        if (walking != null) return site.Edges.First(e => e.Id == walking);
        return site.Edges.Where(e => e.FromRoom(e.From) == room && OpenFrom(e, e.From) ||
            e.FromRoom(e.To) == room && OpenFrom(e, e.To)).MinBy(e => e.Id, StringComparer.Ordinal);
    }

}
