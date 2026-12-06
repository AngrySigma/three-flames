using System.Linq;
using Tavern.Core.Simulation;
using Tavern.Core.Town;

namespace Tavern.Core.Expeditions;

public enum GoblinWeapons { Melee, Bows }

// Optional quarry course. The patrol is visible at a lit gate. With advance
// warning its weapons are known while there is still time to change equipment.
public sealed record QuarryContact(GoblinWeapons Opponents, bool AdvanceWarning = false, bool ShieldStartsReadied = false);

internal static class GoblinContact
{
    private const string Gate = "quarry-gate";

    internal static TravelGroup Resolve(TravelGroup group, TownState town, QuarryContact contact, int tick, ref Expedition trip, ref Dice dice)
    {
        bool bows = contact.Opponents == GoblinWeapons.Bows;
        if (contact.AdvanceWarning)
        {
            group = group.Observe(tick, bows ? "HeardArchersAhead" : "HeardMeleePatrolAhead", Gate);
            group = EncounterEquipment.Reconsider(group, town, bows, tick, Gate, ref trip, ref dice);
        }

        group = group.Observe(tick, bows ? "SawGoblinBows" : "SawGoblinSpears", Gate);
        // The patrol bars the gate. The party's opening action is to fall back
        // around the bend, behind a readied shield or under cover of the stone.
        // Neither side pursues. There is no strike with a newly readied sword.
        foreach (var member in group.Members.Where(m => m.Health.Mobile))
            group = group.Observe(tick, member.ShieldReadied ? "WithdrewBehindShield" : "WithdrewBehindStone", Gate, member.Id);
        group = group.Observe(tick, "BrokeContact", Gate);
        return EncounterEquipment.Reconsider(group, town, bows, tick, Gate, ref trip, ref dice);
    }
}
