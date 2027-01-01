using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Simulation;
using Tavern.Core.Town;
using Tavern.Core.World;

namespace Tavern.Core.Expeditions;

// Changes belong to the site even when the last witness dies. Each trip stores
// its own additions, independently of what the library eventually receives.
public sealed record MegadungeonJourney(string Region)
{
    public ImmutableArray<string> Trail { get; init; } = [];
    public ImmutableArray<string> Flags { get; init; } = [];
    public ImmutableArray<string> Claimed { get; init; } = [];
    public bool Returning { get; init; }
    public int Exposure { get; init; }
    public int LanternWatches { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ChargedLantern { get; init; }
}

internal sealed partial class MegadungeonWatch
{
    private readonly TownState town;
    private readonly MegadungeonEntrance entrance;
    private readonly DungeonSite site;
    private readonly int tick;
    private readonly HashSet<string> flags;
    private readonly HashSet<string> claimed;
    private TravelGroup group;
    private Expedition trip;
    private Dice dice;
    private MegadungeonJourney journey;
    private string? flame;
    private bool illuminated;
    private bool lit => illuminated && ExpeditionLight.Retained(group, flame);

    private MegadungeonWatch(TownState town, MegadungeonEntrance entrance, TravelGroup group, int tick,
        Expedition trip, Dice dice)
    {
        this.town = town;
        this.entrance = entrance;
        this.group = group;
        this.tick = tick;
        this.trip = trip;
        this.dice = dice;
        site = town.Beneath!;
        journey = trip.Beneath!;
        var visits = town.Expeditions.Select(e => e.Beneath).OfType<MegadungeonJourney>();
        flags = visits.SelectMany(v => v.Flags).ToHashSet();
        claimed = visits.SelectMany(v => v.Claimed).ToHashSet();
    }

    public static TravelGroup Resolve(TownState town, MegadungeonEntrance entrance, TravelGroup group, int tick,
        ref Expedition trip, ref Dice dice)
    {
        var watch = new MegadungeonWatch(town, entrance, group, tick, trip, dice);
        watch.Run();
        if (watch.group.Activity != Activity.Delve || !watch.HasCharge)
            watch.journey = watch.journey with { ChargedLantern = null };
        trip = watch.trip with { Beneath = watch.journey };
        dice = watch.dice;
        return watch.group;
    }

    private DungeonRoom Here => site.Rooms.Single(r => r.Id == journey.Region);
    private string Draw(string context, IEnumerable<WeightedAction> options) =>
        Expedition.Decide(ref trip, tick, context, null, [.. options], ref dice).Action;

    private void Note(string id, string text, string action = "DungeonReport", string? actor = null,
        int? value = null, bool mapped = false)
    {
        var location = action == "DungeonPassageMapped" ? id : journey.Region;
        var observation = new Observation(tick, action, location, actor, mapped, id, value) { DungeonText = text };
        group = group with { Log = group.Log.Add(observation) };
    }

    private void Run()
    {
        if (Here.Depth != 0 && trip.Entry.Briefing?.Goal == ExpeditionGoal.SurveySurface)
        {
            SearchSurface();
            TurnBack();
            return;
        }
        if (journey.Exposure == 4)
        {
            Camp();
            return;
        }
        if (journey.Exposure > 4)
        {
            foreach (var member in group.Members)
                Hurt(member, dice.Roll(4), "exposure", "{actor} suffered from exhaustion.");
            if (group.Activity == Activity.Stranded) return;
            journey = journey with { Returning = true, Exposure = Here.Depth == 0 ? journey.Exposure : 0 };
        }
        journey = journey with { Exposure = journey.Exposure + 1 };
        illuminated = Light();
        if (!group.Log.Any(o => o.Action == "DungeonRoomMapped")) MapRegion();
        if (journey.Returning)
        {
            Retrace();
            return;
        }

        string? target = trip.Entry.Briefing?.TargetId;
        if (target != null && target != journey.Region)
        {
            var path = MegadungeonMap.Reported(town, entrance, trip.Entry.DepartureTick).Paths()[target];
            Traverse(site.Edges.Single(e => e.Id == path[journey.Trail.Length]), true);
            if (group.Activity == Activity.Stranded || target != journey.Region) return;
        }

        if (Here.Depth > 0)
        {
            Contact(Here.Depth);
            if (group.Activity != Activity.Delve || journey.Returning) return;
            Hazard();
            if (group.Activity != Activity.Delve || journey.Returning) return;
        }

        // A watch of searching draws from this region's incident pool and
        // landmarks, then offers a way onward. Following directions skips that search.
        // The original five-face sensory tables used a half-chance of an incident.
        if (Sustained || dice.Roll(6) <= 3) Incident();
        if (group.Activity == Activity.Stranded) return;
        if (lit) Landmark();
        if (group.Activity == Activity.Stranded) return;
        if (Here.Depth > 0 && lit)
        {
            SearchSection();
            if (group.Activity != Activity.Delve || journey.Returning) return;
        }
        int limit = trip.Entry.Order == ExpeditionOrder.BringEveryoneBack ? 1 : 4;
        if (target != null || journey.Trail.Length >= limit || !lit || group.Members.Any(m => !m.Health.Mobile)
            || ReserveWatches == 0)
        {
            TurnBack();
            return;
        }

        var seen = group.Log.Where(o => o.Action == "DungeonRoomMapped").Select(o => o.Location).ToHashSet();
        var exits = site.Edges.Where(e => e.FromRoom(journey.Region) is { } next && !seen.Contains(next) &&
            (e.InwardFlag == null || flags.Contains(e.InwardFlag))).ToArray();
        if (Here.Depth > 0 && !PressOn)
        {
            int depth = Math.Max(Here.Depth, PartyLevel - (Cautious ? 1 : 0));
            exits = exits.Where(e => DepthBeyond(e) <= depth).ToArray();
        }
        if (exits.Length == 0)
        {
            TurnBack();
            return;
        }
        var reported = MegadungeonMap.Reported(town, entrance, trip.Entry.DepartureTick).Routes;
        var choice = Draw("RegionalExploration", exits.Select(e => new WeightedAction(e.Id,
            Here.Depth > 0 && DepthBeyond(e) > Here.Depth ? 8 : 2,
            reported.Any(r => r.Id == e.Id) ? [] : [new("Uncharted", 3)])));
        Traverse(exits.Single(e => e.Id == choice), false);
    }

    // Older saves have a watch count but no poured charge.
    private bool HasCharge => journey.ChargedLantern is { } id && journey.LanternWatches == 1 &&
        ExpeditionLight.Retained(group, id);
    private int ReserveWatches => (HasCharge ? 1 : 0) +
        LightReserve.Watches(group.Members.SelectMany(m => m.Supplies));

    private bool LightLantern()
    {
        if (HasCharge)
        {
            flame = journey.ChargedLantern;
            journey = journey with { LanternWatches = LightReserve.FlaskWatches, ChargedLantern = null };
            return true;
        }
        flame = ExpeditionLight.LightLantern(ref group, ref trip, tick, journey.Region);
        if (flame == null) return false;
        journey = journey with { LanternWatches = 1, ChargedLantern = flame };
        return true;
    }

    private bool Light()
    {
        if (LightLantern()) return true;
        if (group.FindSupply("torch") is not { } torch)
        {
            if (Here.Depth == 0 || SpellPreparation.TryCast(town, group, "Light", tick, new("Darkness", 2),
                false, ref trip, ref dice) is not { } caster) return false;
            Note("light-spell", "{actor} lit the way with a spell.", actor: caster);
            return true;
        }
        flame = torch;
        group = ExpeditionTravel.UseSupply(group, torch, tick, journey.Region, "LitTorch");
        trip = trip with { UsedSupplies = trip.UsedSupplies.Add(torch) };
        return true;
    }

    private void MapRegion() => Note(Here.Id, Here.Name + ". " + (lit ? Here.Cue.Text : Here.Cue.DarkText ?? Here.Cue.Text),
        "DungeonRoomMapped", mapped: true);

    private void Traverse(DungeonEdge edge, bool directed)
    {
        string next = edge.FromRoom(journey.Region)!;
        Note(edge.Id, directed ? $"We followed the reported route to {site.Rooms.Single(r => r.Id == next).Name}." :
            edge.Cue.Text, "DungeonPassageMapped", mapped: true);
        journey = journey with { Region = next, Trail = journey.Trail.Add(edge.Id) };
        MapRegion();
        if (directed && (!Sustained || trip.Entry.Briefing?.TargetId != next) && dice.Roll(6) == 1) Incident();
    }

    private void TurnBack()
    {
        journey = journey with { Returning = true };
        if (journey.Trail.IsEmpty) Leave();
        else Note(Here.Id, "We turned back toward the entrance.");
    }

    private void Retrace()
    {
        if (journey.Trail.IsEmpty) { Leave(); return; }
        var edge = site.Edges.Single(e => e.Id == journey.Trail[^1]);
        journey = journey with { Region = edge.FromRoom(journey.Region)!, Trail = journey.Trail.RemoveAt(journey.Trail.Length - 1) };
        Note(edge.Id, lit ? $"We retraced our steps to {Here.Name}." : $"We felt our way back to {Here.Name} in the dark.");
        if (dice.Roll(6) <= (lit ? 1 : 2)) Incident();
        if (journey.Trail.IsEmpty && group.Activity != Activity.Stranded) Leave();
    }

    private void Leave() => group = group.Observe(tick, "ReturnedToEntrance", entrance.DestinationId) with
        { Activity = Activity.HomewardRoad, WatchesLeft = entrance.HomewardWatches, SurfaceExit = entrance.DestinationId };

    private DungeonWandering Incidents => site.Wandering.Single(w => w.Id == Here.Wandering);
    private bool Sustained => Incidents.Results.Length >= 20 || Incidents.Results.Any(r => r.Stage != null);

    private void Incident()
    {
        var pool = Incidents;
        string id = Draw(pool.Id, pool.Results.Select(r => new WeightedAction(r.Id, r.Weight, [])));
        var incident = pool.Results.Single(r => r.Id == id);
        var cue = incident.Cue;
        Note(cue.Id, lit ? cue.Text : cue.DarkText ?? "We heard movement in the dark.", "DungeonCue");
        if (lit && incident.Stage != null) ResolveStage(incident.Stage);
    }

    private void Landmark()
    {
        var pool = site.Triggers.Where(t => t.Location == journey.Region && Available(t.Requires) &&
            (t.Repeatable || !group.Log.Any(o => o.Subject == t.Cue.Id))).ToArray();
        if (pool.Length == 0) return;
        var id = Draw("RegionalLandmark", pool.Select(t => new WeightedAction(t.Id, t.Weight, Preference(t.Purpose))));
        var trigger = pool.Single(t => t.Id == id);
        Note(trigger.Cue.Id, trigger.Cue.Text, "DungeonCue");
        ResolveStage(trigger.Stage);
    }

    private void Hurt(Traveller target, int damage, string id, string text, bool direct = false)
    {
        var health = DungeonDelve.TakeDamage(target.Health, damage, direct);
        if (health.Wounds == -4 && town.Applicant(target.Id)!.AuthoredPersona) health = health with { Retired = true };
        Note(id, text, actor: target.Id, value: damage);
        if (health.Wounds <= -4 && !health.Retired)
        {
            group = group.ObserveDeath(tick, journey.Region, target);
            trip = trip with { UsedSupplies = trip.UsedSupplies.AddRange(target.Supplies) };
        }
        else group = group with { Members = group.Members.Replace(target, target with { Health = health }) };
        if (!group.Members.Any(m => m.Health.Mobile)) group = group with { Activity = Activity.Stranded };
    }

    private void Camp()
    {
        if (dice.Roll(6) == 1)
        {
            Note(Here.Id, "Our rest was interrupted.");
            Incident();
            journey = journey with { Exposure = 5 };
            return;
        }
        Note(Here.Id, "We camped for a watch.");
        journey = journey with { Exposure = 0 };
        foreach (var member in group.Members)
        {
            var person = town.Applicant(member.Id)!;
            int die = ClassTable.For(person.Class).StaminaDie;
            if (die == 0) continue;
            var h = member.Health;
            int restored = dice.Roll(die) + AbilityScores.Modifier(Math.Max(3, person.Abilities.Toughness - h.ToughnessLost));
            var rested = h with { Stamina = Math.Min(h.MaxStamina, h.Stamina + Math.Max(1, restored)) };
            group = group with { Members = group.Members.Replace(member, member with { Health = rested }) };
        }
    }

    public static TravelGroup Feed(TownState town, TravelGroup group, int tick, ref Expedition trip, ref Dice dice)
    {
        static int Priority(Traveller m) => m.Health.NeedsTreatment ? 0 :
            m.Health.Stamina < m.Health.MaxStamina ? 1 : 2;
        var order = group.Members.GroupBy(m => (Rank: Priority(m), Wounds: m.Health.NeedsTreatment ? m.Health.Wounds : 0))
            .OrderBy(g => g.Key.Rank).ThenBy(g => g.Key.Wounds);
        string where = group.Activity == Activity.Delve ? trip.Beneath?.Region ?? "rf-01" : trip.Entry.Destination;
        foreach (var tie in order)
        {
            var people = tie.Select(m => m.Id).ToList();
            while (people.Count != 0)
            {
                string? ration = group.FindSupply("rations");
                int index = ration != null && people.Count > 1 ? dice.Roll(people.Count) - 1 : 0;
                var member = group.Members.Single(m => m.Id == people[index]);
                people.RemoveAt(index);
                bool loss = false;
                if (ration != null)
                {
                    var carrier = group.Members.First(m => m.Supplies.Contains(ration));
                    group = group with { Members = group.Members.Replace(carrier,
                        carrier with { Supplies = carrier.Supplies.Remove(ration) }) };
                    trip = trip with { UsedSupplies = trip.UsedSupplies.Add(ration) };
                }
                else if (dice.Roll(20) < town.Progress(member.Id).Person.SavingThrows.Poison)
                {
                    loss = true;
                    var h = member.Health with { ToughnessLost = member.Health.ToughnessLost + 1 };
                    group = group with { Members = group.Members.Replace(member, member with { Health = h }) };
                }
                var text = ration != null ? "{actor} ate a ration." : loss ?
                    "{actor} went hungry and lost a point of Toughness." : "{actor} went hungry.";
                group = group with { Log = group.Log.Add(new Observation(tick, "DungeonReport", where,
                    member.Id, Subject: "night-meal") { DungeonText = text }) };
            }
        }
        return group;
    }
}
