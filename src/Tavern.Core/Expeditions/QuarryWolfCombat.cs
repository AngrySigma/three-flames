using System;
using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Simulation;
using Tavern.Core.Town;
using static Tavern.Core.Expeditions.QuarryDelve;

namespace Tavern.Core.Expeditions;

internal static class QuarryWolfCombat
{
    private const int WolfHitDice = 2, WolfWounds = 8, WolfMorale = 7;

    internal static TravelGroup Resolve(TravelGroup group, TownState town, int tick, bool light, bool sideGroup,
        ref Expedition trip, ref Dice dice, out bool cleared)
    {
        cleared = false;
        group = group.Observe(tick, "WolfAmbush", Fork);
        int startingFighters = group.Members.Count(m => CanFight(m, town));
        var magic = new SpellPreparation.CombatEffects();
        int lost = 0, wolfWounds = WolfWounds;
        for (int round = 1; ; round++)
        {
            bool asleep = false;
            var before = group.Members;
            int previousWolfWounds = wolfWounds;
            if (round == 1)
            {
                group = Bite(group, group.Members[0], town, tick, surprise: true, ref dice, magic);
            }
            else
            {
                // Both sides use their positions at the start of the melee exchange.
                var opening = group;
                wolfWounds = StrikeOpponent(group, town, light || magic.Glowing(round), wolfWounds, ref dice,
                    out var attacks, defence: magic.Glowing(round) ? -2 : 0, enlarged: magic.Enlarged);
                group = Bite(group, group.Members.First(m => m.Health.Mobile), town, tick, surprise: false, ref dice, magic);
                for (int i = 0; i < attacks.Length; i++)
                    group = group.Observe(tick, wolfWounds <= 0 && i == attacks.Length - 1 ? "WolfSlain" : "WolfWounded",
                        Fork, attacks[i]);
                if (wolfWounds > 0)
                {
                    var casts = SpellPreparation.Combat(town, opening, group, tick, light, false, false, WolfHitDice, 1,
                        ref trip, ref dice, magic, round);
                    wolfWounds -= casts.Sum(c => c.Damage);
                    asleep = wolfWounds > 0 && casts.Any(c => c.SleepCapacity > 0);
                    foreach (var cast in casts.Where(c => c.Effect != null))
                    {
                        magic.Apply(cast, town, group, round);
                        group = group with { Log = group.Log.Add(new(tick, "DungeonReport", Fork, cast.Caster,
                            Subject: "wolf") { DungeonText = "{actor} cast " + cast.Effect + "." }) };
                    }
                    foreach (var cast in casts.Where(c => c.Effect == null))
                        group = group.Observe(tick, cast.Damage > 0 ? "CastWolfMissile" :
                            asleep ? "WolfAsleep" : "SleepFailed", Fork, cast.Caster,
                            value: cast.Damage > 0 ? cast.Damage : cast.Duration);
                }
            }
            foreach (var casualty in group.Members.Where(m => m.Health.Wounds <= -4))
            {
                group = group.ObserveDeath(tick, Fork, casualty);
                trip = trip with { UsedSupplies = trip.UsedSupplies.AddRange(casualty.Supplies) };
            }

            if (asleep)
            {
                cleared = true;
                return group;
            }
            var fighters = group.Members.Where(m => CanFight(m, town)).ToImmutableArray();
            if (wolfWounds <= 0 || (previousWolfWounds > WolfWounds / 2 && wolfWounds <= WolfWounds / 2 &&
                dice.Roll(6) + dice.Roll(6) > WolfMorale))
            {
                if (wolfWounds > 0) group = group.Observe(tick, "WolfBroke", Fork);
                cleared = group.Members.Any(m => m.Health.Mobile);
                if (!cleared) return group with { Activity = Activity.Stranded };
                return group with { Victories = group.Victories.Add(new("den-wolf", group.Members.Select(m => m.Id).ToImmutableArray(), [WolfHitDice])) };
            }
            if (group.Members.All(m => !m.Health.Mobile))
                return group with { Activity = Activity.Stranded };

            int currentLosses = startingFighters - fighters.Length;
            int lossChecks = LossChecks(currentLosses, startingFighters) - LossChecks(lost, startingFighters);
            lost = currentLosses;
            var fleeing = FailingMorale(fighters, before, lossChecks, town, ref dice);
            var staying = fighters.RemoveRange(fleeing);
            if (staying.IsEmpty)
            {
                // With no one left to fight, the fleeing members take the main route
                // together under the same casualty-carrying order as a party retreat.
                if (fleeing.IsEmpty) group = group.Observe(tick, "CoordinatedBreakaway", Fork);
                foreach (var runner in fleeing) group = group.Observe(tick, "FledAtRoundStart", Fork, runner.Id);
                return Withdraw(group, town, tick, fleeing.Length == 1 ? fleeing[0].Id : null, ref trip, ref dice, coordinated: fleeing.IsEmpty);
            }

            if (sideGroup)
            {
                fleeing = [];
                staying = fighters;
            }
            bool companionFled = !fleeing.IsEmpty || (!sideGroup && (trip.Fugitive != null || trip.SecondFugitive != null));
            var assessment = RetreatAssessment.For(round, WolfHitDice, staying, companionFled);
            var choice = Expedition.Decide(ref trip, tick, "WolfRetreat", null, assessment.Actions(town.Conversations, trip.Entry.DepartureTick), ref dice, assessment);

            // The surprise round's end is the party's first chance to act.
            // Declare all flight before anyone rolls an action in the next round.
            if (!fleeing.IsEmpty)
            {
                foreach (var runner in fleeing) group = group.Observe(tick, "FledAtRoundStart", Fork, runner.Id);
                var side = group with { Members = fleeing };
                side = Escape(side, tick, CarryPace(side, town, out _),
                    fleeing.Length == 1 ? fleeing[0].Id : null, ref trip, ref dice);
                if (trip.Fugitive == null || trip.Fugitive.SurfaceExit == side.SurfaceExit)
                    trip = trip with { Fugitive = JoinAtExit(trip.Fugitive, side, tick) };
                else
                    trip = trip with { SecondFugitive = JoinAtExit(trip.SecondFugitive, side, tick) };
                group = group with { Members = group.Members.RemoveRange(fleeing) };
            }
            if (choice.Action == "Retreat")
                return Withdraw(group.Observe(tick, "CoordinatedBreakaway", Fork), town, tick, null, ref trip, ref dice, coordinated: true);
            if (round == 1) group = group.Observe(tick, "HeldGround", Fork);
        }
    }

    private static TravelGroup JoinAtExit(TravelGroup? earlier, TravelGroup later, int tick)
    {
        if (earlier == null) return later;
        foreach (var runner in later.Members)
            earlier = earlier.Observe(tick, "RejoinedFugitives", earlier.SurfaceExit, runner.Id);
        return earlier with { Members = earlier.Members.AddRange(later.Members) };
    }

    private static bool CanFight(Traveller member, TownState town) => member.Health.CanFight &&
        town.Applicant(member.Id)!.Role != FormationRole.Support;

    private static int LossChecks(int lost, int starting) => starting == 0 ? 0
        : (lost * 2 >= starting ? 1 : 0) + (lost * 4 >= starting * 3 ? 1 : 0);

    private static ImmutableArray<Traveller> FailingMorale(ImmutableArray<Traveller> fighters,
        ImmutableArray<Traveller> before, int lossChecks, TownState town, ref Dice dice)
    {
        var fleeing = ImmutableArray.CreateBuilder<Traveller>();
        foreach (var fighter in fighters)
        {
            int checks = lossChecks;
            var old = before.First(m => m.Id == fighter.Id).Health;
            if (old.Wounds * 2 > old.MaxWounds && fighter.Health.Wounds * 2 <= old.MaxWounds) checks++;
            bool failed = false;
            for (int i = 0; i < checks; i++)
                failed |= dice.Roll(6) + dice.Roll(6) > town.Negotiations[fighter.Id].BaseMorale;
            if (failed) fleeing.Add(fighter);
        }
        return fleeing.ToImmutable();
    }

    private static TravelGroup Bite(TravelGroup group, Traveller target, TownState town, int tick, bool surprise, ref Dice dice,
        SpellPreparation.CombatEffects magic)
    {
        var defender = target.WithCurrentKit(town);
        int protection = defender.Role == FormationRole.MagicUser ? 10 : 11;
        protection += magic.Defence(target.Id);
        if (dice.Roll(20) + WolfHitDice < protection ||
            (defender.Kind == HireKind.Infantry && dice.Roll(6) == 1) ||
            target.Armour(town).StopsHit(ref dice))
            return surprise ? group.Observe(tick, "BiteAvoided", Fork, target.Id) : group;
        int damage = dice.Roll(8) - (magic.Shields.Contains(target.Id) ? 1 : 0);
        if (damage == 0) return group;
        var health = target.Health;
        int wounds = health.Wounds - (surprise ? damage : Math.Max(0, damage - health.Stamina));
        var bitten = target with { Health = health with { Wounds = wounds,
            Stamina = Math.Max(0, health.Stamina - damage), Mobile = wounds > 0 } };
        return group.Observe(tick, "WolfBite", Fork, target.Id, value: wounds) with
            { Members = group.Members.Replace(target, bitten) };
    }

    internal static int WeaponDamageDie(Traveller member, Adventurer person)
    {
        var weapon = member.ReadiedSwordId != null ? MeleeWeapon.Sword :
            person.Equipped.Select(i => i.MeleeWeapon).FirstOrDefault(w => w != MeleeWeapon.None);
        return weapon switch { MeleeWeapon.Polearm => 10, MeleeWeapon.Sword => 8, MeleeWeapon.Mace => 6, _ => 4 };
    }

    internal static int StrikeOpponent(TravelGroup group, TownState town, bool light, int wounds, ref Dice dice,
        out ImmutableArray<string> attacks, int defence = 0, int armour = 0, ImmutableArray<string> alreadyActed = default,
        LivingStatue? statue = null, DungeonOpponent? groupTarget = null, string? enlarged = null)
    {
        var allies = group.Members.Where(m => CanFight(m, town) &&
            (statue?.MagicOnly != true || m.ReadiedSwordId != null) &&
            (alreadyActed.IsDefault || !alreadyActed.Contains(m.Id))).Select(m =>
        {
            var person = m.WithCurrentKit(town);
            return (m.Id, Bonus: 1 + person.WeaponSkill, Die: WeaponDamageDie(m, person),
                Blunt: m.ReadiedSwordId == null && person.Equipped.FirstOrDefault(i => i.MeleeWeapon != MeleeWeapon.None)?.MeleeWeapon == MeleeWeapon.Mace);
        }).ToList();
        if (allies.Count == 0) { attacks = []; return wounds; }
        int attack = dice.Roll(20) + allies.Sum(a => a.Bonus) - (light ? 0 : 4);
        var hits = ImmutableArray.CreateBuilder<string>();
        while (allies.Count > 0 && attack >= 10 + defence && wounds > 0)
        {
            int ticket = allies.Count == 1 ? 1 : dice.Roll(allies.Sum(a => a.Bonus));
            int index = 0;
            while ((ticket -= allies[index].Bonus) > 0) index++;
            var attacker = allies[index];
            allies.RemoveAt(index);
            attack -= attacker.Bonus;
            int damage = dice.Roll(attacker.Die);
            if (attacker.Id == enlarged) damage += 2;
            if (statue?.MaterialRoll is 5 or 6 && attacker.Blunt) damage *= 2;
            if (armour == 0 || dice.Roll(6) > armour)
                wounds = groupTarget?.AfterHit(wounds, damage) ?? wounds - damage;
            hits.Add(attacker.Id);
        }
        attacks = hits.ToImmutable();
        return wounds;
    }
}
