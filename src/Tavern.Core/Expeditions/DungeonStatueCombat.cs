using System;
using System.Collections.Generic;
using System.Linq;

namespace Tavern.Core.Expeditions;

internal sealed partial class DungeonDelve
{
    // Effects only affect eligibility for the next exchange. A missing fighter still travels
    // with the group and keeps their kit, wounds, share and place in the report.
    private sealed class StatueEffects
    {
        public int DefenceBonus;
        public bool Reflected;
        public bool Fled;
        public readonly Dictionary<string, int> DisabledUntil = new();

        public TravelGroup Fighters(TravelGroup party, int round) => DisabledUntil.Count == 0 ? party :
            party with { Members = [.. party.Members.Where(m => DisabledUntil.GetValueOrDefault(m.Id) < round)] };
    }

    private int StatueExchange(LivingStatue statue, StatueEffects effects, DungeonOpponent enemy, int round, bool ambush)
    {
        var subject = statue.Subject;
        var kind = subject.Attack;
        var targets = group.Members.Where(m => m.Health.CanFight).ToArray();
        if (targets.Length == 0) return 0;
        var lead = targets[0];
        if (round == 1)
        {
            if (statue.MagicOnly)
                Observe("DungeonReport", enemy.Id, "Only an enchanted blade could leave a mark on it.");
            if (kind == StatueAttack.Goose)
                Observe("DungeonReport", enemy.Id, "The honking carried down every passage.");
            if (kind is StatueAttack.Priest or StatueAttack.Astrologer or StatueAttack.Witch)
            {
                CastStatueSpell(statue, effects, enemy.Id, lead);
                if (statue.Enchantment != StatueEnchantment.Haste) return 1;
                return 1 + StatueBlows(statue, effects, enemy, round, 1, targets);
            }
            if (kind == StatueAttack.Roar)
            {
                effects.Fled = RollDice(2, 6) > town.Negotiations[lead.Id].BaseMorale;
                Observe("DungeonReport", enemy.Id, effects.Fled ?
                    "Its roar broke our nerve." : "We stood our ground through its roar.");
            }
        }

        int blows = kind switch
        {
            StatueAttack.Grow => Math.Min(4, round),
            StatueAttack.Crush or StatueAttack.Mimic => Math.Min(4, targets.Length),
            _ => subject.Blows
        };
        if (kind == StatueAttack.Grow && round is > 1 and <= 4)
            Observe("DungeonReport", enemy.Id, "Another arm grew from the unfinished figure.");
        if (statue.Enchantment == StatueEnchantment.Haste) blows++;
        return StatueBlows(statue, effects, enemy, round, blows, targets, ambush);
    }

    private void CastStatueSpell(LivingStatue statue, StatueEffects effects, string id, Traveller target)
    {
        string spell = statue.Subject.Attack switch
        {
            StatueAttack.Priest => "Cause Light Wounds",
            StatueAttack.Witch => "Curse",
            _ => statue.SpellRoll switch { 1 => "Sleep", 2 => "Magic Missile", _ => "Shield" }
        };
        Observe("DungeonReport", id, $"The {statue.Subject.Name} cast {spell}.");
        if (spell == "Shield") { effects.DefenceBonus = 3; return; }
        if (spell == "Magic Missile")
        {
            Damage(target, HostileDamage.Roll(6, ref dice) + 1, false, id, "A dart of light struck {actor}.");
            return;
        }
        if (dice.Roll(20) >= target.WithCurrentKit(town).SavingThrows.Magic)
        {
            Observe("DungeonReport", id, "{actor} resisted the spell.", target.Id);
            return;
        }
        if (spell == "Cause Light Wounds")
            Damage(target, HostileDamage.Roll(6, ref dice), true, id, "A wound opened on {actor}.");
        else if (spell == "Sleep")
        {
            effects.DisabledUntil[target.Id] = 3;
            Observe("DungeonReport", id, "{actor} fell asleep for two rounds.", target.Id);
        }
        else
        {
            effects.DefenceBonus = 2;
            Observe("DungeonReport", id, "The curse turned our blows aside.");
        }
    }

    private int StatueBlows(LivingStatue statue, StatueEffects effects, DungeonOpponent enemy,
        int round, int blows, Traveller[] targets, bool ambush = false)
    {
        var kind = statue.Subject.Attack;
        int attacks = 0;
        for (int i = 0; i < blows; i++)
        {
            int index = kind switch
            {
                StatueAttack.Archer or StatueAttack.Raven => targets.Length - 1,
                StatueAttack.Hound => Array.FindIndex(targets, t => t.Loot.Any(l => l.Id == enemy.Id + "-offering")),
                _ => i % targets.Length
            };
            var target = group.Members.FirstOrDefault(m => m.Id == targets[Math.Max(index, 0)].Id && m.Health.CanFight)
                ?? group.Members.FirstOrDefault(m => m.Health.CanFight);
            if (target == null) break;
            attacks++;
            int bonus = kind == StatueAttack.Guard && round == 1 ? 3 : 0;
            if (dice.Roll(20) + enemy.HitDice + bonus < 10 + Defence(target)) continue;
            if (kind != StatueAttack.Scream && target.Armour(town).StopsHit(ref dice)) continue;
            int die = kind == StatueAttack.Mimic ? QuarryWolfCombat.WeaponDamageDie(target, target.WithCurrentKit(town)) : enemy.DamageDie;
            int damage = Math.Max(1, HostileDamage.Roll(die, ref dice) + statue.DamageBonus);
            if ((kind == StatueAttack.Charge && round == 1) || (kind == StatueAttack.Executioner && target.Health.NeedsTreatment))
                damage += dice.Roll(4);
            if (statue.Enchantment == StatueEnchantment.Fire) damage += dice.Roll(4);
            if (kind == StatueAttack.Venom && dice.Roll(20) < target.WithCurrentKit(town).SavingThrows.Poison)
                damage += HostileDamage.Roll(6, ref dice);
            if (magic.Shields.Contains(target.Id) && --damage == 0) continue;
            Damage(target, damage, ambush && i == 0, enemy.Id, $"The {statue.Subject.Name} struck {{actor}} with its {statue.Subject.Weapon}.");
            if (kind is StatueAttack.Stair or StatueAttack.Grapple && group.Members.Any(m => m.Id == target.Id && m.Health.CanFight))
            {
                effects.DisabledUntil[target.Id] = round + 1;
                Observe("DungeonReport", enemy.Id, kind == StatueAttack.Stair ?
                    "The steps folded around {actor} for a round." : "The hands pinned {actor} for a round.", target.Id);
            }
        }
        return attacks;
    }

    private void StatueShatters(LivingStatue statue, DungeonOpponent enemy)
    {
        if (group.Members.FirstOrDefault(m => m.Health.CanFight) is not { } target) return;
        if (statue.Material.Splinters)
            Damage(target, dice.Roll(4), false, enemy.Id, "Splinters of obsidian cut {actor}.");
        if (group.Members.FirstOrDefault(m => m.Health.CanFight) is not { } survivor) return;
        if (statue.Subject.Attack == StatueAttack.Hollow)
            Damage(survivor, HostileDamage.Roll(6, ref dice), false, enemy.Id, "A little figure sprang from the broken shell and clawed {actor}.");
        if (statue.Subject.Attack == StatueAttack.Headless && !survivor.Armour(town).StopsHit(ref dice))
            Damage(survivor, dice.Roll(8), false, enemy.Id, "The knight struck {actor} once more as it fell.");
    }
}
