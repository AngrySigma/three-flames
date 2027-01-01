using System;
using System.Collections.Immutable;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using Tavern.Core.Town;

namespace Tavern.Core.Expeditions;

public sealed record DungeonFight(string Id, int Rounds, bool Won, bool Wandering, int WoundsRemaining)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CombatOpening? Opening { get; init; }
    public string? Approach { get; init; }
    public int? OpeningFeet { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int RangedDamage { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int EnemyAttacks { get; init; }
}
public sealed record DungeonEmbrace(string Id, string Captive, string? Helper, int HeldTurns, int? SharedDamage,
    int ReliefWounds, int CaptiveWounds, bool Set);
public sealed record DungeonNoiseCheck(int AfterTurn, string Location, string? Profile);

internal sealed partial class DungeonDelve
{
    private readonly ImmutableArray<DungeonFight>.Builder fights = ImmutableArray.CreateBuilder<DungeonFight>();
    private readonly ImmutableArray<DungeonEmbrace>.Builder embraces = ImmutableArray.CreateBuilder<DungeonEmbrace>();
    private readonly HashSet<string> brokenReliefs;
    private int fightNumber;
    private readonly Dictionary<string, int> asleepUntil = new();
    private readonly ImmutableArray<DungeonNoiseCheck>.Builder noiseTrace = ImmutableArray.CreateBuilder<DungeonNoiseCheck>();
    private string? wanderApproach;

    private int RollDice(int count, int faces)
    {
        int total = 0;
        for (int i = 0; i < count; i++) total += dice.Roll(faces);
        return total;
    }

    internal static Condition TakeDamage(Condition condition, int damage, bool direct)
    {
        int wounds = condition.Wounds - (direct ? damage : Math.Max(0, damage - condition.Stamina));
        return condition with
        {
            Stamina = direct ? condition.Stamina : Math.Max(0, condition.Stamina - damage),
            Wounds = wounds,
            Mobile = condition.Mobile && wounds > 0
        };
    }

    private void Damage(Traveller target, int damage, bool direct, string eventId, string prose)
    {
        var health = TakeDamage(target.Health, damage, direct);
        bool mortalPersona = health.Wounds == -4 && town.Applicant(target.Id)!.AuthoredPersona;
        if (mortalPersona) health = health with { Retired = true };
        var struck = target with { Health = health };
        group = group with { Members = group.Members.Replace(target, struck) };
        Observe("DungeonReport", eventId, prose, target.Id, value: damage);
        if (health.Wounds == 0)
            Observe("DungeonReport", eventId, "{actor} was conscious but could only crawl.", target.Id);
        if (health.Wounds == -4)
            Observe("DungeonReport", eventId, mortalPersona ? "{actor} was mortally wounded and needed rescue." :
                "{actor} was mortally wounded beyond help.", target.Id);
        if (health.Wounds > -4 || mortalPersona) return;
        group = group.ObserveDeath(tick, room, struck);
        trip = trip with { UsedSupplies = trip.UsedSupplies.AddRange(struck.Supplies) };
    }

    private SpellPreparation.CombatEffects magic = new();

    private int Defence(Traveller target)
    {
        var person = town.Progress(target.Id).Person;
        return (target.ShieldReadied || person.Role != FormationRole.MagicUser ? 1 : 0) +
            magic.Defence(target.Id) +
            (group.Members.Any(m => Devotion.Blessing(town, m.Id) == "Protection") ? 1 : 0);
    }

    private bool Fight(DungeonOpponent enemy, string identity, bool noisy = true, LivingStatue? statue = null, bool awardVictory = true,
        bool intercept = false, CombatOpening? encounterOpening = null)
    {
        // A regional watch returns by its own travel rules. A lone crawler
        // cannot win the encounter on the strength of a simultaneous last hit.
        bool CanContinue() => trip.Beneath == null ? Pace > 0 : group.Members.Any(m => m.Health.CanFight);
        var participants = group.Members.Select(m => m.Id).ToImmutableArray();
        var existing = enemy.Persistent ? opponents.GetValueOrDefault(enemy.Id) : null;
        if (existing?.Displaced == true) return true;
        int remaining = existing?.Remaining ?? enemy.Total;
        if (remaining <= 0) return true;
        int? opening = light > 0 ? enemy.OpeningFeet : null;
        int round = 0, rangedDamage = 0, enemyAttacks = 0;
        bool won = false;
        int sleeping = 0, wakeTurn = 0;
        var initial = group;
        var effects = new StatueEffects();
        int fight = ++fightNumber;
        var initiative = encounterOpening ?? CombatOpening.Roll(ref openingDice);
        Observe("DungeonReport", enemy.Id, "We faced " + enemy.Name + ". " + initiative.Account);
        if (opening is { } feet) Observe("DungeonReport", enemy.Id, "We faced it from about " + feet + " feet away before closing.");
        while (round++ < 15 && group.Members.FirstOrDefault(m => m.Health.Mobile) is { } lead)
        {
            if (round > 1 && statue?.Enchantment == StatueEnchantment.Regeneration && remaining < enemy.Wounds)
            {
                remaining++;
                ObserveOnce("DungeonReport", enemy.Id + "-mend", "The cracks began to heal.");
            }
            var openingGroup = group;
            int before = remaining;
            var fighting = effects.Fighters(group, round);
            bool ambush = round == 1 && initiative.Ambush;
            ImmutableArray<string> shooters = [];
            var oil = round == 1 && !ambush && statue?.MagicOnly != true ? ChooseOil(fighting) : null;
            if (oil != null) openingGroup = openingGroup with
                { Members = openingGroup.Members.RemoveAll(m => m.Id == oil.Actor) }; // already acted before the spell phase
            int afterRanged = ambush ? remaining : ShootOpponent(enemy, remaining, out shooters, fighting, statue, effects, oil);
            rangedDamage += remaining - afterRanged;
            remaining = afterRanged;
            if (remaining > 0)
            {
                int committed = enemy.Standing(remaining);
                // Both melee actions are committed before damage. Initiative decides
                // who leads the exchange, never whether a lethal hit cancels a blow.
                fighting = effects.Fighters(group, round);
                if (!ambush)
                    remaining = QuarryWolfCombat.StrikeOpponent(fighting, town, light > 0 || magic.Glowing(round),
                        remaining, ref dice, out _, enemy.Defence + effects.DefenceBonus - (magic.Glowing(round) ? 2 : 0),
                        enemy.Armour, shooters, statue, enemy, magic.Enlarged);
                if (statue != null)
                    enemyAttacks += StatueExchange(statue, effects, enemy, round, ambush);
                else enemyAttacks += EnemyBlows(enemy, committed, ambush, intercept && round == 1);
                if (remaining > 0 && !ambush && !effects.Fled)
                {
                    var casts = SpellPreparation.Combat(town, openingGroup, effects.Fighters(group, round), tick,
                        light > 0, enemy.Armour > 0 || statue?.MagicOnly == true, statue != null || enemy.SleepImmune,
                        enemy.HitDice, enemy.Standing(remaining), ref trip, ref dice, magic, round);
                    foreach (var cast in casts.Where(c => c.Effect != null))
                    {
                        magic.Apply(cast, town, group, round);
                        Observe("DungeonReport", enemy.Id, "{actor} cast " + cast.Effect + ".", cast.Caster);
                    }
                    foreach (var cast in casts.Where(c => c.Damage > 0))
                    {
                        Observe("DungeonReport", enemy.Id, "{actor} cast Magic Missile at " + enemy.Name + ".", cast.Caster, value: cast.Damage);
                        if (remaining > 0) remaining = enemy.AfterHit(remaining, cast.Damage);
                    }
                    // Put unwounded rear ranks to sleep first. The leading survivor keeps
                    // its exact wounds. Restore sleepers to the world after the exchange.
                    foreach (var cast in casts.Where(c => c.Duration > 0))
                    {
                        int count = Math.Min(enemy.Standing(remaining), cast.SleepCapacity);
                        Observe("DungeonReport", enemy.Id, "{actor} cast Sleep. " + (count > 0 ?
                            $"{count} fell asleep." : "No one fell asleep."), cast.Caster, value: cast.Duration);
                        if (count == 0) continue;
                        int pool = Math.Min(remaining, count * enemy.Endurance);
                        sleeping += pool;
                        remaining -= pool;
                        wakeTurn = Math.Max(wakeTurn, turns.Count + cast.Duration);
                    }
                }
                if (enemy.Count > 1 && enemy.Standing(remaining) < enemy.Standing(before))
                    Observe("DungeonReport", enemy.Id, $"Of the original {enemy.Count}, {enemy.Standing(remaining)} remained standing.");
            }
            if (remaining <= 0)
            {
                if (statue != null) StatueShatters(statue, enemy);
                won = true;
                break;
            }
            if (effects.Fled) break;
            int moraleThreshold = enemy.Count == 1 ? enemy.Wounds / 2 : enemy.Total / 2;
            won = before > moraleThreshold && remaining <= moraleThreshold &&
                RollDice(2, 6) > enemy.Morale;
            if (won || !CanContinue()) break;

            int ourDice = group.Members.Count(m => m.Health.CanFight && town.Applicant(m.Id)?.Role != FormationRole.Support);
            var assessment = RetreatAssessment.For(round, enemy.HitDice * enemy.Standing(remaining), group.Members.Where(m => m.Health.CanFight).ToImmutableArray(), false);
            var actions = assessment.Actions(town.Conversations, trip.Entry.DepartureTick);
            if (ourDice == 0 || Decide("DungeonFight:" + enemy.Id, actions) == "Retreat") break;
        }

        bool bypass = sleeping > 0 && won;
        remaining += sleeping;
        if (bypass) asleepUntil[enemy.Id] = wakeTurn;
        if (!enemy.CasualtyFlags.IsDefault)
            for (int i = 0; i < enemy.Count - enemy.Standing(remaining); i++)
                if (flags.Add(enemy.CasualtyFlags[i]))
                    ClaimVacatedPlace(enemy.CasualtyFlags[i]);
        won &= CanContinue();
        fights.Add(new(identity, Math.Min(15, round), won, resolvingWander, Math.Max(0, remaining))
            { Opening = initiative, Approach = wanderApproach, OpeningFeet = opening, RangedDamage = rangedDamage, EnemyAttacks = enemyAttacks });
        if (enemy.Persistent) opponents[enemy.Id] = new(enemy.Id, Math.Max(0, remaining), won && remaining > 0 && !bypass);
        if (bypass)
            Observe("DungeonReport", enemy.Id, "We slipped past while they slept.");
        else if (won)
        {
            Observe("DungeonReport", enemy.Id, "We overcame " + enemy.Name + ".");
            if (awardVictory)
                group = group with { Log = group.Log.SetItem(group.Log.Length - 1,
                    group.Log[^1] with { DefeatedHitDice = enemy.HitDice }) };
            if (awardVictory) group = group with { Victories = group.Victories.Add(new(site.Id + ":" + identity + ":" +
                trip.Entry.DepartureTick + ":" + fight, participants, [.. Enumerable.Repeat(enemy.HitDice, enemy.Count)])) };
        }
        else if (trip.Beneath == null || group.Members.Any(m => m.Health.Mobile))
        {
            Observe("DungeonReport", enemy.Id, "We pulled back from " + enemy.Name + ".");
            if (!enemy.StaysAtEncounter)
            {
                goingHome = true;
                walkingInterrupted = true;
            }
        }

        magic = new();
        if (group.Members.Any(m => initial.Members.Any(a => a.Id == m.Id && m.Health.Wounds < a.Health.Wounds)))
            TendWounds();
        if (noisy) NoiseCheck();
        if (statue?.Subject.Attack == StatueAttack.Goose) NoiseCheck();
        return won;
    }

    // A fallen diner cannot issue orders or hand out a second prize. Leave
    // unclaimed silver at the original place, never in the doorway fight.
    private void ClaimVacatedPlace(string casualty)
    {
        var seat = casualty switch
        {
            "ktt-lucan-fallen" => ("Lucan", "ktt-staged-bout-opened", "ktt-hall-wager"),
            "ktt-aelia-fallen" => ("Aelia", "ktt-sing-verse-opened", "ktt-hall-pins"),
            "ktt-gaius-fallen" => ("Gaius", "ktt-guest-chair-opened", "ktt-hall-gifts"),
            "ktt-paulla-fallen" => ("Paulla", "", ""),
            _ => default
        };
        if (seat.Item1 == null) return;
        Observe("DungeonReport", casualty, $"{seat.Item1} crumbled beside the table.");
        if (objects.TryGetValue(seat.Item3, out var item) && flags.Add(seat.Item2) && item.Claim == null)
            objects[item.Id] = item with { Exposed = true, Bound = false };
    }

    // One shared attack roll. Identical attackers contribute equally. Front-rank
    // targets stay fixed until the next round, including on simultaneous kills.
    private int EnemyBlows(DungeonOpponent enemy, int committed, bool ambush, bool intercept)
    {
        var front = group.Members.Where(m => m.Health.CanFight).Take(enemy.Count == 1 ? 1 : 2).ToArray();
        if (front.Length == 0) return 0;
        int attack = dice.Roll(20) + committed * enemy.HitDice;
        for (int i = 0; i < committed; i++, attack -= enemy.HitDice)
        {
            if (intercept && i == 0)
            {
                Observe("DungeonReport", enemy.Id, "The first bite closed on the folds wrapped round {actor}’s arm.", front[0].Id);
                continue;
            }
            var target = group.Members.FirstOrDefault(m => m.Id == front[i % front.Length].Id && m.Health.CanFight)
                ?? group.Members.FirstOrDefault(m => m.Health.CanFight && front.Any(f => f.Id == m.Id));
            if (target == null || attack < 10 + Defence(target)) break;
            if (trip.Beneath != null && target.ShieldReadied && dice.Roll(6) == 1) continue;
            if (target.Armour(town).StopsHit(ref dice)) continue;
            int damage = HostileDamage.Roll(enemy.DamageDie, ref dice) - (magic.Shields.Contains(target.Id) ? 1 : 0);
            if (damage > 0) Damage(target, damage, ambush && i == 0, enemy.Id, "{actor} was struck.");
        }
        return committed;
    }

    private bool regionalSpareRefill;
    private sealed record OilThrow(string Actor, string Flask);

    private OilThrow? ChooseOil(TravelGroup fighting)
    {
        if (light <= 0 || lightSource == null || PlaytestEconomy.SupplyKind(lightSource) is not ("torch" or "lantern"))
            return null;
        var flasks = group.Members.SelectMany(m => m.Supplies)
            .Where(id => PlaytestEconomy.SupplyKind(id) == "lamp-oil").ToArray();
        if (flasks.Length == 0) return null;
        var thrower = fighting.Members.Where(m => m.Health.CanFight)
            .Select(m => m.WithCurrentKit(town)).Where(p => p.Role != FormationRole.Support)
            .OrderByDescending(p => p.BallisticSkill).FirstOrDefault();
        if (thrower == null) return null;
        bool lantern = group.FindSupply("lantern") != null;
        bool last = lantern && flasks.Length == 1;
        if (lantern && !(trip.Beneath != null ? regionalSpareRefill : CanSpareRefill(last))) return null;
        string action = Decide("DungeonFight:oil", [new("Save", 6, []),
            new("ThrowOil", 2, last ? [new("LastRefill", -1)] : [])]);
        return action == "ThrowOil" ? new(thrower.Id, flasks[0]) : null;
    }

    private bool CanSpareRefill(bool last)
    {
        // Use the ordinary loaded forecast, including the distance already walked and rest stops.
        int pace = LoadedPace;
        if (pace <= 0) return false;
        int home = Route(site.Approach.To, room, pace, added: true).Turns;
        if (home >= 1000) return !last;
        if (walking != null)
        {
            var passage = site.Edges.Single(e => e.Id == walking);
            if (passage.OneWay || !FitsProjected(passage, true, false)) return !last;
            home += DivideUp(walkingFeet, MovementSpeed(passage, pace, false));
        }
        return LightRemaining - LightReserve.FlaskTurns >= home + (activeTurns + home - 1) / 5;
    }

    private int ShootOpponent(DungeonOpponent enemy, int remaining, out ImmutableArray<string> acted,
        TravelGroup fighting, LivingStatue? statue, StatueEffects effects, OilThrow? oil)
    {
        acted = [];
        if (light == 0 || statue?.MagicOnly == true) return remaining;
        var shooters = fighting.Members.Where(m => m.Health.CanFight).Select(m => (Member: m, Person: m.WithCurrentKit(town)))
            .Select(m => (m.Member.Id, m.Person.BallisticSkill, Weapon: m.Person.Equipped.FirstOrDefault(i => i.Name is "Longbow" or "Sling")))
            .Where(m => m.Weapon != null || m.Id == oil?.Actor)
            .Select(m => (m.Id, Bonus: 1 + m.BallisticSkill, Sling: m.Id != oil?.Actor && m.Weapon?.Name == "Sling")).ToList();
        if (shooters.Count == 0) return remaining;
        acted = shooters.Select(s => s.Id).ToImmutableArray();
        int release = group.Log.Length;
        if (oil != null)
        {
            group = ExpeditionTravel.UseSupply(group, oil.Flask, tick, walking ?? room, "DungeonReport");
            trip = trip with { UsedSupplies = trip.UsedSupplies.Add(oil.Flask) };
            ReportOil("{actor} threw a flask of burning oil. It shattered wide of the mark.");
        }
        int attack = dice.Roll(20) + shooters.Sum(s => s.Bonus);
        while (shooters.Count > 0 && attack >= 12 + effects.DefenceBonus && remaining > 0)
        {
            int ticket = shooters.Count == 1 ? 1 : dice.Roll(shooters.Sum(s => s.Bonus));
            int index = 0;
            while ((ticket -= shooters[index].Bonus) > 0) index++;
            var shooter = shooters[index];
            shooters.RemoveAt(index);
            attack -= shooter.Bonus;
            int armour = enemy.Armour;
            bool burning = shooter.Id == oil?.Actor;
            if (armour > 0 && SkillPass(dice.Roll(6), armour))
            {
                if (burning) ReportOil("{actor} threw a flask of burning oil. The flames licked harmlessly over the armour.");
                continue;
            }
            int damage = dice.Roll(burning ? 4 : 8);
            if (shooter.Sling) damage = Math.Min(damage, dice.Roll(8));
            if (statue?.Reflects == true && !effects.Reflected)
            {
                effects.Reflected = true;
                if (burning) ReportOil("{actor} threw a flask of burning oil. It flew straight back.");
                Damage(group.Members.First(m => m.Id == shooter.Id), damage, false, enemy.Id,
                    "The missile flew back and struck {actor}.");
                continue;
            }
            int after = enemy.AfterHit(remaining, damage);
            if (burning) ReportOil("{actor} threw a flask of burning oil. The flames scorched " + enemy.Name + ".", remaining - after);
            else Observe("DungeonReport", enemy.Id, "{actor} struck with a missile.", shooter.Id, value: damage);
            remaining = after;
        }
        return Math.Max(0, remaining);

        void ReportOil(string text, int damage = 0)
        {
            var result = group.Log[release] with { Actor = oil!.Actor, DungeonText = text, Value = damage };
            group = group with { Log = group.Log.SetItem(release, result) };
        }
    }

    private void NoiseCheck()
    {
        if (resolvingWander || Pace == 0) return;
        string? profile = walking == null ? site.Rooms.First(r => r.Id == room).Wandering : walkingProfile;
        noiseTrace.Add(new(turns.Count, walking ?? room, profile));
        Wander(profile);
    }

    private void Embrace(string id, bool journalAccessible)
    {
        if (approaching is { } edge && HasDecoy(edge.Id)) return;
        string reliefLocation = approaching?.From ?? room;
        if (brokenReliefs.Contains(id) || FindRemains(reliefLocation, "relief").Any() ||
            (!trip.DungeonRemains.IsDefault && trip.DungeonRemains.Any(r => r.Kind == "relief" && r.Room == reliefLocation)) ||
            group.Members.FirstOrDefault(m => m.Health.Mobile) is not { } target ||
            dice.Roll(20) + 2 < 10 + Defence(target)) return;
        string captive = target.Id;
        int relief = 6;
        Observe("DungeonReport", id, "The stone arm caught {actor}.", target.Id);
        for (int held = 1; held <= 3; held++)
        {
            if (group.Members.FirstOrDefault(m => m.Id == captive) is not { } current) return;
            target = current;
            var companion = group.Members.FirstOrDefault(m => m.Id != captive && m.Health.Mobile &&
                town.Progress(m.Id).Person.Role != FormationRole.Support);
            var options = ImmutableArray.CreateBuilder<Tavern.Core.Simulation.WeightedAction>();
            options.Add(target.Health.Mobile ? new("wrestle", 6, []) : new("held", 1, []));
            if (companion != null)
                options.Add(new("rescue-blow", 3, held == 3 ? [new("LastHeldTurn", 4)] : []));
            string choice = Decide("DungeonEmbrace:" + id, options.ToImmutable(), companion?.Id);
            BeforeTurn(emergency: true);
            EndTurn("embrace-" + choice, room, site.Rooms.First(r => r.Id == room).Wandering);
            if (group.Members.FirstOrDefault(m => m.Id == captive) is not { } stillHeld) return;
            target = stillHeld;

            if (choice == "rescue-blow" && companion != null &&
                group.Members.FirstOrDefault(m => m.Id == companion.Id && m.Health.Mobile) is { } helper)
            {
                int damage = dice.Roll(QuarryWolfCombat.WeaponDamageDie(helper, helper.WithCurrentKit(town)));
                relief -= damage;
                brokenReliefs.Add(id);
                int wounds = TakeDamage(target.Health, damage, false).Wounds;
                Damage(target, damage, false, id, "The blow that broke the stone arms also struck {actor}.");
                embraces.Add(new(id, target.Id, companion.Id, held, damage, relief, wounds, false));
                if (wounds <= 0) goingHome = true;
                return;
            }
            int chance = Math.Max(0, 2 + town.Progress(target.Id).Person.StrengthModifier);
            if (choice == "wrestle" && target.Health.Mobile && SkillPass(dice.Roll(6), chance))
            {
                Observe("DungeonReport", id, "{actor} slipped out of the stone arm.", target.Id);
                embraces.Add(new(id, target.Id, null, held, null, relief, target.Health.Wounds, false));
                return;
            }
        }

        Observe("DungeonReport", id, "The stone set around {actor}.", target.Id);
        embraces.Add(new(id, target.Id, null, 3, null, relief, target.Health.Wounds, true));
        LeaveRemains(target, reliefLocation, journalAccessible);
        goingHome = true;
    }
}
