using System;
using System.Collections.Immutable;
using Tavern.Core.Simulation;
using Tavern.Core.Town;

namespace Tavern.Core.Expeditions;

public enum SwordAppearance { Worn, GoodLooking }
public enum PerceivedHarm { NoWarning, Unfamiliar, Ominous }

// Headless scenario inputs. The found blade's actual properties are unknown to the fighter.
public sealed record QuarrySwordConditions(bool FighterStartsWithDagger = false,
    SwordAppearance Appearance = SwordAppearance.GoodLooking, PerceivedHarm Risk = PerceivedHarm.Unfamiliar)
{
    public bool PossiblyCursed { get; init; }
}

public sealed record FoundSwordWeights(int BaseWeight, int WeaponAdvantage, int Caution)
{
    public int Equip => BaseWeight + Math.Max(0, WeaponAdvantage);
    public int Pack => BaseWeight + Math.Max(0, -WeaponAdvantage) + Caution;

    public static FoundSwordWeights Compare(MeleeWeapon readied, SwordAppearance appearance, PerceivedHarm risk)
    {
        // Provisional quarry weights. Support the option with the better apparent
        // melee weapon. Warnings independently add weight to keeping the find packed.
        int found = appearance switch
        {
            SwordAppearance.Worn => 1, SwordAppearance.GoodLooking => 2,
            _ => throw new ArgumentOutOfRangeException(nameof(appearance))
        };
        int current = readied switch
        {
            MeleeWeapon.None => 0, MeleeWeapon.Dagger => 1, MeleeWeapon.Sword or MeleeWeapon.Mace => 2,
            _ => throw new ArgumentOutOfRangeException(nameof(readied))
        };
        int caution = risk switch
        {
            PerceivedHarm.NoWarning => 0, PerceivedHarm.Unfamiliar => 2, PerceivedHarm.Ominous => 4,
            _ => throw new ArgumentOutOfRangeException(nameof(risk))
        };
        return new(1, 8 * Math.Sign(found - current), caution);
    }

    internal ImmutableArray<WeightedAction> Actions()
    {
        var pack = ImmutableArray.CreateBuilder<ActionContribution>();
        if (WeaponAdvantage < 0) pack.Add(new("WeaponComparison", -WeaponAdvantage));
        if (Caution > 0) pack.Add(new("PerceivedHarm", Caution));
        return [new("Equip", BaseWeight, WeaponAdvantage > 0 ? [new("WeaponComparison", WeaponAdvantage)] : []),
            new("Pack", BaseWeight, pack.ToImmutable())];
    }
}

// Private expedition trace. The witnessed action goes in the party's return log.
public sealed record FoundSwordChoice(string Actor, MeleeWeapon Readied, FoundSwordWeights Weights, int Roll)
{
    public bool Equips => Roll <= Weights.Equip;
    public string Source
    {
        get
        {
            int ticket = Equips ? Roll : Roll - Weights.Equip;
            if (ticket <= Weights.BaseWeight) return "Base";
            if (Equips || ticket <= Weights.BaseWeight + Math.Max(0, -Weights.WeaponAdvantage)) return "WeaponComparison";
            return "PerceivedHarm";
        }
    }
}
