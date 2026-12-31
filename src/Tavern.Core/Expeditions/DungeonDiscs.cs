using System.Collections.Generic;
using System.Linq;

namespace Tavern.Core.Expeditions;

internal sealed partial class DungeonDelve
{
    // One ordinary find on each disc. The item keeps a single physical
    // custodian even while its weight is borne by the spell.
    private readonly Dictionary<string, (string Item, int Until)> discs = new();

    private TravelGroup WithoutDiscCargo(TravelGroup travellers) => discs.Count == 0 ? travellers :
        travellers with { Members = [.. travellers.Members.Select(m =>
            discs.TryGetValue(m.Id, out var disc) && m.Health.CanFight && disc.Until > turns.Count
                ? m with { Loot = m.Loot.RemoveAll(i => i.Id == disc.Item) } : m)] };

    private void LandDiscs(bool exiting = false)
    {
        if (discs.Count == 0) return;
        foreach (var member in group.Members)
        {
            if (!discs.TryGetValue(member.Id, out var disc) ||
                !exiting && member.Health.CanFight && turns.Count < disc.Until) continue;
            discs.Remove(member.Id);
            if (!member.Loot.Any(i => i.Id == disc.Item)) continue;
            var pickup = site.Pickups.First(p => p.Id == disc.Item);
            PlaceLoose(disc.Item);
            if (PickupCarrier(pickup, allowDisc: false) is not { } carrier ||
                Decide("DungeonDisc:" + disc.Item, [new("Repack", 4, []), new("Leave", 1, [])]) == "Leave") continue;
            group = group with { Members = group.Members.Replace(carrier,
                carrier with { Loot = carrier.Loot.Add(PickupLoot(pickup)) }) };
            objects[disc.Item] = objects[disc.Item] with { Room = null, Claim = trip.Entry.DepartureTick };
            Observe("DungeonPickupTaken", disc.Item, "{actor} packed " + pickup.Name + " as the disc faded.",
                carrier.Id, value: pickup.Silver);
        }
    }
}
