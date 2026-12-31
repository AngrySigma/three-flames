using System;
using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Simulation;
using Tavern.Core.World;
using Tavern.Core.Town;

namespace Tavern.Core.Expeditions;

internal static class ExpeditionTravel
{
    internal static Expedition Advance(Expedition trip, TownState opening, TryRecoverItem tryRecover, VisitMissingExpedition visit, ReleaseDungeonCaptive release)
    {
        int tick = checked(opening.Tick + 1);
        trip = QuarryCapture.ExpireAt(trip, tick);
        var dice = new Dice(trip.RandomState);
        // Only groups present at the opening get a watch. A newly separated
        // witness starts their own surface travel on the following watch.
        var existingFugitive = trip.Fugitive;
        var existingSecondFugitive = trip.SecondFugitive;
        if (trip.Main is { } main)
        {
            var advanced = Step(ref trip, main, false, tick, opening, tryRecover, visit, release, ref dice);
            if (advanced != null && (trip.Beneath != null || trip.Entry.Destination == CastleForecast.SiteId) && tick % 4 == 0)
                advanced = MegadungeonWatch.Feed(opening, advanced, tick, ref trip, ref dice);
            trip = trip with { Main = advanced };
        }
        if (existingFugitive != null)
        {
            var advanced = Step(ref trip, trip.Fugitive!, true, tick, opening, tryRecover, visit, release, ref dice);
            trip = trip with { Fugitive = advanced };
        }
        if (existingSecondFugitive != null)
        {
            var advanced = Step(ref trip, trip.SecondFugitive!, true, tick, opening, tryRecover, visit, release, ref dice);
            trip = trip with { SecondFugitive = advanced };
        }
        if (trip.Journal == null && trip.DungeonCaptivity == null && LostJournal.AtDeath(trip) is { } journal)
            trip = trip with { Journal = journal };
        if (tick - trip.Entry.DepartureTick + 1 >= 28)
        {
            var absent = trip.Groups().SelectMany(g => g.Members).ToArray();
            trip = trip with { Entry = trip.Entry with { Disappeared = Unaccounted(trip.Entry, []) },
                MissingJournals = trip.MissingJournals.AddRange(absent.SelectMany(m => m.Loot)
                    .Where(i => i.Kind == LootKind.Journal).Select(i => i.Id)),
                UsedSupplies = trip.UsedSupplies.AddRange(absent.SelectMany(m => m.Supplies)), Main = null, Fugitive = null,
                SecondFugitive = null };
        }
        return trip with { RandomState = dice.State };
    }

    private static TravelGroup? Step(ref Expedition trip, TravelGroup group, bool side, int tick, TownState opening,
        TryRecoverItem tryRecover, VisitMissingExpedition visit, ReleaseDungeonCaptive release, ref Dice dice)
    {
        bool smallSite = trip.Entry.Destination == SmallSite.Id;
        var site = opening.AuthoredQuarry?.Id == trip.Entry.Destination ? opening.AuthoredQuarry : null;
        var graph = opening.SiteFor(trip.Entry.Destination);
        var mouth = MegadungeonEntrances.For(trip.Entry.Destination);
        string road = mouth?.ApproachId ?? graph?.Approach.Id ?? site?.Approach.Id ?? (smallSite ? SmallSite.Road : "quarry-road");
        string entrance = mouth?.RegionId ?? graph?.Approach.To ?? site?.Mouth.Id ?? (smallSite ? SmallSite.Entrance : "quarry-entrance");
        if (group.Activity is Activity.EntranceRest or Activity.HomewardRoad)
        {
            // Pack newly tried weapons for travel. Settlement still sees the first use.
            foreach (var m in group.Members)
            {
                if (m.ReadiedSwordId == null || !m.Loot.Any(i => i.Id == m.ReadiedSwordId)) continue;
                group = group.Observe(tick, "RepackedSword", group.SurfaceExit, m.Id, subject: m.ReadiedSwordId) with
                    { Members = group.Members.Replace(m, m with { ReadiedSwordId = m.IssuedSword(opening) }) };
            }
        }
        switch (group.Activity)
        {
            case Activity.OutboundRoad:
                group = RoadWatch(ref trip, group, site, tick, road, true, smallSite || graph != null, opening, mouth, ref dice);
                if (group.RoadDelay != null || group.Activity == Activity.Stranded) break;
                if (group.WatchesLeft == 0)
                    group = group.Observe(tick, "ReachedEntrance", entrance, mapped: true)
                        with { Activity = Activity.Delve, WatchesLeft = 1 };
                break;
            case Activity.Delve:
                if (graph?.Id == CastleForecast.SiteId)
                {
                    var now = new TownClock(tick - 1).Watch;
                    var order = trip.Entry.Briefing?.EntryWatch;
                    bool camp = order != null && order != now;
                    var text = camp ? $"We waited outside Reifenstein through the {now.ToString().ToLowerInvariant()}." :
                        $"We entered Reifenstein on the {now.ToString().ToLowerInvariant()} watch.";
                    group = group with { Log = group.Log.Add(new Observation(tick, "DungeonReport", entrance,
                        Subject: camp ? "rf-camp" : "rf-entry") { DungeonText = text }) };
                    if (camp) return group;
                }
                if (mouth != null) return MegadungeonWatch.Resolve(opening, mouth, group, tick, ref trip, ref dice);
                if (graph != null) return DungeonDelve.Resolve(graph, group, opening, tick, tryRecover, release, ref trip, ref dice);
                if (site != null) return AuthoredQuarryDelve.Resolve(site, group, opening, tick, tryRecover, ref trip, ref dice);
                return smallSite ? SmallSite.Delve(group, opening, tick, tryRecover, ref trip, ref dice)
                    : QuarryDelve.Resolve(group, tick, opening, tryRecover, visit, side, ref trip, ref dice);
            case Activity.EntranceRest:
                group = group.Observe(tick, "Rested", group.SurfaceExit);
                if (group.FindSupply("rations") is { } rations)
                {
                    group = UseSupply(group, rations, tick, group.SurfaceExit);
                    trip = trip with { UsedSupplies = trip.UsedSupplies.Add(rations) };
                }
                var rested = group.Members.ToBuilder();
                for (int i = 0; i < rested.Count; i++)
                {
                    var m = rested[i];
                    var h = m.Health;
                    var table = ClassTable.For(opening.Applicant(m.Id)!.Class);
                    int stamina = table.StaminaDie == 0 ? 0 : Math.Min(h.MaxStamina, h.Stamina + dice.Roll(table.StaminaDie));
                    bool mobile = h.MobileAfterRest;
                    if (mobile && !h.Mobile) group = group.Observe(tick, "RegainedMobility", group.SurfaceExit, m.Id);
                    rested[i] = m with { Health = h with { Mobile = mobile, Stamina = stamina } };
                }
                group = group with { Members = rested.ToImmutable(),
                    Activity = group.SurfaceExit == "spillway" ? Activity.KilnTrail : Activity.HomewardRoad,
                    WatchesLeft = group.SurfaceExit == "spillway" ? 2 : graph?.Approach.HomewardWatches ?? Expedition.RoadWatches };
                break;
            case Activity.KilnTrail:
                if (group.WatchesLeft == 2)
                    group = group.Observe(tick, "FoundOldKiln", "old-kiln", group.Members[0].Id, mapped: true);
                else group = group.Observe(tick, "RejoinedRoad", "quarry-road", group.Members[0].Id);
                group = group with { WatchesLeft = group.WatchesLeft - 1 };
                if (group.WatchesLeft == 0)
                    group = group with { Activity = Activity.HomewardRoad, WatchesLeft = Expedition.RoadWatches };
                break;
            case Activity.HomewardRoad:
                group = RoadWatch(ref trip, group, site, tick, road, false, smallSite || graph != null, opening, mouth, ref dice);
                if (group.RoadDelay != null || group.Activity == Activity.Stranded) break;
                if (group.WatchesLeft == 0)
                {
                    group = group.Observe(tick, "Returned", "town");
                    var report = new ReturnReport(tick, side, group.Members,
                        Unaccounted(trip.Entry, group.Members, group.Log), group.Log);
                    report = ExpeditionSettlement.Settle(trip, group, report, opening, ref dice);
                    trip = trip with { Entry = trip.Entry with { Reports = trip.Entry.Reports.Add(report) } };
                    return null;
                }
                break;
            case Activity.Stranded:
                break;
            default:
                throw new InvalidOperationException("Unknown expedition activity.");
        }
        return group;
    }

    private static TravelGroup RoadWatch(ref Expedition trip, TravelGroup group, AuthoredQuarry? site,
        int tick, string road, bool outbound, bool smallSite, TownState town, MegadungeonEntrance? mouth, ref Dice dice)
    {
        bool castle = trip.Entry.Destination == CastleForecast.SiteId;
        var pack = (mouth == null && !castle ? site : town.AuthoredQuarry)?.RoadEncounters;
        if (group.RoadDelay != null)
            return RoadEncounterResolution.ContinueWork(ref trip, group, pack!, tick);

        group = group.Observe(tick, outbound ? "TravelOut" : "TravelHome", road,
            mapped: outbound && (smallSite || site != null || mouth != null)) with { WatchesLeft = group.WatchesLeft - 1 };
        if (castle && pack != null)
        {
            bool lowerRoad = outbound == (group.WatchesLeft == 1);
            RoadStretch stretch = lowerRoad
                ? new("parish--reifenstein-foot", outbound ? ["sterzing--parish", "parish--reifenstein-foot"] :
                    ["parish--reifenstein-foot", "sterzing--parish"], "moos-south")
                : new("reifenstein-foot--reifenstein", ["reifenstein-foot--reifenstein"], "castle-spurs");
            return RoadEncounterResolution.AfterTravel(ref trip, group, pack, stretch,
                town.AuthoredQuarry!.RoadProfileOverride, tick, ref dice);
        }
        if (mouth != null && pack != null)
        {
            var route = outbound ? mouth.Outbound : mouth.Homeward;
            return RoadEncounterResolution.AfterTravel(ref trip, group, pack, route[route.Length - group.WatchesLeft - 1],
                null, tick, ref dice);
        }
        if (site == null || pack == null) return group;

        var stretches = pack.MvpOutboundWatches[site.Id];
        int stretchIndex = outbound ? stretches.Length - group.WatchesLeft - 1 : group.WatchesLeft;
        return RoadEncounterResolution.AfterTravel(ref trip, group, pack, stretches[stretchIndex],
            site.RoadProfileOverride, tick, ref dice);
    }

    private static ImmutableArray<string> Unaccounted(LibraryEntry entry, ImmutableArray<Traveller> arrivals,
        ImmutableArray<Observation> observations = default)
    {
        var returned = entry.Reports.SelectMany(r => r.Returned).Concat(arrivals).Select(m => m.Id);
        var knownDead = entry.Reports.SelectMany(r => r.Log).Concat(observations.IsDefault ? [] : observations)
            .Where(o => o.Action == "Died").Select(o => o.Actor!);
        return entry.Roster.Except(returned).Except(knownDead).ToImmutableArray();
    }

    internal static TravelGroup UseSupply(TravelGroup group, string supply, int tick, string where, string action = "Used")
    {
        var carrier = group.Members.First(m => m.Supplies.Contains(supply));
        return group.Observe(tick, action, where, carrier.Id, subject: supply) with
        {
            Members = group.Members.Replace(carrier, carrier with { Supplies = carrier.Supplies.Remove(supply),
                ShieldReadied = carrier.ShieldReadied &&
                    supply != carrier.Supplies.FirstOrDefault(id => PlaytestEconomy.SupplyKind(id) == TownFixtures.Shield.Id),
                ReadiedSwordId = carrier.ReadiedSwordId == supply ? null : carrier.ReadiedSwordId })
        };
    }
}
