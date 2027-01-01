using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Globalization;
using Tavern.Core.Simulation;

namespace Tavern.Core.Expeditions;

public sealed record DungeonCaptivity(string Room, string Task, int CaptureTick, long Deadline, TravelGroup Group)
{
    public bool Journal { get; init; } = true;
}
public sealed record DungeonRemains(string Id, string Kind, string Room, string PersonId, bool Journal)
{
    public ImmutableArray<string> VisibleGear { get; init; } = [];
}
public sealed record DungeonBranchDelve(string PersonId, ImmutableArray<DungeonTurn> Turns, string EndRoom);

internal delegate void ReleaseDungeonCaptive(int departure, TravelGroup returning);

internal static class DungeonAbsence
{
    internal static Expedition ExpireAt(Expedition trip, int tick)
    {
        if (trip.DungeonCaptivity is not { } captivity || tick < captivity.Deadline) return trip;
        var bearer = captivity.Group.Members[0];
        // An older mid-captivity save may have already left the journal on another body.
        bool journal = captivity.Journal && trip.Journal == null;
        var remains = new DungeonRemains(RemainsId(trip.Entry.DepartureTick, bearer.Id), "skeleton",
            captivity.Room, bearer.Id, journal);
        return trip with
        {
            DungeonCaptivity = null,
            DungeonRemains = (trip.DungeonRemains.IsDefault ? ImmutableArray<DungeonRemains>.Empty : trip.DungeonRemains).Add(remains),
            Journal = journal ? new(true, captivity.Group.Log) : trip.Journal,
            UsedSupplies = trip.UsedSupplies.AddRange(bearer.Supplies),
            MissingJournals = trip.MissingJournals.AddRange(bearer.Loot.Where(i => i.Kind == LootKind.Journal).Select(i => i.Id))
        };
    }

    internal static string RemainsId(int departure, string person) => "dungeon-remains-" + departure.ToString(CultureInfo.InvariantCulture) + "-" + person;
}

internal sealed partial class DungeonDelve
{
    private sealed record ReleasedGuest(int Departure, DungeonCaptivity Captivity, string Rescuer);
    private sealed record Observer(string Room, TravelGroup Group, bool CanSeeStation, int ActiveTurns,
        HashSet<string> Mapped, HashSet<string> Traversed, HashSet<string> Blocked,
        HashSet<string> Witnessed, HashSet<string> ReportedRooms);

    private readonly HashSet<string> clearedSkeletons;
    private readonly HashSet<string> identified = new(StringComparer.Ordinal);
    private readonly ImmutableArray<DungeonBranchDelve>.Builder branches = ImmutableArray.CreateBuilder<DungeonBranchDelve>();
    private ReleasedGuest? released;
    private Observer? observer;
    private bool localCaptiveTask;

    private Expedition? SearchTarget() => trip.SearchTarget is { } id
        ? town.Expeditions.FirstOrDefault(e => e.Entry.DepartureTick == id && e.Entry.Destination == site.Id) : null;

    private DungeonCaptivity? SearchCaptive() => localCaptiveTask ? trip.DungeonCaptivity : released == null ? SearchTarget()?.DungeonCaptivity : null;

    private DungeonEdge? RescueRoute()
    {
        if (goingHome || released != null || site.Supper == null || SearchTarget() is not { } target) return null;
        var witnessedMissing = target.Entry.Reports.SelectMany(r => r.Log)
            .LastOrDefault(o => o.Action == "DungeonMissingWitness");
        var goal = witnessedMissing != null ? site.Supper.Hall : site.Supper.Sill;
        if (room == goal) return null;
        var route = FindRoute(goal);
        if (route != null) return route;
        if (goal != site.Supper.Hall) return null;
        if (room == site.Supper.Sill) return site.Edges.First(e => e.Id == site.Supper.Threshold);
        // Admission can be gained at the sill. Until then the closed threshold
        // cannot be part of a traversable route to the named station.
        return FindRoute(site.Supper.Sill);
    }

    private void LeaveObserver(string at, bool canSeeStation)
    {
        if (observer != null || room != at || group.Members.Count(m => m.Health.Mobile) < 2) return;
        var member = group.Members.LastOrDefault(m => m.Health.Mobile && (lightSource == null || !m.Supplies.Contains(lightSource)));
        if (member == null) return;
        observer = new(at, group with { Members = [member] }, canSeeStation || at == site.Supper?.Hatch, activeTurns,
            Snapshot(mapped), Snapshot(traversed), Snapshot(blocked), Snapshot(witnessed), Snapshot(reportedRooms));
        group = group with { Members = group.Members.Remove(member) };
    }

    private static HashSet<string> Snapshot(HashSet<string> facts) => new(facts, StringComparer.Ordinal);

    private void Capture(string task, string? clueId, bool mayStay = false)
    {
        if (site.Supper is not { } supper || room != supper.Hall || trip.DungeonCaptivity != null ||
            group.Members.FirstOrDefault(m => m.Health.Mobile) is not { } captive) return;
        // Witnesses see the seizure before the captive and their lamp are removed.
        bool visible = light > 0;
        var held = group.Observe(tick, "Captured", room, captive.Id, subject: task)
            with { Activity = Activity.Stranded, WatchesLeft = 0, Members = [captive], SurfaceExit = room };
        trip = trip with { DungeonCaptivity = new(room, task, tick, (long)tick + 8, held) { Journal = trip.Journal == null } };
        group = group with { Members = group.Members.Remove(captive) };
        if (!ExpeditionLight.Retained(group, lightSource))
        {
            light = 0;
            lightSource = null;
        }

        if (!group.Members.IsEmpty && visible)
        {
            if (clueId != null) Witness(FindCue(clueId), force: true);
            Observe("DungeonMissingWitness", captive.Id, "{actor} was held at the station.",
                captive.Id, value: trip.Entry.DepartureTick);
        }

        if (visible && observer is { CanSeeStation: true } watcher)
        {
            var log = watcher.Group.Log;
            if (clueId != null && watcher.Witnessed.Add(clueId))
            {
                var clue = FindCue(clueId);
                log = log.Add(new(tick, "DungeonCue", watcher.Room, Subject: clue.Id) { DungeonText = clue.Text });
            }
            log = log.Add(new(tick, "DungeonMissingWitness", watcher.Room, captive.Id, Subject: captive.Id,
                Value: trip.Entry.DepartureTick) { DungeonText = "From the grille we saw {actor} held at the station." });
            observer = watcher with { Group = watcher.Group with { Log = log } };
        }
        // An explicitly authored local task may be attempted by the remaining
        // companions if they have the people and objects it requires.
        localCaptiveTask = mayStay;
        if (mayStay && light == 0 && Pace > 0 && site.Triggers.Any(t => t.Location == room &&
            t.Activation == "entry" && t.Requires?.CaptiveTask == task && t.RequiresLight && Meets(t.Requires)))
            EnsureLight();
        goingHome = !mayStay || !site.Triggers.Any(t => t.Location == room && t.Activation == "entry" &&
            t.Requires?.CaptiveTask == task && CanTrigger(t));
        localCaptiveTask &= !goingHome;
    }

    private void Release(string task, string? threshold, bool mayStay = false)
    {
        var original = localCaptiveTask ? trip : SearchTarget();
        if (site.Supper is not { } supper || room != supper.Hall || (!localCaptiveTask && released != null) ||
            original?.DungeonCaptivity is not { } captivity ||
            captivity.Task != task || tick > captivity.Deadline || captivity.Room != room ||
            group.Members.FirstOrDefault(m => m.Health.Mobile) is not { } rescuer)
            return;
        string freed = captivity.Group.Members[0].Id;
        group = group.Observe(tick, "FreedCaptive", room, rescuer.Id, subject: freed, value: original.Entry.DepartureTick);
        if (original.Entry.DepartureTick == trip.Entry.DepartureTick)
        {
            group = group with { Members = group.Members.Add(captivity.Group.Members[0]) };
            group = group.Observe(tick, "Rescued", room, freed, subject: rescuer.Id);
            trip = trip with { DungeonCaptivity = null };
            localCaptiveTask = false;
        }
        else
            released = new(original.Entry.DepartureTick, captivity, rescuer.Id);
        if (threshold == supper.Threshold)
        {
            var crossing = site.Edges.First(e => e.Id == threshold);
            if (Passable(crossing, room) && Pace > 0)
            {
                room = supper.Sill;
                traversed.Add(crossing.Id);
                if (light > 0 && mapped.Add(crossing.Id))
                    Observe("DungeonPassageMapped", crossing.Id, crossing.Cue.Text, mapped: true);
            }
        }
        goingHome = !mayStay;
    }

    private void DeliverCaptive(bool reachedSurface, bool restAtEntrance)
    {
        if (released is not { } guest) return;
        var held = guest.Captivity.Group;
        var person = held.Members[0];
        var freed = held.Observe(tick, "Rescued", guest.Captivity.Room, person.Id, subject: guest.Rescuer);
        var returning = reachedSurface
            ? freed.Observe(tick, "ReturnedToEntrance", site.Approach.To) with
                { Activity = restAtEntrance ? Activity.EntranceRest : Activity.HomewardRoad,
                    WatchesLeft = restAtEntrance ? 1 : site.Approach.HomewardWatches, SurfaceExit = site.Approach.To }
            : freed with { Activity = Activity.Stranded, SurfaceExit = strandedPassage ?? room };
        releaseCaptive(guest.Departure, returning);
    }

    private void EvacuateObserver()
    {
        if (observer is not { } branch) return;
        int primaryTurns = turns.Count;
        var primaryGroup = group;
        var primaryGuest = released;
        released = null;
        string primaryRoom = room;
        string? primaryLight = lightSource;
        int remaining = light;
        int primaryActive = activeTurns;
        var primaryStranding = (strandedPassage, strandedPassageFeet);
        strandedPassage = null;
        strandedPassageFeet = null;
        var primaryKnowledge = (mapped, traversed, blocked, witnessed, reportedRooms);
        group = branch.Group;
        room = branch.Room;
        // The observer left the burning lamp with the main group. BeforeTurn
        // can light a second lamp only with a flask the observer still carries.
        lightSource = null;
        light = 0;
        activeTurns = branch.ActiveTurns;
        (mapped, traversed, blocked, witnessed, reportedRooms) =
            (branch.Mapped, branch.Traversed, branch.Blocked, branch.Witnessed, branch.ReportedRooms);
        goingHome = true;
        while (strandedPassage == null && turns.Count - primaryTurns < 100 && room != site.Approach.To && Pace > 0 &&
            FindRoute(site.Approach.To) is { } home && TryMoveHome(home)) { }
        LandDiscs(exiting: true);
        branches.Add(new(branch.Group.Members[0].Id, turns.Skip(primaryTurns)
            .Select((t, i) => t with { Number = i + 1 }).ToImmutableArray(), room));
        turns.Count = primaryTurns;
        trip = trip with
        {
            Fugitive = strandedPassage == null && room == site.Approach.To && Pace > 0
                ? group.Observe(tick, "ReturnedToEntrance", room, value: branches[^1].Turns.Length) with
                    { Activity = Activity.HomewardRoad, WatchesLeft = site.Approach.HomewardWatches, SurfaceExit = room }
                : group with { Activity = Activity.Stranded, SurfaceExit = strandedPassage ?? room }
        };
        group = primaryGroup;
        released = primaryGuest;
        room = primaryRoom;
        lightSource = primaryLight;
        light = remaining;
        activeTurns = primaryActive;
        (strandedPassage, strandedPassageFeet) = primaryStranding;
        (mapped, traversed, blocked, witnessed, reportedRooms) = primaryKnowledge;
    }

    private IEnumerable<(Expedition Original, DungeonRemains Remains)> FindRemains(string location, string? kind = null) =>
        town.Expeditions.Where(e => e.Entry.Destination == site.Id && !e.DungeonRemains.IsDefault)
            .SelectMany(e => e.DungeonRemains
                .Where(r => r.Room == location && (kind == null || r.Kind == kind)).Select(r => (e, r)));

    private void LeaveRemains(Traveller target, string location, bool journal)
    {
        // A guest taken at supper can already be carrying this expedition’s only journal.
        journal &= trip.Journal == null && trip.DungeonCaptivity?.Journal != true;
        var record = new DungeonRemains(DungeonAbsence.RemainsId(trip.Entry.DepartureTick, target.Id),
            "relief", location, target.Id, journal)
            { VisibleGear = target.Supplies.Where(s => s != lightSource).ToImmutableArray() };
        var bearerLog = group.Log.Add(new(tick, "Captured", location, target.Id, Subject: "relief"));
        trip = trip with
        {
            DungeonRemains = (trip.DungeonRemains.IsDefault ? ImmutableArray<DungeonRemains>.Empty : trip.DungeonRemains).Add(record),
            Journal = journal ? trip.Journal ?? new(true, bearerLog) : trip.Journal,
            UsedSupplies = trip.UsedSupplies.AddRange(target.Supplies),
            MissingJournals = trip.MissingJournals.AddRange(target.Loot.Where(i => i.Kind == LootKind.Journal).Select(i => i.Id))
        };
        group = group with { Members = group.Members.Remove(target) };
    }

    private void ResolveRemains(bool lit)
    {
        foreach (var (original, remains) in FindRemains(room))
        {
            if (remains.Kind == "relief")
            {
                if (lit) ObserveOnce("DungeonReport", remains.Id, "One figure in the relief was motionless.");
                else if (DungeonContact.Regular.Meets(false, ref contactDice))
                {
                    darkDiscoveries.Add(remains.Id);
                    ObserveOnce("DungeonReport", remains.Id, "Our hands found a motionless figure pressed into the wall.");
                }
                continue;
            }

            if (clearedSkeletons.Contains(remains.Id) || !DungeonContact.Creature.Meets(lit, ref contactDice)) continue;
            var skeleton = site.Opponents.FirstOrDefault(o => o.Id == "ktt-skeleton") ??
                new DungeonOpponent("ktt-skeleton", "a skeleton", 1, 0, 4, 0, 0, 6, 12);
            if (Fight(skeleton, remains.Id)) clearedSkeletons.Add(remains.Id);
        }
    }

    private IEnumerable<WeightedAction> EvidenceChoices()
    {
        foreach (var (original, remains) in FindRemains(room))
        {
            var preference = original.Entry.DepartureTick == trip.SearchTarget ?
                ImmutableArray.Create(new ActionContribution("SearchExpedition", 20)) : [];
            if (light > 0 && remains.Kind == "relief" && !identified.Contains(remains.Id) &&
                !town.IdentifiedDungeonDeath(remains.PersonId, original.Entry.DepartureTick))
                yield return new("identify:" + remains.Id, 5, preference);
            if (remains.Journal && (remains.Kind == "relief"
                    ? light > 0 || darkDiscoveries.Contains(remains.Id) : clearedSkeletons.Contains(remains.Id)) &&
                tryRecover(LostJournal.ItemId(original.Entry.DepartureTick), claim: false))
                yield return new("journal:" + remains.Id, 8, preference);
        }
    }

    private void SeeReliefGear(DungeonRemains remains)
    {
        if (light == 0 || remains.VisibleGear.IsEmpty) return;
        ObserveOnce("DungeonReport", remains.Id + "-gear", "We saw some expedition equipment outside the stone.");
    }

    private void IdentifyRelief(string id)
    {
        if (light == 0) return;
        foreach (var (original, remains) in FindRemains(room, "relief").Where(r => r.Remains.Id == id))
        {
            if (town.IdentifiedDungeonDeath(remains.PersonId, original.Entry.DepartureTick) || !identified.Add(id)) return;
            Observe("DungeonDeathIdentified", remains.PersonId, "We recognized {person} in the finished relief.",
                value: original.Entry.DepartureTick);
        }
    }

    private void RecoverEvidenceJournal(string id)
    {
        foreach (var (original, remains) in FindRemains(room).Where(r => r.Remains.Id == id && r.Remains.Journal))
        {
            if (remains.Kind != "relief" && !clearedSkeletons.Contains(id)) return;
            string journal = LostJournal.ItemId(original.Entry.DepartureTick);
            if (!tryRecover(journal, claim: false)) return;
            BeforeTurn();
            int before = group.Members.Sum(m => m.Loot.Length);
            group = LostJournal.PickUpAt(group, [original], room, tick, tryRecover);
            if (group.Members.Sum(m => m.Loot.Length) > before)
                EndTurn("take-journal", room, site.Rooms.First(r => r.Id == room).Wandering);
        }
    }
}
