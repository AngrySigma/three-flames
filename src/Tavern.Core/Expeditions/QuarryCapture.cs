using System.Collections.Immutable;
using System.Linq;
using System.Text.Json.Serialization;
using Tavern.Core.Simulation;

namespace Tavern.Core.Expeditions;

public sealed record QuarrySurrender(int SurrenderWeight, string Terms = "Lay down arms")
{
    public const string Site = "quarry-holding-room";
    public const int RescueWatches = 7;

    [JsonIgnore]
    public bool Valid => SurrenderWeight > 0 && !string.IsNullOrWhiteSpace(Terms);
}

public sealed record CaptiveParty(long Deadline, TravelGroup Group);

internal static class QuarryCapture
{
    private const string Site = QuarrySurrender.Site;
    private const string Captor = "quarry-cultists";

    internal static TravelGroup? Resolve(TravelGroup group, QuarrySurrender fixture, int tick, bool light,
        ref Expedition trip, ref Dice dice)
    {
        group = group.Observe(tick, "EncounteredCaptors", Site, mapped: light)
            .Observe(tick, "SurrenderTerms", Site, subject: fixture.Terms);
        var choice = Expedition.Decide(ref trip, tick, "CaptorResponse", null,
            [new("Surrender", fixture.SurrenderWeight, []), new("BreakAway", 1, [])], ref dice);
        if (choice.Action == "BreakAway")
            return QuarryDelve.ReachSurface(group.Observe(tick, "CoordinatedBreakaway", Site), tick, gallery: false);

        group = group.Observe(tick, "Surrendered", Site)
            .Observe(tick, "Captured", Site, group.Members[0].Id, subject: Captor)
            with { Activity = Activity.Stranded, WatchesLeft = 0 };
        trip = trip with { Captivity = new((long)tick + QuarrySurrender.RescueWatches, group) };
        return null;
    }

    internal static Expedition ExpireAt(Expedition trip, int tick)
    {
        if (trip.Captivity is not { } captivity || tick < captivity.Deadline) return trip;
        var group = captivity.Group;
        return trip with
        {
            Captivity = null,
            Journal = new(false, group.Log),
            UsedSupplies = trip.UsedSupplies.AddRange(group.Members.SelectMany(m => m.Supplies)),
            MissingJournals = trip.MissingJournals.AddRange(group.Members.SelectMany(m => m.Loot)
                .Where(i => i.Kind == LootKind.Journal).Select(i => i.Id))
        };
    }

    internal static Expedition FreeAt(Expedition trip, int tick, string rescuer)
    {
        var group = trip.Captivity!.Group;
        foreach (var member in group.Members)
            group = group.Observe(tick, "Rescued", Site, member.Id, subject: rescuer);
        return trip with { Captivity = null, Main = QuarryDelve.ReachSurface(group, tick, gallery: false) };
    }

    internal static TravelGroup Search(TravelGroup group, int target, int tick, bool light,
        VisitMissingExpedition visit, TryRecoverItem tryRecover)
    {
        group = group.Observe(tick, "SearchedHoldingRoom", Site, mapped: light);
        var rescuer = group.Members.FirstOrDefault(m => m.Health.Mobile);
        if (rescuer == null) return group with { Activity = Activity.Stranded };
        var (original, freed) = visit(target, tick, rescuer.Id);
        foreach (string id in freed) group = group.Observe(tick, "FreedCaptive", Site, rescuer.Id, subject: id);
        if (original != null && freed.IsEmpty)
        {
            group = group.Observe(tick, "FoundHoldingRoomEmpty", Site);
            group = LostJournal.PickUpAt(group, [original], Site, tick, tryRecover);
        }
        return QuarryDelve.ReachSurface(group, tick, gallery: false);
    }
}
