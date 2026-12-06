using System.Linq;
using Tavern.Core.Simulation;
using Tavern.Core.Town;

namespace Tavern.Core.Expeditions;

public static class ShieldReadiness
{
    // Provisional weights: prefer the existing arrangement. Known bows give
    // extra weight to readying the shield at a genuine preparation opportunity.
    public static (int Ready, int Pack) Weights(bool currentlyReadied, bool knownBows) =>
        ((currentlyReadied ? 3 : 1) + (knownBows ? 4 : 0), currentlyReadied ? 1 : 3);
}

internal static class EncounterEquipment
{
    internal static TravelGroup Reconsider(TravelGroup group, TownState town, bool knownBows,
        int tick, string where, ref Dice dice)
    {
        for (int i = 0; i < group.Members.Length; i++)
        {
            var member = group.Members[i];
            if (!member.Health.Mobile) continue;
            if (member.Supplies.Contains(TownFixtures.Shield.Id))
            {
                var (ready, pack) = ShieldReadiness.Weights(member.ShieldReadied, knownBows);
                bool raise = dice.Roll(ready + pack) <= ready;
                string action = raise ? (member.ShieldReadied ? "KeptShieldReadied" : "ReadiedShield")
                    : (member.ShieldReadied ? "PackedShield" : "KeptShieldPacked");
                member = member with { ShieldReadied = raise };
                group = group.Observe(tick, action, where, member.Id, subject: TownFixtures.Shield.Id) with
                    { Members = group.Members.SetItem(i, member) };
            }
            if (TownFixtures.FindApplicant(member.Id)!.Class == "Fighter" &&
                member.Loot.FirstOrDefault(item => item.Kind == LootKind.MagicSword) is { } sword)
                group = ConsiderSword(group, member, sword.Id, town, tick, where, ref dice, out _);
        }
        return group;
    }

    internal static TravelGroup ConsiderSword(TravelGroup group, Traveller finder, string id, TownState town,
        int tick, string where, ref Dice dice, out FoundSwordChoice choice)
    {
        // Compare with the weapon she would wield if the find stayed in her pack.
        var issued = finder.IssuedSword(town);
        var alternative = issued != null ? MeleeWeapon.Sword : town.Progress(finder.Id).Person.Equipped
            .Select(i => i.MeleeWeapon).FirstOrDefault(w => w != MeleeWeapon.None);
        var weights = FoundSwordWeights.Compare(alternative, town.QuarrySword.Appearance, town.QuarrySword.Risk);
        choice = weights.Draw(finder.Id, alternative, ref dice);
        bool alreadyEquipped = finder.ReadiedSwordId == id;
        var updated = choice.Equips ? finder.EquipSword(id) : finder with { ReadiedSwordId = issued };
        string action = choice.Equips ? (alreadyEquipped ? "KeptSwordReadied" : "EquippedFoundSword")
            : (alreadyEquipped ? "RepackedSword" : "PackedFoundSword");
        return group.Observe(tick, action, where, finder.Id, subject: id) with
            { Members = group.Members.Replace(finder, updated) };
    }
}
