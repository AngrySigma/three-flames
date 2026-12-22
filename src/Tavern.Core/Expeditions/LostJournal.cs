using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using Tavern.Core.Simulation;

namespace Tavern.Core.Expeditions;

public sealed record JournalDelivery(int FinderDepartureTick, string FinderId, string BearerId);
public sealed record LostJournal(bool SideBranch, ImmutableArray<Observation> Log)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsCapture => !Log.IsDefaultOrEmpty && Log[^1]?.Action == "Captured";
    public static string ItemId(int departureTick) => "expedition-journal-" + departureTick.ToString(CultureInfo.InvariantCulture);

    // Empty, stranded branches retain their last observations up to the cutoff.
    // Only the last bearer's branch becomes the full journal of a lost party.
    internal static LostJournal? AtDeath(Expedition trip)
    {
        if (trip.Entry.Reports.Length != 0) return null;
        var branches = trip.Groups().ToArray();
        if (branches.Length == 0 || branches.Any(g => g.Members.Length != 0)) return null;
        var dead = branches.SelectMany(g => g.Log).Where(o => o.Action == "Died").Select(o => o.Actor!);
        if (trip.Entry.Roster.Except(dead).Any()) return null;

        var bearer = branches.Where(g => !g.Log.IsEmpty && g.Log[^1].Action == "Died")
            .OrderBy(g => g.Log[^1].Tick).LastOrDefault();
        return bearer == null ? null : new(!ReferenceEquals(bearer, trip.Main), bearer.Log);
    }

    internal static TravelGroup PickUpAt(TravelGroup group, IEnumerable<Expedition> expeditions, string location, int tick, TryRecoverItem tryRecover)
    {
        var mobile = group.Members.FirstOrDefault(m => m.Health.Mobile);
        if (mobile == null) return group;
        int index = group.Members.IndexOf(mobile);
        foreach (var original in expeditions)
        {
            if (original.Journal is not { } journal || journal.Log[^1].Location != location) continue;
            var id = ItemId(original.Entry.DepartureTick);
            if (!tryRecover(id)) continue;
            var carrier = group.Members[index];
            group = group.Observe(tick, "RecoveredJournal", location, carrier.Id, subject: journal.Log[^1].Actor,
                value: original.Entry.DepartureTick) with
            {
                Members = group.Members.SetItem(index, carrier with
                    { Loot = carrier.Loot.Add(new(id, LootKind.Journal, 0, QualifiesForXp: false)) })
            };
        }
        return group;
    }

    internal LibraryEntry PublishedEntry(Expedition original, TownState town)
    {
        var entry = original.Entry;
        string id = ItemId(entry.DepartureTick);
        var delivery = (from expedition in town.Expeditions
                        from report in expedition.Entry.Reports
                        from finder in report.Returned
                        where finder.Loot.Any(item => item.Kind == LootKind.Journal && item.Id == id)
                        select new { expedition.Entry.DepartureTick, report.ReturnTick, finder.Id }).FirstOrDefault();
        if (delivery == null) return entry;

        var dead = Log.Where(o => o.Action == "Died").Select(o => o.Actor!);
        var previouslyReturned = entry.Reports.SelectMany(r => r.Returned).Select(m => m.Id);
        var account = new ReturnReport(delivery.ReturnTick, SideBranch, [],
            entry.Roster.Except(dead).Except(previouslyReturned).ToImmutableArray(), Log)
            { JournalDelivery = new(delivery.DepartureTick, delivery.Id, Log[^1].Actor!) };
        return entry with { Reports = entry.Reports.Add(account), Disappeared = entry.Disappeared.Except(dead).ToImmutableArray() };
    }
}
