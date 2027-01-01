using System.Linq;
using Tavern.Core.Simulation;
using Tavern.Core.Town;

namespace Tavern.Core.Expeditions;

// Fuel leaves the carrier immediately. Only the exact lantern it was poured
// into can carry the remaining light through a split or another watch.
internal static class ExpeditionLight
{
    internal static bool Retained(TravelGroup group, string? source) =>
        source == null || PlaytestEconomy.SupplyKind(source) != "lantern" ||
        group.Members.Any(m => m.Supplies.Contains(source));

    internal static string? LightLantern(ref TravelGroup group, ref Expedition trip, int tick, string where)
    {
        if (group.FindSupply("lantern") is not { } lantern || group.FindSupply("lamp-oil") is not { } oil)
            return null;
        bool refill = group.Log.Any(o => o.Action == "LitLantern");
        group = ExpeditionTravel.UseSupply(group, oil, tick, where, refill ? "RefuelLantern" : "LitLantern");
        trip = trip with { UsedSupplies = trip.UsedSupplies.Add(oil) };
        return lantern;
    }

    // The short fixture sites have always tried packed light before spells.
    internal static int LightFixture(TownState town, ref TravelGroup group, ref Expedition trip, int tick,
        string where, ref Dice dice, out string? lantern)
    {
        lantern = LightLantern(ref group, ref trip, tick, where);
        if (lantern != null) return LightReserve.FlaskTurns;
        if (group.FindSupply("torch") is not { } torch)
            return SpellPreparation.Illuminate(town, ref group, tick, where, ref trip, ref dice);
        group = ExpeditionTravel.UseSupply(group, torch, tick, where);
        trip = trip with { UsedSupplies = trip.UsedSupplies.Add(torch) };
        return LightReserve.TorchTurns;
    }
}
