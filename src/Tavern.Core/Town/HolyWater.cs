using System;
using System.Linq;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;

namespace Tavern.Core.Town;

// One Cleric, one basin and one vial in the town downtime fixture.
public sealed record HolyWaterConditions(string ClericId = "cleric", Watch CastingWatch = Watch.Morning,
    bool CanCastBless = true, bool SiteSacredToCleric = true, bool HasBasinOfWater = true, bool HasVial = true)
{
    internal bool CanBlessBasin => CanCastBless && SiteSacredToCleric && HasBasinOfWater;
    public bool Valid() => Enum.IsDefined(CastingWatch) && TownFixtures.FindApplicant(ClericId)?.Class == "Cleric";
}

public sealed record HolyWaterRitual(HolyWaterConditions Conditions, int BasinCastings = 0,
    int? LastBasinTick = null, int? VialBlessedTick = null)
{
    public static Item FinishedVial { get; } = new("holy-water", "Vial of holy water", LoadKind.Ordinary);

    internal HolyWaterRitual AtBoundary(TownState town)
    {
        if (VialBlessedTick.HasValue || new TownClock(town.Tick).Watch != Conditions.CastingWatch)
            return this;

        if (!Conditions.CanBlessBasin || !town.ActiveHire(Conditions.ClericId) ||
            town.Status(Conditions.ClericId) != Whereabouts.InTown)
            return BasinCastings == 0 ? this : new(Conditions);

        if (BasinCastings < 9)
            return this with { BasinCastings = BasinCastings + 1, LastBasinTick = town.Tick };

        // Transfer the basin water to the empty vial and cast Bless on the vial.
        return Conditions.HasVial ? this with { VialBlessedTick = town.Tick } : new(Conditions);
    }

    public bool ValidAt(TownState town)
    {
        if (Conditions == null || !Conditions.Valid() || BasinCastings is < 0 or > 9) return false;
        if (BasinCastings == 0) return LastBasinTick == null && VialBlessedTick == null;
        if (!Conditions.CanBlessBasin || !town.IsHired(Conditions.ClericId) || LastBasinTick is not int last ||
            last <= 4 * (BasinCastings - 1) || last > town.Tick || new TownClock(last).Watch != Conditions.CastingWatch)
            return false;
        // Historical returns tell us whether the caster was actually at the site.
        int first = last - 4 * (BasinCastings - 1);
        foreach (var trip in town.Expeditions.Where(e => e.Entry.Roster.Contains(Conditions.ClericId)))
        {
            int? home = trip.Entry.Reports.FirstOrDefault(r => r.Returned.Any(m => m.Id == Conditions.ClericId))?.ReturnTick;
            for (int day = 0; day < BasinCastings; day++)
                if (AwayAt(first + 4 * day)) return false;
            if (VialBlessedTick is int final && AwayAt(final)) return false;

            bool AwayAt(int tick) => trip.Entry.DepartureTick <= tick && (home == null || tick < home);
        }
        long due = (long)last + 4;
        return VialBlessedTick is int finished
            ? BasinCastings == 9 && Conditions.HasVial && finished == due && finished <= town.Tick
            : town.Tick < due;
    }
}
