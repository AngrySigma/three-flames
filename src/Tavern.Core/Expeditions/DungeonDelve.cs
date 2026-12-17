using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Simulation;
using Tavern.Core.Town;

namespace Tavern.Core.Expeditions;

public sealed record DungeonObject(string Id, string? Room, bool Exposed, int? Claim);
public sealed record DungeonWorld(ImmutableArray<string> Flags, ImmutableArray<DungeonObject> Objects,
    ImmutableArray<string> SpentWandering);
public sealed record DungeonTurn(int Number, string Action, string Location, int LightRemaining,
    string? LightSource, int Pace, bool EncounterCheck);
public sealed record DungeonDelveRecord(int Tick, DungeonWorld World, ImmutableArray<DungeonTurn> Turns, string EndRoom);

internal sealed partial class DungeonDelve
{
    private readonly DungeonSite site;
    private readonly TownState town;
    private readonly int tick;
    private readonly TryRecoverItem tryRecover;
    private readonly Dictionary<string, DungeonObject> objects;
    private readonly HashSet<string> flags;
    private readonly HashSet<string> spentWandering;
    private readonly HashSet<string> mapped;
    private readonly HashSet<string> traversed = new(StringComparer.Ordinal);
    private readonly HashSet<string> traversedDirections = new(StringComparer.Ordinal);
    private readonly HashSet<string> witnessed = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> attempts = new(StringComparer.Ordinal);
    private readonly ImmutableArray<DungeonTurn>.Builder turns = ImmutableArray.CreateBuilder<DungeonTurn>();
    private Expedition trip;
    private TravelGroup group;
    private Dice dice;
    private string room;
    private int light;
    private int activeTurns;
    private string? lightSource;
    private bool goingHome;
    private int priorLightBand;

    private DungeonDelve(DungeonSite site, TravelGroup group, TownState town, int tick, TryRecoverItem tryRecover,
        Expedition trip, Dice dice)
    {
        this.site = site;
        this.group = group;
        this.town = town;
        this.tick = tick;
        this.tryRecover = tryRecover;
        this.trip = trip;
        this.dice = dice;
        room = site.Approach.To;
        var previousWorld = town.Expeditions.Where(e => e.Entry.Destination == site.Id)
            .Select(e => e.DungeonDelve).OfType<DungeonDelveRecord>().OrderBy(e => e.Tick).LastOrDefault()?.World;
        objects = (previousWorld?.Objects ?? site.Pickups.Select(p => new DungeonObject(p.Id, p.Room, !p.Hidden, null))
            .ToImmutableArray()).ToDictionary(p => p.Id, StringComparer.Ordinal);
        flags = new(previousWorld?.Flags ?? [], StringComparer.Ordinal);
        spentWandering = new(previousWorld?.SpentWandering ?? [], StringComparer.Ordinal);
        var published = town.Expeditions.Where(e => e.Entry.Destination == site.Id).Select(town.ReportedEntry)
            .SelectMany(e => e.Reports).SelectMany(r => r.Log);
        mapped = published.Where(o => o.Action == "DungeonPassageMapped").Select(o => o.Subject!)
            .ToHashSet(StringComparer.Ordinal);
        lightSource = group.FindSupply("lantern");
        if (lightSource != null)
            light = 24;
    }

    internal static TravelGroup Resolve(DungeonSite site, TravelGroup group, TownState town, int tick,
        TryRecoverItem tryRecover, ref Expedition trip, ref Dice dice)
    {
        var delve = new DungeonDelve(site, group, town, tick, tryRecover, trip, dice);
        var returned = delve.Run();
        trip = delve.trip;
        dice = delve.dice;
        return returned;
    }

    private ExpeditionBriefing? Briefing => trip.Entry.Briefing;
    private int Pace => QuarryDelve.CarryPace(group, town, out _, includeCoinPurses: true);
    private int LightRemaining => light + 6 * group.Members.Sum(m =>
        m.Supplies.Count(s => PlaytestEconomy.SupplyKind(s) == "torch"));

    private TravelGroup Run()
    {
        EnsureLight();
        group = group.Observe(tick, "Entered", room);
        Arrive();
        while (Pace > 0 && turns.Count < 150)
        {
            if (goingHome)
            {
                if (room == site.Approach.To) break;
                if (FindRoute(site.Approach.To) is { } home) Move(home);
                else break;
                continue;
            }

            var choices = Choices();
            if (choices.IsEmpty) break;
            string selected = Decide("DungeonRoute", choices);
            if (selected == "home") goingHome = true;
            else if (selected.StartsWith("take:", StringComparison.Ordinal)) Take(selected[5..], spendTurn: true);
            else if (selected.StartsWith("action:", StringComparison.Ordinal))
                Trigger(site.Triggers.First(t => t.Id == selected[7..]));
            else Move(site.Edges.First(e => e.Id == selected));
        }

        if (room != site.Approach.To && Pace > 0)
        {
            goingHome = true;
            while (turns.Count < 240 && room != site.Approach.To && FindRoute(site.Approach.To) is { } home)
                Move(home);
        }
        var world = new DungeonWorld(site.Flags.Where(flags.Contains).ToImmutableArray(),
            site.Pickups.Select(p => objects[p.Id]).ToImmutableArray(),
            site.Wandering.SelectMany(w => w.Results).Where(w => spentWandering.Contains(w.Id)).Select(w => w.Id).ToImmutableArray());
        trip = trip with { DungeonDelve = new(tick, world, turns.ToImmutable(), room) };
        if (room != site.Approach.To || Pace == 0)
            return group with { Activity = Activity.Stranded, SurfaceExit = site.Approach.To };
        return group.Observe(tick, "ReturnedToEntrance", room, value: turns.Count) with
            { Activity = Activity.HomewardRoad, WatchesLeft = site.Approach.HomewardWatches, SurfaceExit = room };
    }

    private ImmutableArray<WeightedAction> Choices()
    {
        var choices = ImmutableArray.CreateBuilder<WeightedAction>();
        bool carrying = group.Members.Any(m => m.Loot.Any(i => i.Kind is LootKind.Coins or LootKind.Valuable));
        bool gold = Briefing?.Goal == ExpeditionGoal.GetTheGold;
        bool maximum = Briefing?.Variation == GoalVariation.MaximumHaul;
        bool safe = trip.Entry.Order == ExpeditionOrder.BringEveryoneBack || Briefing?.Variation == GoalVariation.ReturnSafely;
        bool escaping = group.Members.Any(m => !m.Health.Mobile);
        var objective = site.Objectives.FirstOrDefault(o => o.Id == Briefing?.TargetId);
        var target = objective == null ? null : FindRoute(objective.Room);
        var options = site.Triggers.Where(t => t.Location == room && t.Activation == "optional" && CanTrigger(t)).ToArray();
        var pickups = site.Pickups.Where(p => Available(p.Id, room)).ToArray();

        int homeTime = ReturnTurns(Pace);
        int loadedTime = ReturnTurns(Math.Min(Pace, 60));
        int casualtyTime = ReturnTurns(Math.Min(Pace, 30));
        int margin = LightRemaining - homeTime;
        int band = margin <= 0 ? 3 : LightRemaining - 1 < loadedTime ? 2 : LightRemaining - 1 < casualtyTime ? 1 : 0;
        bool crossedBand = band > priorLightBand;
        priorLightBand = band;
        if (crossedBand && band == 3 && room != site.Approach.To)
        {
            choices.Add(new("home", 4, [new("LightForCurrentReturn", 20)]));
        }

        bool wantHaul = carrying && !maximum && (gold || !safe);
        if (!wantHaul && !escaping)
        {
            foreach (var item in pickups.Where(_ => light > 0))
            {
                var instruction = Briefing?.IndividualInstructions.FirstOrDefault(i => i.SubjectId == item.Id);
                if (instruction?.Choice == BriefingInstructionChoice.LeaveInPlace) continue;
                choices.Add(new("take:" + item.Id, 5, gold ? [new("GetTheGold", 8)] : []));
            }
            foreach (var option in options)
                choices.Add(new("action:" + option.Id, option.Weight, Preference(option.Purpose)));
            foreach (var edge in site.Edges)
            {
                if (edge.FromRoom(room) is not { } next || !CanApproach(edge) ||
                    (!mapped.Contains(edge.Id) && !traversed.Contains(edge.Id) && !witnessed.Contains(edge.Cue.Id)) ||
                    (traversedDirections.Contains(Direction(edge)) && edge != target))
                    continue;
                if (traversed.Contains(edge.Id) && edge != target) continue;
                if (edge.OneWay && next != site.Approach.To && FindRoute(site.Approach.To, next, includePerceived: true) == null)
                    continue;
                int weight = 3;
                if (edge == target) weight += 20;
                if (pickups.Length > 0 && gold) continue;
                choices.Add(new(edge.Id, weight, []));
            }
        }
        if (choices.Count == 0 || !choices.Any(c => c.Id == "home") && (room != site.Approach.To || carrying))
        {
            var contributions = ImmutableArray.CreateBuilder<ActionContribution>();
            if (wantHaul) contributions.Add(new("CarryingTreasure", 12));
            if (escaping) contributions.Add(new("Casualty", 24));
            if (safe) contributions.Add(new("SafeReturn", 2));
            if (crossedBand && band is 1 or 2) contributions.Add(new("ProjectedLightMargin", 4 * band));
            choices.Add(new("home", choices.Count == 0 ? 1 : 2, contributions.ToImmutable()));
        }
        return choices.ToImmutable();
    }

    private ImmutableArray<ActionContribution> Preference(string? purpose)
    {
        var contributions = ImmutableArray.CreateBuilder<ActionContribution>();
        if (purpose == "treasure" && Briefing?.Goal == ExpeditionGoal.GetTheGold) contributions.Add(new("GetTheGold", 8));
        if (purpose == "rescue" && trip.SearchTarget != null) contributions.Add(new("SearchExpedition", 16));
        if (purpose == "safe" && Briefing?.Caution == ExpeditionCaution.Cautious) contributions.Add(new("KeeperCaution", 3));
        if (purpose == "risk" && Briefing?.Caution == ExpeditionCaution.Cautious) contributions.Add(new("KeeperCaution", -1));
        if (purpose == "risk" && Briefing?.Caution == ExpeditionCaution.Bold) contributions.Add(new("KeeperBoldness", 3));
        return contributions.ToImmutable();
    }

    private string Decide(string context, ImmutableArray<WeightedAction> choices) =>
        Expedition.Decide(ref trip, tick, context, group.Members.FirstOrDefault(m => m.Health.Mobile)?.Id,
            choices, ref dice).Action;

    private string Direction(DungeonEdge edge) => edge.Id + ":" + room;

    private bool CanApproach(DungeonEdge edge) => edge.Access switch
    {
        "no-casualty" => group.Members.All(m => m.Health.Mobile),
        "small-load" => group.Members.All(m => m.Health.Mobile && m.Loot.IsEmpty) && Pace >= 60,
        "empty-pack" => group.Members.All(m => m.Health.Mobile && m.Loot.IsEmpty),
        _ => true
    };

    private bool Passable(DungeonEdge edge, string from) => CanApproach(edge) &&
        (edge.From != from || edge.InwardFlag == null || flags.Contains(edge.InwardFlag));

    private DungeonEdge? FindRoute(string goal, string? start = null, bool includePerceived = false) =>
        Route(goal, start ?? room, Math.Max(30, Pace), includePerceived).First;

    private int ReturnTurns(int pace) => pace == 0 ? 1000 : Route(site.Approach.To, room, pace).Turns;

    private (DungeonEdge? First, int Turns) Route(string goal, string start, int pace, bool includePerceived = false)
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
                if (!(mapped.Contains(edge.Id) || traversed.Contains(edge.Id) || (includePerceived && witnessed.Contains(edge.Cue.Id))) ||
                    edge.FromRoom(at.Room) is not { } next || !Passable(edge, at.Room)) continue;
                int speed = mapped.Contains(edge.Id) ? pace * 2 : pace;
                int distance = cost.Turns + (edge.Feet + speed - 1) / speed;
                if (distances.TryGetValue(next, out int known) && known <= distance) continue;
                distances[next] = distance;
                queue.Enqueue((next, at.First ?? edge), (distance, order++));
            }
        }
        return (null, 1000);
    }

    private void Move(DungeonEdge edge)
    {
        string from = room;
        string? next = edge.FromRoom(from);
        if (next == null) return;
        traversedDirections.Add(Direction(edge));
        foreach (var trigger in site.Triggers.Where(t => t.Location == edge.Id && t.Activation == "approach" && CanTrigger(t)))
            Trigger(trigger);
        if (!Passable(edge, from) || Pace == 0 || room != from) return;

        int left = edge.Feet;
        bool lit = true;
        while (left > 0 && Pace > 0)
        {
            BeforeTurn();
            int pace = Pace;
            if (pace == 0) break;
            int speed = light == 0 ? pace / 2 : mapped.Contains(edge.Id) ? 2 * pace : pace;
            lit &= light > 0;
            left -= speed;
            EndTurn("move", edge.Id, WalkingProfile(from, next), pace);
        }
        if (left > 0) return;
        room = next;
        traversed.Add(edge.Id);
        if (lit && mapped.Add(edge.Id))
            Observe("DungeonPassageMapped", edge.Id, edge.Cue.Text, mapped: true);
        Arrive();
    }

    private void Arrive()
    {
        var place = site.Rooms.First(r => r.Id == room);
        if (light > 0) Witness(place.Cue, "DungeonRoomMapped", room, mapped: true);
        else Witness(place.Cue);
        foreach (var edge in site.Edges.Where(e => e.FromRoom(room) != null)) Witness(edge.Cue);
        foreach (var trigger in site.Triggers.Where(t => t.Location == room))
        {
            if (!trigger.RequiresLight || light > 0) Witness(trigger.Cue);
            if (trigger.Activation == "entry" && CanTrigger(trigger)) Trigger(trigger);
        }
        foreach (var pickup in site.Pickups.Where(p => Available(p.Id, room) && light > 0))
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
        EndTurn("rest", room, site.Rooms.First(r => r.Id == room).Wandering);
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

    private void EndTurn(string action, string location, string? profile, int pace = 0, bool check = true)
    {
        string? source = light > 0 ? lightSource : null;
        if (light > 0) light--;
        if (action != "rest") activeTurns++;
        turns.Add(new(turns.Count + 1, action, location, light, source, pace, check));
        if (check) Wander(profile);
    }

    private void Wander(string? profile)
    {
        if (profile == null || dice.Roll(6) != 1) return;
        var entries = site.Wandering.First(w => w.Id == profile).Results;
        string result = Decide("DungeonWandering:" + profile,
            entries.Select(w => new WeightedAction(w.Id, w.Weight, [])).ToImmutableArray());
        var encounter = entries.First(w => w.Id == result);
        if (encounter.Once && !spentWandering.Add(encounter.Id)) return;
        Witness(encounter.Cue, repeat: !encounter.Once);
        if (encounter.Stage == null || resolvingWander) return;
        resolvingWander = true;
        ResolveStages(encounter.Stage);
        resolvingWander = false;
    }

    private bool Available(string id, string at)
    {
        var item = objects[id];
        return item.Room == at && item.Exposed && !item.Claim.HasValue;
    }

    private bool Meets(DungeonRequirement? requirement) => requirement == null ||
        requirement.Set.All(flags.Contains) && requirement.Clear.All(f => !flags.Contains(f)) &&
        (requirement.Item == null || group.Members.Any(m => m.Health.Mobile &&
            (m.Supplies.Any(s => s == requirement.Item || PlaytestEconomy.SupplyKind(s) == requirement.Item) ||
                m.Loot.Any(i => i.Id == requirement.Item))));

    private bool CanTrigger(DungeonTrigger trigger) =>
        (!trigger.RequiresLight || light > 0) && Meets(trigger.Requires) &&
        attempts.GetValueOrDefault(trigger.Id) < (trigger.Repeatable ? 3 : 1) &&
        site.Stages.First(s => s.Id == trigger.Stage).Options.Any(o => Meets(o.Requires));

    private void Trigger(DungeonTrigger trigger)
    {
        attempts[trigger.Id] = attempts.GetValueOrDefault(trigger.Id) + 1;
        Witness(trigger.Cue);
        ResolveStages(trigger.Stage);
    }

    private bool resolvingWander;
    private void ResolveStages(string? id)
    {
        bool deferredRest = false;
        while (id != null && Pace > 0)
        {
            var stage = site.Stages.First(s => s.Id == id);
            var options = stage.Options.Where(o => Meets(o.Requires)).ToArray();
            if (options.Length == 0) return;
            var choices = options.Select(o => new WeightedAction(o.Id, o.Weight, Preference(o.Purpose))).ToImmutableArray();
            if (!choices.Any(o => o.AdjustedWeight > 0)) return;
            string selected = Decide("DungeonStage:" + id, choices);
            var option = options.First(o => o.Id == selected);
            bool alreadyWandering = resolvingWander;
            for (int i = 0; i < option.Turns; i++)
            {
                BeforeTurn(deferredRest || option.Emergency);
                // A wandering consequence can consume turns without triggering itself again in the same scene.
                EndTurn(option.Id, room, alreadyWandering ? null : site.Rooms.First(r => r.Id == room).Wandering);
            }
            var outcome = option.Check == null || ResolveCheck(option.Check) ? option.Result : option.Failure!;
            foreach (var effect in outcome.Effects) Apply(effect);
            deferredRest |= option.Emergency;
            id = outcome.Next;
        }
    }

    private bool ResolveCheck(DungeonCheck check)
    {
        bool passed = false;
        foreach (var member in group.Members.Where(m => m.Health.Mobile))
        {
            var adventurer = town.Progress(member.Id).Person;
            if (check.Kind is "device" or "magic")
            {
                var saves = adventurer.SavingThrows;
                passed |= dice.Roll(20) >= (check.Kind == "device" ? saves.Device : saves.Magic);
                break;
            }
            int chance = check.Kind == "search"
                ? 1 + adventurer.SkillIncreases.GetValueOrDefault(SpecialistSkill.Search) : check.Chance;
            int roll = dice.Roll(6);
            passed |= roll <= Math.Min(5, chance) || (chance >= 6 && dice.Roll(6) < 6);
            if (check.Kind != "search") break;
        }
        return passed;
    }

    private void Apply(DungeonEffect effect)
    {
        switch (effect.Kind)
        {
            case "set-flag": flags.Add(effect.Id); break;
            case "clear-flag": flags.Remove(effect.Id); break;
            case "expose":
                objects[effect.Id] = objects[effect.Id] with { Exposed = true };
                if (Available(effect.Id, room)) See(site.Pickups.First(p => p.Id == effect.Id));
                break;
            case "take": Take(effect.Id, spendTurn: false); break;
            case "restore":
                if (group.Members.FirstOrDefault(m => m.Loot.Any(i => i.Id == effect.Id)) is { } bearer)
                {
                    group = group with { Members = group.Members.Replace(bearer,
                        bearer with { Loot = bearer.Loot.RemoveAll(i => i.Id == effect.Id) }) };
                    objects[effect.Id] = objects[effect.Id] with { Room = room, Claim = null };
                }
                break;
            case "remove":
                if (Available(effect.Id, room)) objects[effect.Id] = objects[effect.Id] with { Room = null };
                break;
            case "move-item":
                if (Available(effect.Id, room)) objects[effect.Id] = objects[effect.Id] with { Room = effect.Value };
                break;
            case "witness":
                var cue = site.Rooms.Select(r => r.Cue).Concat(site.Edges.Select(e => e.Cue))
                    .Concat(site.Triggers.Select(t => t.Cue)).First(c => c.Id == effect.Id);
                Witness(cue, force: true);
                break;
            case "report": Observe("DungeonReport", effect.Id, effect.Value!); break;
        }
    }

    private void Take(string id, bool spendTurn)
    {
        if (!Available(id, room)) return;
        if (spendTurn) BeforeTurn();
        if (group.Members.FirstOrDefault(m => m.Health.Mobile) is not { } bearer || !tryRecover(id)) return;
        var item = site.Pickups.First(p => p.Id == id);
        var kind = item.Kind switch { "coins" => LootKind.Coins, "valuable" => LootKind.Valuable, _ => LootKind.Equipment };
        var recovered = new RecoveredLoot(id, kind, item.Silver);
        group = group with { Members = group.Members.Replace(bearer, bearer with { Loot = bearer.Loot.Add(recovered) }) };
        objects[id] = objects[id] with { Room = null, Claim = trip.Entry.DepartureTick };
        Observe("DungeonPickupTaken", id, "{actor} took " + item.Name + ".", bearer.Id, value: item.Silver);
        if (spendTurn) EndTurn("take", room, site.Rooms.First(r => r.Id == room).Wandering);
    }

    private void See(DungeonPickup pickup) =>
        ObserveOnce("DungeonPickupSeen", pickup.Id, "We found " + pickup.Name + ".", value: pickup.Silver);

    private void Witness(DungeonCue cue, string action = "DungeonCue", string? subject = null, bool mapped = false,
        bool force = false, bool repeat = false)
    {
        string? report = force || light > 0 ? cue.Text : cue.DarkText;
        if (report != null && (witnessed.Add(cue.Id) || repeat))
            Observe(action, subject ?? cue.Id, report, mapped: mapped);
    }

    private void ObserveOnce(string action, string subject, string report, int? value = null)
    {
        if (witnessed.Add(subject)) Observe(action, subject, report, value: value);
    }

    private void Observe(string action, string subject, string report, string? actor = null, bool mapped = false, int? value = null) =>
        group = group with { Log = group.Log.Add(new(tick, action, room, actor, mapped, subject, value) { DungeonText = report }) };
}
