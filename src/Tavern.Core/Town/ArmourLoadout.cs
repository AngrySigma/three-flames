using System;
using System.Collections.Generic;
using System.Linq;
using Tavern.Core.Simulation;

namespace Tavern.Core.Town;

// A commissioned piece can be transported by anyone, but only its wearer can use it.
// Re-evaluate the physical items still present whenever equipment changes on the road.
public sealed record ArmourLoadout(Item? Worn, Item? Target, int Save)
{
    public bool InUse(string id) => Worn?.Id == id || Target?.Id == id;

    public static ArmourLoadout For(Adventurer person, IEnumerable<string> carried, SterzingMarketState? market)
    {
        int body = person.Equipped.Any(item => item.Load == LoadKind.HeavyArmour) ? 3 :
            Retainers.IsMercenary(person) ? 1 : 0;
        int bonus = 0;
        Item? worn = null, target = null;
        if (market != null)
            foreach (string id in carried)
            {
                if (market.FittedFor(id) != person.Id) continue;
                string kind = SterzingMarketState.InstanceKind(id);
                var item = market.Catalogue.Items.First(i => i.Id == kind);
                if (kind == "target-of-proof")
                {
                    if (target != null) continue;
                    bonus = item.MeleeSave;
                    target = item.ToItem(id);
                }
                else if (item.MeleeSave > body)
                {
                    body = item.MeleeSave;
                    worn = item.ToItem(id);
                }
            }
        return new(worn, target, Math.Min(6, body + bonus));
    }

    // As with dungeon checks, a six-in-six save can still fail on a second six.
    internal bool StopsHit(ref Dice dice) =>
        Save > 0 && (dice.Roll(6) <= Math.Min(5, Save) || Save == 6 && dice.Roll(6) < 6);
}
