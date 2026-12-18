using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Simulation;
using Tavern.Core.Town;

namespace Tavern.Core.Expeditions;

public sealed record DungeonObject(string Id, string? Room, bool Exposed, int? Claim)
{
    public bool Bound { get; init; }
}
public sealed record DungeonWorld(ImmutableArray<string> Flags, ImmutableArray<DungeonObject> Objects,
    ImmutableArray<string> SpentWandering)
{
    public ImmutableArray<string> ClearedSkeletons { get; init; } = [];
    public ImmutableArray<string> BrokenReliefs { get; init; } = [];
}
public sealed record DungeonTurn(int Number, string Action, string Location, int LightRemaining,
    string? LightSource, int Pace, bool EncounterCheck)
{
    public int? PassageFeet { get; init; }
}
public sealed record DungeonDelveRecord(int Tick, DungeonWorld World, ImmutableArray<DungeonTurn> Turns, string EndRoom)
{
    public int NoiseChecks { get; init; }
    public ImmutableArray<DungeonNoiseCheck> NoiseTrace { get; init; } = [];
    public ImmutableArray<DungeonFight> Fights { get; init; } = [];
    public ImmutableArray<DungeonEmbrace> Embraces { get; init; } = [];
    public ImmutableArray<DungeonBranchDelve> Branches { get; init; } = [];
}

internal sealed partial class DungeonDelve
{
    private readonly DungeonSite site;
    private readonly TownState town;
    private readonly int tick;
    private readonly TryRecoverItem tryRecover;
    private readonly ReleaseDungeonCaptive releaseCaptive;
    private readonly Dictionary<string, DungeonObject> objects;
    private readonly HashSet<string> flags;
    private readonly HashSet<string> priorCues;
    private readonly HashSet<string> delveWandering = new(StringComparer.Ordinal);
    private readonly HashSet<string> localClaims = new(StringComparer.Ordinal);
    private HashSet<string> blocked = new(StringComparer.Ordinal);
    private HashSet<string> mapped;
    private HashSet<string> traversed = new(StringComparer.Ordinal);
    private readonly HashSet<string> traversedDirections = new(StringComparer.Ordinal);
    private HashSet<string> witnessed = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> attempts = new(StringComparer.Ordinal);
    private HashSet<string> reportedRooms = new(StringComparer.Ordinal);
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
    private string? walking;
    private DungeonEdge? approaching;
    private int walkingFeet;
    private string? walkingProfile;
    private bool walkingInterrupted;

    private DungeonDelve(DungeonSite site, TravelGroup group, TownState town, int tick, TryRecoverItem tryRecover,
        ReleaseDungeonCaptive releaseCaptive, Expedition trip, Dice dice)
    {
        this.site = site;
        this.group = group;
        this.town = town;
        this.tick = tick;
        this.tryRecover = tryRecover;
        this.releaseCaptive = releaseCaptive;
        this.trip = trip;
        this.dice = dice;
        room = site.Approach.To;
        var previousWorld = town.Expeditions.Where(e => e.Entry.Destination == site.Id)
            .Select(e => e.DungeonDelve).OfType<DungeonDelveRecord>().OrderBy(e => e.Tick).LastOrDefault()?.World;
        objects = (previousWorld?.Objects ?? site.Pickups.Select(p => new DungeonObject(p.Id, p.Room, !p.Hidden, null) { Bound = p.InitiallyBound })
            .ToImmutableArray()).ToDictionary(p => p.Id, StringComparer.Ordinal);
        flags = new(previousWorld?.Flags ?? [], StringComparer.Ordinal);
        clearedSkeletons = new(previousWorld?.ClearedSkeletons ?? [], StringComparer.Ordinal);
        brokenReliefs = new(previousWorld?.BrokenReliefs ?? [], StringComparer.Ordinal);
        var published = town.Expeditions.Where(e => e.Entry.Destination == site.Id).Select(town.ReportedEntry)
            .SelectMany(e => e.Reports).SelectMany(r => r.Log);
        priorCues = published.Where(o => o.Action == "DungeonCue").Select(o => o.Subject!)
            .ToHashSet(StringComparer.Ordinal);
        mapped = published.Where(o => o.Action == "DungeonPassageMapped").Select(o => o.Subject!)
            .ToHashSet(StringComparer.Ordinal);
        lightSource = group.FindSupply("lantern");
        if (lightSource != null)
            light = 24;
    }

    internal static TravelGroup? Resolve(DungeonSite site, TravelGroup group, TownState town, int tick,
        TryRecoverItem tryRecover, ReleaseDungeonCaptive releaseCaptive, ref Expedition trip, ref Dice dice)
    {
        var delve = new DungeonDelve(site, group, town, tick, tryRecover, releaseCaptive, trip, dice);
        var returned = delve.Run();
        trip = delve.trip;
        dice = delve.dice;
        return returned;
    }

    private ExpeditionBriefing? Briefing => trip.Entry.Briefing;
    private TravelGroup MovingGroup => released is { } guest
        ? group with { Members = group.Members.Add(guest.Captivity.Group.Members[0]) } : group;
    private int Pace => PaceOf(MovingGroup);
    private int PaceOf(TravelGroup travellers) =>
        QuarryDelve.CarryPace(travellers, town, out _, includeCoinPurses: true, carryDungeonLoot: true);
    private int LightRemaining => light + 6 * group.Members.Sum(m =>
        m.Supplies.Count(s => PlaytestEconomy.SupplyKind(s) == "torch"));

    private TravelGroup? Run()
    {
        EnsureLight();
        group = group.Observe(tick, "Entered", room);
        Arrive();
        while (Pace > 0 && turns.Count < 150)
        {
            if (goingHome)
            {
                if (room == site.Approach.To) break;
                if (FindRoute(site.Approach.To) is { } home)
                {
                    if (!TryMoveHome(home)) break;
                }
                else if (!Reconnect()) break;
                continue;
            }

            EnsureLight();
            var choices = Choices();
            if (choices.IsEmpty) break;
            string selected = Decide("DungeonRoute", choices);
            if (selected == "home") goingHome = true;
            else if (selected.StartsWith("journal:", StringComparison.Ordinal)) RecoverEvidenceJournal(selected[8..]);
            else if (selected.StartsWith("identify:", StringComparison.Ordinal)) IdentifyRelief(selected[9..]);
            else if (selected.StartsWith("take:", StringComparison.Ordinal)) Take(selected[5..], spendTurn: true);
            else if (selected.StartsWith("action:", StringComparison.Ordinal))
                Trigger(site.Triggers.First(t => t.Id == selected[7..]));
            else Move(site.Edges.First(e => e.Id == selected));
        }

        if (room != site.Approach.To && Pace > 0)
        {
            goingHome = true;
            while (turns.Count < 240 && room != site.Approach.To && Pace > 0 &&
                FindRoute(site.Approach.To) is { } home && TryMoveHome(home)) { }
        }
        DeliverCaptive(room == site.Approach.To && Pace > 0);
        EvacuateObserver();
        var world = new DungeonWorld(site.Flags.Where(flags.Contains).ToImmutableArray(),
            site.Pickups.Select(p => objects[p.Id]).ToImmutableArray(),
            site.Wandering.SelectMany(w => w.Results).Where(w => delveWandering.Contains(w.Id))
                .Select(w => w.Id).ToImmutableArray())
            {
                ClearedSkeletons = clearedSkeletons.Order(StringComparer.Ordinal).ToImmutableArray(),
                BrokenReliefs = brokenReliefs.Order(StringComparer.Ordinal).ToImmutableArray()
            };
        trip = trip with
        {
            DungeonDelve = new(tick, world, turns.ToImmutable(), room)
                {
                    NoiseChecks = noiseTrace.Count, NoiseTrace = noiseTrace.ToImmutable(),
                    Embraces = embraces.ToImmutable(), Fights = fights.ToImmutable(), Branches = branches.ToImmutable()
                }
        };
        if (group.Members.IsEmpty && trip.DungeonCaptivity != null) return null;
        if (room != site.Approach.To || Pace == 0)
            return group with { Activity = Activity.Stranded, SurfaceExit = room };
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
        var rescueRoute = RescueRoute();
        var options = site.Triggers.Where(t => t.Location == room && t.Activation == "optional" && CanTrigger(t)).ToArray();
        var pickups = site.Pickups.Where(p => Available(p.Id, room)).ToArray();

        bool wantHaul = carrying && !maximum && (gold || !safe) && trip.SearchTarget == null;
        if (!wantHaul && !escaping)
        {
            foreach (var item in pickups.Where(_ => light > 0))
            {
                var instruction = Briefing?.IndividualInstructions.FirstOrDefault(i => i.SubjectId == item.Id);
                if (instruction?.Choice == BriefingInstructionChoice.LeaveInPlace) continue;
                choices.Add(new("take:" + item.Id, 8, gold ? [new("GetTheGold", 5)] : []));
            }
            foreach (var evidence in EvidenceChoices()) choices.Add(evidence);
            foreach (var option in options)
                choices.Add(new("action:" + option.Id, option.Weight, Preference(option.Purpose)));
            foreach (var edge in site.Edges)
            {
                if (edge.FromRoom(room) == null || !CanApproach(edge) ||
                    (!mapped.Contains(edge.Id) && !traversed.Contains(edge.Id) && !witnessed.Contains(edge.Cue.Id)) ||
                    (traversedDirections.Contains(Direction(edge)) && edge != target && edge != rescueRoute))
                    continue;
                if (traversed.Contains(edge.Id) && edge != target && edge != rescueRoute) continue;
                int weight = 3;
                if (edge == target) weight += 20;
                if (pickups.Length > 0 && gold) continue;
                var preferences = edge == rescueRoute ? [new ActionContribution("SearchExpedition", 8)] :
                    Preference(edge.From == room ? edge.Purpose : null);
                choices.Add(new(edge.Id, weight, preferences));
            }
        }
        int band = LightBand(choices, objective?.Room);
        bool crossedBand = band > priorLightBand;
        priorLightBand = band;
        if (choices.Count == 0 || room != site.Approach.To || carrying)
        {
            var contributions = ImmutableArray.CreateBuilder<ActionContribution>();
            if (wantHaul) contributions.Add(new("CarryingTreasure", 12));
            if (escaping) contributions.Add(new("Casualty", 24));
            if (safe || Briefing?.Caution == ExpeditionCaution.Cautious) contributions.Add(new("SafeReturn", 2));
            if (crossedBand && band is 1 or 2) contributions.Add(new("ProjectedLightMargin", 4 * band));
            if (crossedBand && band == 3) contributions.Add(new("LightForCurrentReturn", 20));
            choices.Add(new("home", choices.Count == 0 ? 1 : 2, contributions.ToImmutable()));
        }
        return choices.ToImmutable();
    }

    private ImmutableArray<ActionContribution> Preference(string? purpose)
    {
        var contributions = ImmutableArray.CreateBuilder<ActionContribution>();
        if (purpose == "treasure" && Briefing?.Goal == ExpeditionGoal.GetTheGold) contributions.Add(new("GetTheGold", 8));
        if (purpose == "rescue" && trip.SearchTarget != null) contributions.Add(new("SearchExpedition", 8));
        if (purpose is "safe" or "withdraw" && Briefing?.Caution == ExpeditionCaution.Cautious) contributions.Add(new("KeeperCaution", 2));
        if (purpose == "risk" && Briefing?.Caution == ExpeditionCaution.Bold) contributions.Add(new("KeeperBoldness", 2));
        return contributions.ToImmutable();
    }

    private string Decide(string context, ImmutableArray<WeightedAction> choices)
    {
        var result = Expedition.Decide(ref trip, tick, context, group.Members.FirstOrDefault(m => m.Health.Mobile)?.Id,
            choices, ref dice);
        var decision = trip.Decisions[^1] with
        {
            ExplorationTurn = turns.Count,
            DungeonLight = context == "DungeonRoute" ? lightForecast : null
        };
        trip = trip with { Decisions = trip.Decisions.SetItem(trip.Decisions.Length - 1, decision) };
        return result.Action;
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
        group = group with
        {
            Log = group.Log.Add(new(tick, action, walking ?? room, actor, mapped, subject, value) { DungeonText = report })
        };
}
