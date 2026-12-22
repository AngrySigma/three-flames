using System;
using System.Collections.Generic;
using System.Linq;
using System.Collections.Immutable;
using Tavern.Core.Town;
using Tavern.Core.Expeditions;

namespace Tavern.Core.Simulation;

public enum Watch { Morning, Afternoon, Evening, Night }

public readonly record struct TownClock(int Tick)
{
    public int DayIndex => Tick / 4;
    public Watch Watch => (Watch)(Tick % 4);
}

internal delegate bool TryRecoverItem(string id, bool claim = true);
internal delegate (Expedition? Target, ImmutableArray<string> Freed) VisitMissingExpedition(int departureTick, int tick, string rescuer);

public sealed class CompletedWatch
{
    private readonly int openingTick;
    private readonly ImmutableArray<(int Index, Expedition Trip)> updates;

    public CompletedWatch(TownState opening)
    {
        openingTick = opening.Tick;
        var changes = new SortedDictionary<int, Expedition>();
        HashSet<string>? recovered = null;
        // Discoveries remain available until someone takes the item. All groups
        // advancing this watch claim against the same physical inventory.
        bool TryRecover(string id, bool claim)
        {
            recovered ??= opening.Expeditions.SelectMany(e => e.Entry.Reports.SelectMany(r => r.Returned)
                    .Concat(e.AwayGroups().SelectMany(g => g.Members)))
                .SelectMany(m => m.Loot).Select(item => item.Id)
                .Concat(opening.Expeditions.SelectMany(e => e.MissingJournals))
                .Concat(opening.Expeditions.Where(e => e.AuthoredDelve != null)
                    .SelectMany(e => e.AuthoredDelve!.World.ClaimedPickups)).ToHashSet(StringComparer.Ordinal);
            return claim ? recovered.Add(id) : !recovered.Contains(id);
        }

        (Expedition?, ImmutableArray<string>) VisitMissing(int departureTick, int tick, string rescuer)
        {
            for (int i = 0; i < opening.Expeditions.Length; i++)
            {
                if (opening.Expeditions[i].Entry.DepartureTick != departureTick) continue;
                var target = changes.GetValueOrDefault(i) ?? opening.Expeditions[i];
                if (target.Captivity is not { } captivity || tick >= captivity.Deadline) return (target, []);
                changes[i] = QuarryCapture.FreeAt(target, tick, rescuer);
                return (target, captivity.Group.Members.Select(m => m.Id).ToImmutableArray());
            }
            return (null, []);
        }

        void Release(int departure, TravelGroup returning)
        {
            for (int i = 0; i < opening.Expeditions.Length; i++)
            {
                if (opening.Expeditions[i].Entry.DepartureTick != departure) continue;
                var target = changes.GetValueOrDefault(i) ?? opening.Expeditions[i];
                if (target.DungeonCaptivity is not { } held || opening.Tick + 1L > held.Deadline) return;
                changes[i] = target.Main == null
                    ? target with { DungeonCaptivity = null, Main = returning }
                    : target with { DungeonCaptivity = null, SecondFugitive = returning };
                return;
            }
        }

        // The target always departed first, so its deadlines have resolved
        // by the time the visiting party reaches it at this boundary.
        for (int i = 0; i < opening.Expeditions.Length; i++)
        {
            var trip = opening.Expeditions[i];
            if (trip.HasWatchWork(opening.Tick))
                changes[i] = ExpeditionTravel.Advance(trip, opening, TryRecover, VisitMissing, Release);
        }
        // An authored captor lets the search finish on the deadline watch.
        // Changes already include any release from the same boundary.
        foreach (int i in changes.Keys.ToArray())
            changes[i] = DungeonAbsence.ExpireAt(changes[i], checked(openingTick + 1));
        updates = changes.Select(c => (c.Key, c.Value)).ToImmutableArray();
    }

    public TownState CloseAfterPlayerAction(TownState staged)
    {
        if (staged.Tick != openingTick)
            throw new System.InvalidOperationException("Autonomous results belong to a different watch.");
        var trips = staged.Expeditions;
        foreach (var update in updates) trips = trips.SetItem(update.Index, update.Trip);
        var next = staged with { Expeditions = trips, Tick = checked(openingTick + 1) };
        if (!next.FirstPlayable && next.Tick % 4 == 0)
        {
            var payroll = next.WagesPaid.ToBuilder();
            foreach (var (id, agreement) in next.Negotiations)
            {
                if (!agreement.Hired || agreement.Pay.DailyWageSilver == 0 ||
                    next.Status(id) is Whereabouts.ConfirmedDead or Whereabouts.Disappeared) continue;
                payroll.TryGetValue(id, out long previous);
                payroll[id] = checked(previous + agreement.Pay.DailyWageSilver);
            }
            next = next with { WagesPaid = payroll.ToImmutable() };
        }
        if (next.GeneratedRecruitmentEnabled)
        {
            foreach (var (id, agreement) in next.Negotiations)
            {
                if (!agreement.Hired || agreement.PaidThroughTick is not int paid || next.Tick <= paid ||
                    next.Status(id) != Whereabouts.InTown) continue;
                next = PlaytestEconomy.PayWeek(next, id, paid);
            }
        }
        if (next.HolyWater is { } ritual) next = next with { HolyWater = ritual.AtBoundary(next) };
        return WizardResearch.CloseWatch(next);
    }
}
