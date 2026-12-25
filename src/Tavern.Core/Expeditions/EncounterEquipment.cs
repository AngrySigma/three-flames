using System.Linq;
using System.Collections.Immutable;
using Tavern.Core.Simulation;
using Tavern.Core.Town;

namespace Tavern.Core.Expeditions;

public static class ShieldReadiness
{
    // Provisional weights: prefer the existing arrangement. Known bows give
    // extra weight to readying the shield at a genuine preparation opportunity.
    internal static ImmutableArray<WeightedAction> Actions(bool currentlyReadied, bool knownBows)
    {
        var tags = new ActionTags([new(TownFixtures.Shield.Id, [currentlyReadied ? "readied" : "packed"]),
            new("quarry-patrol", knownBows ? ["bows"] : [])]);
        return [new("Ready", 1, [.. tags.With("readied").Once("CurrentEquipment", 2),
                                 .. tags.With("bows").Once("VisibleBows", 4)]),
            new("Pack", 1, tags.With("packed").Once("CurrentEquipment", 2))];
    }

    public static (int Ready, int Pack) Weights(bool currentlyReadied, bool knownBows)
    {
        var actions = Actions(currentlyReadied, knownBows);
        return ((int)actions[0].AdjustedWeight, (int)actions[1].AdjustedWeight);
    }
}

internal static class EncounterEquipment
{
    internal static TravelGroup Reconsider(TravelGroup group, TownState town, bool knownBows,
        int tick, string where, ref Expedition trip, ref Dice dice)
    {
        for (int i = 0; i < group.Members.Length; i++)
        {
            var member = group.Members[i];
            if (!member.Health.Mobile) continue;
            if (member.Supplies.FirstOrDefault(id => PlaytestEconomy.SupplyKind(id) == TownFixtures.Shield.Id) is { } shield &&
                member.Armour(town).Target == null)
            {
                var selection = Expedition.Decide(ref trip, tick, "ShieldReadiness", member.Id,
                    ShieldReadiness.Actions(member.ShieldReadied, knownBows), ref dice);
                bool raise = selection.Action == "Ready";
                if (raise != member.ShieldReadied)
                {
                    member = member with { ShieldReadied = raise };
                    group = group.Observe(tick, raise ? "ReadiedShield" : "PackedShield", where, member.Id,
                        subject: shield) with { Members = group.Members.SetItem(i, member) };
                }
            }
            if (town.Applicant(member.Id)!.Class == "Fighter" &&
                member.Loot.FirstOrDefault(item => item.Kind == LootKind.MagicSword) is { } sword)
                group = ConsiderSword(group, member, sword.Id, town, tick, where, ref trip, ref dice, out _);
        }
        return group;
    }

    internal static TravelGroup ConsiderSword(TravelGroup group, Traveller finder, string id, TownState town,
        int tick, string where, ref Expedition trip, ref Dice dice, out FoundSwordChoice choice, bool newlyFound = false)
    {
        // Compare with the weapon she would wield if the find stayed in her pack.
        var issued = finder.IssuedSword(town);
        var alternative = issued != null ? MeleeWeapon.Sword : finder.WithCurrentKit(town).Equipped
            .Select(i => i.MeleeWeapon).FirstOrDefault(w => w != MeleeWeapon.None);
        var weights = FoundSwordWeights.Compare(alternative, town.QuarrySword.Appearance, town.QuarrySword.Risk);
        var selection = Expedition.Decide(ref trip, tick, "FoundSword", finder.Id, weights.Actions(), ref dice);
        choice = new(finder.Id, alternative, weights, checked((int)selection.Roll));
        bool alreadyEquipped = finder.ReadiedSwordId == id;
        bool equip = selection.Action == "Equip";
        if (!newlyFound && equip == alreadyEquipped) return group;
        var updated = equip ? finder.EquipSword(id) : finder with { ReadiedSwordId = issued };
        string action = equip ? "EquippedFoundSword"
            : (alreadyEquipped ? "RepackedSword" : "PackedFoundSword");
        return group.Observe(tick, action, where, finder.Id, subject: id) with
            { Members = group.Members.Replace(finder, updated) };
    }
}
