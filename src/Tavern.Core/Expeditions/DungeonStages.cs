using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Simulation;
using Tavern.Core.Town;

namespace Tavern.Core.Expeditions;

internal sealed partial class DungeonDelve
{
    private bool Available(string id, string at)
    {
        var item = objects[id];
        return item.Room == at && item.Exposed && !item.Bound && !item.Claim.HasValue &&
            (town.DungeonProp(id) != null || localClaims.Contains(id) || tryRecover(id, claim: false));
    }

    private bool Knows(string cue) => priorCues.Contains(cue) || witnessed.Contains(cue) ||
        cue == "ktt-service-reply-cue" && (priorCues.Contains("ktt-stolen-reply") || witnessed.Contains("ktt-stolen-reply"));

    private bool Meets(DungeonRequirement? requirement)
    {
        if (requirement == null) return true;
        if (!requirement.Set.All(flags.Contains) || requirement.Clear.Any(flags.Contains) ||
            requirement.AtRoom != null && requirement.AtRoom != room ||
            requirement.Watch != null && requirement.Watch != new TownClock(tick - 1).Watch.ToString().ToLowerInvariant() ||
            requirement.KnownCue is { } cue && !Knows(cue) ||
            requirement.LocalObject is { } local && !Available(local, room) ||
            requirement.CaptiveTask is { } task && SearchCaptive()?.Task != task ||
            requirement.NoCaptive && SearchCaptive() != null)
            return false;
        return PartyMeets(town, group, requirement);
    }

    internal static bool PartyMeets(TownState town, TravelGroup group, DungeonRequirement requirement)
    {
        var mobile = group.Members.Where(m => m.Health.Mobile && !m.Health.Retired);
        return (requirement.MinMobile == 0 || mobile.Count() >= requirement.MinMobile) &&
            (requirement.CharacterClass == null || mobile.Any(m => town.Progress(m.Id).Person.Class == requirement.CharacterClass)) &&
            (requirement.Item == null || mobile.Any(m => m.Supplies.Any(s => s == requirement.Item ||
                PlaytestEconomy.SupplyKind(s) == requirement.Item) || m.Loot.Any(i => i.Id == requirement.Item))) &&
            !MatchEquipment(town, group, requirement.Equipment).IsDefault;
    }

    // Called only on an actual crossing, never while scoring options or planning a route.
    private bool MakesContact(DungeonTrigger trigger, bool lit)
    {
        if (lit && trigger.DarkOnly || !CanTrigger(trigger)) return false;
        if (trigger.Contact is { } contact) return contact.Meets(lit, ref contactDice);
        // Earlier review packs used a numeric field on the fox and laundry gap.
        return trigger.DarkContactInSix == 0 || (trigger.DarkOnly ? DungeonContact.Hazard : DungeonContact.Creature)
            .Meets(lit, ref contactDice);
    }

    private readonly HashSet<string> darkDiscoveries = new(StringComparer.Ordinal);

    private bool CanTrigger(DungeonTrigger trigger) =>
        (trigger.Activation != "optional" || trigger.Contact == null || light > 0 || darkDiscoveries.Contains(trigger.Id)) &&
        (!trigger.RequiresLight || light > 0 || UsesGuardedActions(trigger) && LightRemaining > 0) &&
        Meets(trigger.Requires) &&
        (!attempts.TryGetValue(trigger.Id, out int turn) || trigger.Repeatable && turn < turns.Count) &&
        // An alternate opening can work even if the ordinary stage requires sight.
        // Fixed tasks such as a rescue still require an available response.
        (trigger.Contact?.Reactions != null ||
            HasResponse(site.Stages.First(s => s.Id == (light == 0 ? trigger.Contact?.DarkStage ?? trigger.Stage : trigger.Stage))));

    private bool HasResponse(DungeonStage stage) => stage.Options.Any(CanChoose) ||
        KnockTarget(stage) != null && SpellPreparation.Caster(town, group, SpellPreparation.Knock, tick, trip) != null;

    private bool CanChoose(DungeonOption option) => Meets(option.Requires) &&
        (option.Id is not ("rf-unseal" or "rf-draw-pin") || CanUnseal &&
            (option.Id != "rf-draw-pin" || flags.Contains("rf-cap-off"))) &&
        (!option.RequiresLight || CanLightAndUse(option)) &&
        (option.Spell == null || light > 0 && SpellPreparation.Caster(town, group, option.Spell, tick, trip) != null);

    private bool CanLightAndUse(DungeonOption option)
    {
        if (light > 0) return true;
        if (LightRemaining == 0) return false;
        // EnsureLight pours a flask before attempting the action. Match the
        // remaining kit without spending anything while scoring alternatives.
        if (option.Requires is not { Equipment.IsDefault: false } rule ||
            group.FindSupply("lantern") == null || group.FindSupply("lamp-oil") is not { } oil) return true;
        var carrier = group.Members.First(m => m.Supplies.Contains(oil));
        var after = carrier with { Supplies = carrier.Supplies.Remove(oil) };
        return PartyMeets(town, group with { Members = group.Members.Replace(carrier, after) }, rule);
    }

    private static bool Guarded(DungeonOption option) =>
        option.Spell != null || !option.QuickWith.IsDefault || option.RequiresLight ||
        option.Requires is { Equipment.IsDefault: false } or { MinMobile: > 0 } ||
        option.Check?.Kind is "tinkering" or "climb" or "architecture" or "doors" or "sleight-of-hand";

    private bool UsesGuardedActions(DungeonTrigger trigger) =>
        trigger.Requires is { Equipment.IsDefault: false } ||
        site.Stages.First(s => s.Id == trigger.Stage).Options.Any(o => Guarded(o) &&
            (o.Spell == null || SpellPreparation.Caster(town, group, o.Spell, tick, trip) != null));

    // A faster tool changes the duration of this ticket, never its probability.
    private int ActionTurns(DungeonOption option) =>
        !option.QuickWith.IsDefault && !MatchEquipment(option.QuickWith).IsDefault ? 0 : option.Turns;

    private int StageForecastTurns(string triggerId)
    {
        var trigger = site.Triggers.First(t => t.Id == triggerId);
        if (!UsesGuardedActions(trigger)) return 1;
        var stage = site.Stages.First(s => s.Id == trigger.Stage);
        // A contacted grille with no physical method is actionable only by Knock.
        return stage.Options.Where(CanChoose).Select(ActionTurns).DefaultIfEmpty(KnockTarget(stage) == null ? 1 : 0).Max();
    }

    private bool Trigger(DungeonTrigger trigger, bool litArrival = false)
    {
        attempts[trigger.Id] = turns.Count;
        if (trigger.RequiresLight && UsesGuardedActions(trigger))
        {
            EnsureLight();
            if (!Meets(trigger.Requires))
            {
                attempts.Remove(trigger.Id);
                return false;
            }
        }
        Witness(trigger.Cue);
        string stage = trigger.Contact?.Opening(trigger.Stage, litArrival || light > 0, ref contactDice) ?? trigger.Stage;
        bool completed = ResolveStages(stage);
        if (!completed) attempts.Remove(trigger.Id);
        return completed;
    }

    private WeightedAction StageChoice(DungeonOption option, bool alternatives)
    {
        var intent = new WeightedAction(option.Id, option.Weight, Preference(option.Purpose));
        if (!alternatives || option.Check is not { Kind: "combat", Subject: { } id }) return intent;
        var enemy = site.Opponents.First(o => o.Id == id);
        int pressure = enemy.Standing(opponents.GetValueOrDefault(id)?.Remaining ?? enemy.Total) * enemy.HitDice;
        var assessment = RetreatAssessment.For(1, pressure, [.. group.Members.Where(m =>
            m.Health.CanFight && town.Applicant(m.Id)?.Role != FormationRole.Support)], false);
        if (pressure > assessment.PartyHitDice)
            intent = Discourage(intent, "Outmatched", 2);
        if (assessment.Fighters.Any(f => f.WoundedOrExhausted))
            intent = Discourage(intent, "HurtCompanions", 1);
        if (trip.SearchTarget != null) intent = Discourage(intent, "RescueFirst", 2);
        return intent;
    }

    private bool resolvingWander;
    private bool ResolveStages(string? id)
    {
        bool deferredRest = false;
        while (id != null && Pace > 0)
        {
            var stage = site.Stages.First(s => s.Id == id);
            Inspect(stage);
            var options = stage.Options.Where(CanChoose).ToArray();
            if (TryKnock(stage, options)) return true;
            if (options.Length == 0) return true;
            var choices = options.Select(o => StageChoice(o, options.Length > 1)).ToImmutableArray();
            if (!choices.Any(o => o.AdjustedWeight > 0)) return true;
            string selected = Decide("DungeonStage:" + id, choices);
            var option = options.First(o => o.Id == selected);
            string at = room;
            bool returning = goingHome;
            string? profile = resolvingWander ? null : site.Rooms.First(r => r.Id == room).Wandering;
            bool guarded = Guarded(option);
            int duration = ActionTurns(option);
            if (duration == 0 && option.RequiresLight) EnsureLight();
            for (int i = 0; i < duration; i++)
            {
                BeforeTurn(deferredRest || option.Emergency);
                if (room != at || Pace == 0 || !returning && goingHome) return !guarded;
                if (guarded && (!Meets(option.Requires) || (option.RequiresLight || option.Spell != null) && light == 0))
                    return false;
                EndTurn(option.Id, room, profile);
                if (room != at || Pace == 0 || !returning && goingHome) return !guarded;
            }
            var consumption = MatchEquipment(option.Requires);
            if (guarded && (!Meets(option.Requires) || consumption.IsDefault ||
                option.RequiresLight && duration == 0 && light == 0)) return false;
            if (option.Spell is { } spell)
            {
                // The last lit turn counts, even when it consumes the light.
                if (duration == 0 && light == 0 || SpellPreparation.TryCast(town, group, spell, tick, new("Opportunity", 1),
                    false, ref trip, ref dice) is not { } caster) return false;
                Observe("DungeonReport", option.Id, "{actor} cast " + spell + ".", caster);
            }
            foreach (string supply in consumption)
            {
                group = ExpeditionTravel.UseSupply(group, supply, tick, room);
                trip = trip with { UsedSupplies = trip.UsedSupplies.Add(supply) };
                if (supply == lightSource)
                {
                    light = 0;
                    lightSource = null;
                }
            }
            var outcome = option.Result;
            if (option.Check is { } check)
            {
                var (passed, natural) = ResolveCheck(check, option.Requires, option.Id);
                // Sleeping opponents allow passage, without granting a kill, permanent
                // clearance, casualties, or a report that they left their post.
                if (check is { Kind: "combat", Subject: { } enemy } && asleepUntil.GetValueOrDefault(enemy) > turns.Count)
                {
                    if (approaching?.GateFrom(room) is { } gate &&
                        option.Result.Effects.Any(e => e.Kind == "set-flag" && e.Id == gate))
                        unguardedUntil[gate] = asleepUntil[enemy];
                    return true;
                }
                outcome = natural == 6 && option.OnNaturalSix != null ? option.OnNaturalSix :
                    passed ? option.Result : option.Failure!;
            }
            foreach (var effect in outcome.Effects) Apply(effect, option.Id);
            if (room != at || !returning && goingHome) return true;
            deferredRest |= option.Emergency;
            id = outcome.Next;
        }
        return true;
    }

    private (bool Passed, int Roll) ResolveCheck(DungeonCheck check, DungeonRequirement? requirement, string? action = null)
    {
        if (check.Kind == "combat")
        {
            if (asleepUntil.GetValueOrDefault(check.Subject!) > turns.Count) return (true, 0);
            bool won = Fight(site.Opponents.First(o => o.Id == check.Subject), check.Subject!, check.Noisy, intercept: check.Intercept);
            return (won, 0);
        }

        return ResolveFieldCheck(town, group, check, requirement, ref dice, BlessCheck, action);
    }

    internal static (bool Passed, int Roll) ResolveFieldCheck(TownState town, TravelGroup group,
        DungeonCheck check, DungeonRequirement? requirement, ref Dice dice,
        Func<string, int, int>? bless = null, string? action = null)
    {
        int Adjust(string id, int chance) => bless?.Invoke(id, chance) ?? chance;
        if (check.Kind == "chance")
        {
            int face = dice.Roll(6);
            return (face <= check.Chance, face);
        }
        SpecialistSkill? specialistSkill = check.Kind switch
        {
            "tinkering" => SpecialistSkill.Tinkering,
            "climb" => SpecialistSkill.Climb,
            "architecture" => SpecialistSkill.Architecture,
            "doors" => SpecialistSkill.Doors,
            "sleight-of-hand" => SpecialistSkill.SleightOfHand,
            // Earlier packs embedded these as generic checks.
            "strength" when action is "force-catch" or "wiesen-open-vent" => SpecialistSkill.Doors,
            "skill" when action is "fit-blank-from-hook" or "fit-carried-blank" => SpecialistSkill.Tinkering,
            "skill" when action == "clear-gifts" => SpecialistSkill.SleightOfHand,
            _ => null
        };
        if (specialistSkill is { } skill)
        {
            int Chance(Adventurer person) => (check.Kind is "skill" or "strength" ? check.Chance : 1)
                + person.SkillIncreases.GetValueOrDefault(skill)
                + (skill == SpecialistSkill.Doors ? person.StrengthModifier : 0);
            var actor = group.Members.Where(m => m.Health.Mobile && !m.Health.Retired)
                .Select(m => town.Progress(m.Id).Person)
                .Where(p => requirement?.CharacterClass == null || p.Class == requirement.CharacterClass)
                .OrderByDescending(Chance).FirstOrDefault();
            if (actor == null) return (false, 0);
            int target = Adjust(actor.Id, Chance(actor) + check.Modifier);
            int natural = dice.Roll(6);
            return (SkillPass(natural, target, ref dice), natural);
        }

        bool passed = false;
        int roll = 0;
        foreach (var member in group.Members.Where(m => m.Health.Mobile))
        {
            var adventurer = town.Progress(member.Id).Person;
            if (requirement?.CharacterClass is { } needed && adventurer.Class != needed) continue;
            if (check.Kind is "device" or "magic")
            {
                var saves = adventurer.SavingThrows;
                roll = dice.Roll(20);
                passed = roll + check.Modifier >= (check.Kind == "device" ? saves.Device : saves.Magic);
                break;
            }
            int chance = check.Kind switch
            {
                "search" => 1 + adventurer.SkillIncreases.GetValueOrDefault(SpecialistSkill.Search),
                "strength" => check.Chance + adventurer.StrengthModifier,
                "leadership" => check.Chance + adventurer.LeadershipModifier,
                _ => check.Chance
            };
            int threshold = check.Kind is "search" or "skill" or "strength" or "leadership"
                ? Adjust(member.Id, chance + check.Modifier) : chance + check.Modifier;
            roll = dice.Roll(6);
            passed |= SkillPass(roll, threshold, ref dice);
            if (check.Kind != "search") break;
        }
        return (passed, roll);
    }

    private bool SkillPass(int roll, int chance) => SkillPass(roll, chance, ref dice);

    private static bool SkillPass(int roll, int chance, ref Dice dice) =>
        roll <= Math.Min(5, chance) || (chance == 0 && roll == 1 && dice.Roll(6) == 1) ||
        (chance >= 6 && dice.Roll(6) < 6);

    private bool CanUnseal => room == "rf-47" && flags.Contains("rf-authorized") && flags.Contains("rf-first-stop");

    private void Apply(DungeonEffect effect, string? action = null)
    {
        switch (effect.Kind)
        {
            case "set-flag":
                if (effect.Id == "rf-first-stop" && (room != "rf-47" || action != "rf-first") ||
                    effect.Id == "rf-cap-off" && (action != "rf-unseal" || !CanUnseal) ||
                    effect.Id == "rf-released" && (action != "rf-draw-pin" || !CanUnseal || !flags.Contains("rf-cap-off"))) break;
                flags.Add(effect.Id);
                break;
            case "clear-flag": flags.Remove(effect.Id); break;
            case "expose":
                objects[effect.Id] = objects[effect.Id] with { Exposed = true, Bound = false };
                if (Available(effect.Id, room)) See(site.Pickups.First(p => p.Id == effect.Id));
                break;
            case "take": Take(effect.Id, spendTurn: false); break;
            case "consume": Consume(effect.Id); break;
            case "consume-supply":
                if (group.FindSupply(effect.Id) is { } supply)
                {
                    group = ExpeditionTravel.UseSupply(group, supply, tick, room);
                    trip = trip with { UsedSupplies = trip.UsedSupplies.Add(supply) };
                }
                break;
            case "restore": Bind(effect.Id, allowLoose: false); break;
            case "bind": Bind(effect.Id, allowLoose: true); break;
            case "place-loose": PlaceLoose(effect.Id); break;
            case "remove":
                if (Available(effect.Id, room)) objects[effect.Id] = objects[effect.Id] with { Room = null };
                break;
            case "move-item":
                if (objects[effect.Id] is { Claim: null } parcel && parcel.Room == room)
                    objects[effect.Id] = parcel with { Room = effect.Value };
                break;
            case "deliver-load": DeliverLoad(effect.Id, effect.Value!); break;
            case "witness":
                var cue = FindCue(effect.Id);
                Witness(cue, force: true);
                break;
            case "report": Observe("DungeonReport", effect.Id, effect.Value!); break;
            case "withdraw": goingHome = true; break;
            case "local-withdraw": WithdrawLocally(); break;
            case "stage-decoy": StageDecoy(effect.Id, effect.Value!); break;
            case "noise-check": NoiseCheck(); break;
            case "avoid-passage": blocked.Add(effect.Id + ":" + room); break;
            case "damage":
                if (group.Members.FirstOrDefault(m => m.Health.Mobile) is { } target && effect.Damage is { } damage)
                {
                    if (effect.Id == "ktt-laundry-fall-impact")
                    {
                        int protection = target.Health.Wounds + (damage.DirectWounds ? 0 : target.Health.Stamina);
                        var risk = damage.Dice * damage.Faces >= protection
                            ? new ActionContribution("RiskOfIncapacitation", 8) : new ActionContribution("AvoidInjury", 2);
                        if (SpellPreparation.TryCast(town, group, SpellPreparation.Fall, tick,
                            risk, true, ref trip, ref dice) is { } caster)
                        {
                            Observe("DungeonReport", effect.Id, "{actor} cast Feather Fall. The ledge broke no bones.", caster);
                            return;
                        }
                    }
                    Damage(target, RollDice(damage.Dice, damage.Faces), damage.DirectWounds, effect.Id, effect.Value!);
                    if (group.Members.FirstOrDefault(m => m.Id == target.Id)?.Health.Wounds < target.Health.Wounds)
                        TendWounds();
                }
                break;
            case "embrace": Embrace(effect.Id, effect.Value != "journal-hidden"); break;
            case "leave-observer": LeaveObserver(effect.Id, effect.Value == "station-in-view"); break;
            case "see-remains":
                foreach (var remains in FindRemains(room, effect.Id)) IdentifyRelief(remains.Remains.Id);
                break;
            case "see-relief-gear":
                foreach (var remains in FindRemains(room, effect.Id)) SeeReliefGear(remains.Remains);
                break;
            case "take-found-journal":
                foreach (var remains in FindRemains(room, effect.Id)) RecoverEvidenceJournal(remains.Remains.Id);
                break;
            case "capture": Capture(effect.Id, effect.Value); break;
            case "capture-and-stay": Capture(effect.Id, effect.Value, mayStay: true); break;
            case "release-captive": Release(effect.Id, effect.Value); break;
            case "release-and-stay": Release(effect.Id, null, mayStay: true); break;
        }
    }

    private static RecoveredLoot PickupLoot(DungeonPickup item) => new(item.Id, item.Kind switch
    {
        "coins" => LootKind.Coins,
        "valuable" => LootKind.Valuable,
        _ => LootKind.Equipment
    }, item.Silver);

    // Use the same best attainable group pace as the light forecast. Break ties in roster order.
    private Traveller? PickupCarrier(DungeonPickup item, bool mustReachHome = false, bool allowDisc = true)
    {
        if (item.Load == "rigid" && Route(site.Approach.To, room, Math.Max(30, Pace),
            added: true, freight: true).Turns >= 1000)
        {
            if (light > 0) ObserveOnce("DungeonReport", item.Id + "-freight",
                "We left " + item.Name + ". We knew no way home wide enough for it.");
            return null;
        }
        var loot = PickupLoot(item);
        var party = MovingGroup;
        Traveller? best = null;
        int bestPace = 0;
        foreach (var member in group.Members.Where(m => m.Health.Mobile))
        {
            var loaded = member with { Loot = member.Loot.Add(loot) };
            int pace = PaceOf(party with { Members = party.Members.Replace(member, loaded) });
            if (pace <= bestPace || (mustReachHome && Route(site.Approach.To, room, pace, added: true).Turns >= 1000))
                continue;
            best = member;
            bestPace = pace;
        }
        if (allowDisc && bestPace < Pace && town.DungeonProp(item.Id) == null &&
            SpellPreparation.Caster(town, group, "Floating Disc", tick, trip) is { } caster &&
            !discs.ContainsKey(caster) && (!mustReachHome || Route(site.Approach.To, room, Pace, added: true).Turns <= 5))
            return group.Members.First(m => m.Id == caster);
        return best;
    }

    private void Take(string id, bool spendTurn)
    {
        if (!Available(id, room)) return;
        if (spendTurn) BeforeTurn();
        bool prop = town.DungeonProp(id) != null;
        var item = site.Pickups.First(p => p.Id == id);
        if (PickupCarrier(item, mustReachHome: goingHome) is not { } bearer ||
            !prop && !localClaims.Contains(id) && !tryRecover(id)) return;
        localClaims.Add(id);
        var recovered = PickupLoot(item);
        // The first returned prop becomes common property. Later recoveries
        // return that same property to gear custody without awarding it again.
        bool alreadyOwned = prop && town.Settlements().Any(s => s.CommonProperty.Any(i => i.Id == id));
        var carrying = alreadyOwned ? bearer with { Supplies = bearer.Supplies.Add(id) } : bearer with { Loot = bearer.Loot.Add(recovered) };
        if (!prop && !discs.ContainsKey(bearer.Id) &&
            PaceOf(MovingGroup with { Members = MovingGroup.Members.Replace(bearer, carrying) }) < Pace &&
            SpellPreparation.Caster(town, group, "Floating Disc", tick, trip) == bearer.Id &&
            SpellPreparation.TryCast(town, group, "Floating Disc", tick, new("HeavyFind", 3), false, ref trip, ref dice) != null)
        {
            discs.Add(bearer.Id, (id, turns.Count + 6));
            Observe("DungeonReport", id, "{actor} put " + item.Name + " on a Floating Disc.", bearer.Id);
        }
        group = group with { Members = group.Members.Replace(bearer, carrying) };
        objects[id] = objects[id] with { Room = null, Claim = trip.Entry.DepartureTick, Bound = false };
        Observe("DungeonPickupTaken", id, "{actor} took " + item.Name + ".", bearer.Id, value: item.Silver);
        if (spendTurn) EndTurn("take", room, site.Rooms.First(r => r.Id == room).Wandering);
    }

    private void Bind(string id, bool allowLoose)
    {
        if (!RemoveFromCarrier(id) && (!allowLoose || !Available(id, room)))
            return;
        objects[id] = objects[id] with { Room = room, Claim = null, Exposed = false, Bound = true };
        Observe("DungeonPickupPlaced", id, "We fitted " + site.Pickups.First(p => p.Id == id).Name + " in place.");
    }

    private void Consume(string id)
    {
        if (!RemoveFromCarrier(id) && !Available(id, room))
            return;
        objects[id] = objects[id] with { Room = null };
        Observe("DungeonPickupSpent", id, "We used up " + site.Pickups.First(p => p.Id == id).Name + ".");
    }

    private void PlaceLoose(string id)
    {
        if (!RemoveFromCarrier(id) && !Available(id, room))
            return;
        objects[id] = objects[id] with { Room = room, Claim = null, Exposed = true, Bound = false };
        Observe("DungeonPickupPlaced", id, "We left " + site.Pickups.First(p => p.Id == id).Name + " loose.");
    }

    private bool RemoveFromCarrier(string id)
    {
        var bearer = group.Members.FirstOrDefault(m => m.Loot.Any(i => i.Id == id) ||
            town.DungeonProp(id) != null && m.Supplies.Contains(id));
        if (bearer == null) return false;
        if (discs.TryGetValue(bearer.Id, out var disc) && disc.Item == id) discs.Remove(bearer.Id);
        group = group with { Members = group.Members.Replace(bearer, bearer with
            { Loot = bearer.Loot.RemoveAll(i => i.Id == id), Supplies = bearer.Supplies.Remove(id) }) };
        return true;
    }

    private void StageDecoy(string kind, string passage)
    {
        if (kind == "soft-decoy")
            kind = group.Members.Any(m => m.Health.Mobile && !m.Health.Retired &&
                m.Supplies.Any(s => PlaytestEconomy.SupplyKind(s) == "sack")) ? "sack" : "stuffed-coat";
        if (!site.Edges.Any(e => e.Id == passage && e.FromRoom(room) != null) || HasDecoy(passage) ||
            group.Members.FirstOrDefault(m => m.Health.Mobile && m.Supplies.Any(s => PlaytestEconomy.SupplyKind(s) == kind)) is not { } owner)
            return;
        string id = owner.Supplies.First(s => PlaytestEconomy.SupplyKind(s) == kind);
        group = group with { Members = group.Members.Replace(owner, owner with { Supplies = owner.Supplies.Remove(id) }) };
        decoys.Add(new(id, owner.Id, passage, room, trip.Entry.DepartureTick, false));
        Observe("DungeonReport", id, "{actor} set " + SupplyName(id) + " in the reach as a decoy.", owner.Id);
    }

    private bool HasDecoy(string passage) => decoys.Any(d => d.Passage == passage && !d.Crossed && d.DepartureTick == trip.Entry.DepartureTick);

    private void WithdrawLocally()
    {
        if (approaching != null) blocked.Add(Direction(approaching));
        if (arrivalEdge is not { } retreat || retreat.FromRoom(room) == null || !Passable(retreat, room))
        {
            goingHome = true;
            return;
        }
        Move(retreat);
    }

    private void DeliverLoad(string id, string destination)
    {
        if (objects[id] is not { Claim: null, Bound: false } parcel || parcel.Room != room || destination == room) return;
        string from = room;
        var link = site.Edges.FirstOrDefault(e => e.FromRoom(from) == destination && Passable(e, from));
        if (link == null) return;
        var receiver = group.Members.FirstOrDefault(m => m.Health.Mobile);
        var choices = ImmutableArray.CreateBuilder<WeightedAction>();
        choices.Add(new("stand-clear", 8, []));
        if (receiver != null && MoveCanFinishDuringTransfer(link)) choices.Add(new("receive-in-square", 2, []));
        bool litHaul = turns[^1].LightSource != null;
        bool inSquare = choices.Count > 1 && Decide("DungeonPorterPosition", choices.ToImmutable(), receiver?.Id) == "receive-in-square";
        objects[id] = parcel with { Room = destination };
        int? roll = null, target = null, damage = null;
        if (inSquare)
        {
            // The party accompanies the load during the haul turn. Only the
            // chosen receiver stands inside the marked delivery square.
            room = destination;
            arrivalEdge = link;
            traversed.Add(link.Id);
            traversedDirections.Add(link.Id + ":" + from);
            if (litHaul && mapped.Add(link.Id)) Observe("DungeonPassageMapped", link.Id, link.Cue.Text, mapped: true);
            Observe("DungeonReport", id, "{actor} stood inside the receiving square.", receiver!.Id);
            target = receiver.WithCurrentKit(town).SavingThrows.Device;
            roll = dice.Roll(20);
            if (roll < target)
            {
                damage = dice.Roll(6);
                Damage(receiver, damage.Value, false, id, "{actor} was struck by the delivered load.");
            }
        }
        transfers.Add(new(id, from, destination, turns.Count, inSquare ? receiver!.Id : null, roll, target, damage));
        if (inSquare && Pace > 0) Arrive(litHaul);

        bool MoveCanFinishDuringTransfer(DungeonEdge edge) =>
            Pace > 0 && edge.Feet <= MovementSpeed(edge, Pace, turns[^1].LightSource == null) && edge.Access == null;
    }

    private DungeonCue FindCue(string id) => site.AllCues().First(c => c.Id == id);

}
