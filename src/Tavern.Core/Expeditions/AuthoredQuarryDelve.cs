using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Simulation;
using Tavern.Core.Town;

namespace Tavern.Core.Expeditions;

internal sealed class AuthoredQuarryDelve
{
    private readonly AuthoredQuarry site;
    private readonly TownState town;
    private readonly int tick;
    private readonly TryRecoverItem tryRecover;
    private readonly List<string> mapped;
    private readonly HashSet<string> resolvedWandering = new(StringComparer.Ordinal);
    private readonly bool bayClearedAtStart;
    private readonly bool followFirstLead;
    private TravelGroup group;
    private Expedition trip;
    private Dice dice;
    private Dice contactDice;
    private Dice openingDice;
    private QuarryWorld world;
    private string location;
    private string? lightSource;
    private int remainingLight;
    private int light
    {
        get => ExpeditionLight.Retained(group, lightSource) ? remainingLight : 0;
        set => remainingLight = value;
    }
    private int turns;
    private int checks;
    private bool sawMouse;
    private bool warned;
    private bool fleeingDog;
    private bool dogDistracted;
    private int dogAsleepUntil;
    private int LightRemaining => light + SpellPreparation.ReserveLight(town, group, tick, trip) +
        LightReserve.Turns(group.Members.SelectMany(m => m.Supplies));

    private AuthoredQuarryDelve(AuthoredQuarry site, TravelGroup group, TownState town, int tick,
        TryRecoverItem tryRecover, Expedition trip, Dice dice)
    {
        this.site = site;
        this.group = group;
        this.town = town;
        this.tick = tick;
        this.tryRecover = tryRecover;
        this.trip = trip;
        this.dice = dice;
        contactDice = DungeonContact.Stream(dice);
        openingDice = CombatOpening.Stream(town.CampaignSeed, trip.Entry.DepartureTick);
        var prior = town.Expeditions.LastOrDefault(e => e.Entry.Destination == site.Id && e.AuthoredDelve != null);
        world = prior?.AuthoredDelve?.World ?? QuarryWorld.Initial(site);
        bayClearedAtStart = world.BayCleared;
        // Only the opening expedition in the linked campaign prioritises the
        // hauler's directions. A keeper's safety or rescue order takes precedence.
        followFirstLead = town.LinkedQuarries && prior == null && trip.SearchTarget == null &&
            trip.Entry.Order == ExpeditionOrder.Explore && Briefing?.Caution != ExpeditionCaution.Cautious &&
            Briefing?.Variation != GoalVariation.ReturnSafely;
        mapped = site.Knowledge(town).MappedPassages.ToList();
        location = site.Mouth.Id;
    }

    internal static TravelGroup Resolve(AuthoredQuarry site, TravelGroup group, TownState town, int tick,
        TryRecoverItem tryRecover, ref Expedition trip, ref Dice dice)
    {
        var delve = new AuthoredQuarryDelve(site, group, town, tick, tryRecover, trip, dice);
        var resolved = delve.Run();
        trip = delve.trip with
        {
            AuthoredDelve = new(delve.world, delve.turns, delve.light, delve.checks, [.. delve.mapped])
        };
        dice = delve.dice;
        return resolved;
    }

    private TravelGroup Run()
    {
        if (!Move(site.Fork.Id)) return group;
        EnsureLight();
        if (light > 0 && town.Dungeon is { } dungeon && !town.HasSplitBlockReport())
            Observe("ReadSplitBlockMarker", subject: dungeon.Approach.To);
        var knowledge = site.Knowledge(town);
        string branch = ChooseBranch(knowledge);
        bool stashVisit = branch == "Recess" && knowledge.ReportedExposedStash;
        if (branch == "Bay" && Move(site.Bay.Id))
        {
            EnsureLight();
            if (world.BayCleared)
                Observe("FoundBayClear", subject: site.Dog.Id);
            else if (DungeonContact.Creature.Meets(light > 0, ref contactDice))
                FightDog();
            if (Pace == 0) return Stranded();
            if ((world.BayCleared || dogDistracted) && light > 0) InspectPay();
            if (!Move(site.Fork.Id, fleeingDog)) return group;
            if (fleeingDog) Observe("DogPursuitEnded", subject: site.Dog.Id);
            if (!fleeingDog && LightRemaining > ReturnTurnsFromRecess() + 2 &&
                (!knowledge.ReportedExposedStash || Briefing?.Variation == GoalVariation.MaximumHaul ||
                    Briefing?.TargetId == site.Stash.Id) && ContinueAfterFight())
                branch = "Recess";
        }

        if (branch == "Recess" && Move(site.Recess.Id))
        {
            EnsureLight();
            InspectRecess(stashVisit);
            if (!Move(site.Fork.Id)) return group;
        }
        if (location == site.Fork.Id && !Move(site.Mouth.Id)) return group;
        Observe("CrossedEntrance");
        return group with { Activity = Activity.HomewardRoad, WatchesLeft = site.Approach.HomewardWatches,
            SurfaceExit = site.Mouth.Id };
    }

    private int Pace => QuarryDelve.CarryPace(group, town, out _, includeCoinPurses: true);
    private ExpeditionBriefing? Briefing => trip.Entry.Briefing;

    private int ReturnTurnsFromRecess() => Pace == 0 ? int.MaxValue : TurnsAtPace(site.Recess.Id, site.Fork.Id) +
        TurnsAtPace(site.Fork.Id, site.Mouth.Id);

    private int TurnsAtPace(string from, string to)
    {
        var passage = site.Passages.Single(p => p.Links(from, to));
        int feet = mapped.Contains(passage.Id) ? passage.MappedFeet : passage.UnmappedFeet;
        return (feet + Pace - 1) / Pace;
    }

    private string ChooseBranch(QuarrySiteKnowledge knowledge)
    {
        if (!world.BayCleared)
        {
            warned = true;
            Observe("HeardDogWarning", subject: site.Dog.WarningId);
            if (light > 0) Observe("SawBaySigns", subject: site.Dog.WarningId);
            group = EncounterEquipment.Reconsider(group, town, knownBows: false, tick, location, ref trip, ref dice);
        }

        bool uncollectedLead = knowledge.ReportedExposedStash && !knowledge.ReportedStashDepleted;
        // A witnessed recovery retires the hauler's lead. Private pickup state is not a rumour.
        // Keep the isolated four-room replay fixture on its original itinerary.
        bool payReported = town.LinkedQuarries && knowledge.ReportedCoinPickups.Contains(site.Pay.Id);
        var bay = new WeightedAction("Bay", 2, payReported ? [] : [new("HaulersLead", 12)]);
        // With the cart signs visible, ordinary Explore favours the bay 94:4:1.
        if (followFirstLead && light > 0) bay = AddWeight(bay, "SawBaySigns", 80);
        if (uncollectedLead && trip.SearchTarget == null && Briefing == null) return "Recess";
        var recess = new WeightedAction("Recess", 2, []);
        var home = new WeightedAction("Home", 1, []);
        if (trip.Entry.Order == ExpeditionOrder.BringEveryoneBack && warned)
            home = home with { Contributions = [new("BringEveryoneBack", 3)] };
        if (light == 0) home = home with { Contributions = home.Contributions.Add(new("Darkness", 8)) };
        if (Briefing is { } briefing)
        {
            if (payReported && !knowledge.ReportedStashDepleted)
                recess = AddWeight(recess, "ExploreOtherBranch", 6);
            if (uncollectedLead) recess = AddWeight(recess, "KnownStash", 12);
            if (briefing.Goal == ExpeditionGoal.Explore && light > 0) recess = AddWeight(recess, "Explore", 2);
            if (briefing.Goal == ExpeditionGoal.GetTheGold && !knowledge.ReportedCoinPickups.Contains(site.Pay.Id))
                bay = AddWeight(bay, "GetTheGold", 5);
            if (briefing.Goal == ExpeditionGoal.RecoverKnownTarget)
                recess = AddWeight(recess, "RecoverKnownTarget", briefing.Variation == GoalVariation.FocusOnTarget ? 18 : 10);
            if (warned && briefing.Caution == ExpeditionCaution.Cautious) home = AddWeight(home, "Cautious", 4);
            if (warned && briefing.Caution == ExpeditionCaution.Bold) bay = AddWeight(bay, "Bold", 4);
        }
        var chosen = Decide("AuthoredQuarryFork", [bay, recess, home]);
        Observe(chosen switch { "Bay" => "ChoseBay", "Recess" => "ChoseRecess", _ => "TurnedBack" });
        return chosen;
    }

    private bool ContinueAfterFight()
    {
        if (Briefing is not { Variation: GoalVariation.ReturnSafely } ||
            !group.Members.Any(m => m.Health.Wounds < m.Health.MaxWounds)) return true;
        if (Decide("AuthoredQuarryAfterFight", [new("Continue", 4, []),
            new("Home", 2, [new("ReturnSafely", 6)])]) == "Continue") return true;
        Observe("TurnedBack");
        return false;
    }

    private static WeightedAction AddWeight(WeightedAction action, string source, int weight) =>
        action with { Contributions = action.Contributions.Add(new(source, weight)) };

    private bool Move(string destination, bool chased = false)
    {
        if (Pace == 0)
        {
            Stranded();
            return false;
        }
        var passage = site.Passages.Single(p => p.Links(location, destination));
        bool charted = mapped.Contains(passage.Id);
        bool visibleThroughout = true;
        int feet = charted ? passage.MappedFeet : passage.UnmappedFeet;
        bool inPassage = false;
        while (feet > 0)
        {
            BeforeAction(inPassage ? passage.Id : null, chased);
            bool visible = light > 0;
            visibleThroughout &= visible;
            feet -= visible ? Pace : Pace / 2;
            inPassage = feet > 0;
            if (!inPassage) location = destination;
            EndTurn(inPassage ? passage.Id : null, !inPassage && destination == site.Mouth.Id, chased);
        }
        Observe("ReachedRoom");
        if (!charted && visibleThroughout && !chased)
        {
            mapped.Add(passage.Id);
            Observe("MappedPassage", mappedRoom: true, subject: passage.Id);
        }
        group = LostJournal.PickUpAt(group, town.Expeditions.Where(e => e.Entry.Destination == site.Id), location, tick, tryRecover);
        return true;
    }

    private void BeforeAction(string? passage = null, bool chased = false)
    {
        if (light == 0) EnsureLight();
        if (turns % 6 != 5) return;
        Observe("RestedInDungeon");
        EndTurn(passage, chased: chased);
        if (light == 0) EnsureLight();
    }

    private void EnsureLight()
    {
        if (light > 0) return;
        lightSource = ExpeditionLight.LightLantern(ref group, ref trip, tick, location);
        if (lightSource != null)
        {
            light = LightReserve.FlaskTurns;
            return;
        }
        light = SpellPreparation.Illuminate(town, ref group, tick, location, ref trip, ref dice);
        if (light > 0)
        {
            lightSource = SpellPreparation.Light;
            return;
        }
        if (group.FindSupply("torch") is not { } torch) return;
        group = ExpeditionTravel.UseSupply(group, torch, tick, location, "LitTorch");
        trip = trip with { UsedSupplies = trip.UsedSupplies.Add(torch) };
        light = LightReserve.TorchTurns;
        lightSource = torch;
    }

    private void EndTurn(string? passage = null, bool finalMouth = false, bool chased = false)
    {
        CheckWandering(passage, finalMouth, chased);
        turns++;
        light = Math.Max(0, light - 1);
    }

    private void CheckWandering(string? passage = null, bool finalMouth = false, bool chased = false)
    {
        checks++;
        if (site.WanderingTable is { } table)
        {
            CheckWanderingTable(table, passage, finalMouth, chased);
            return;
        }
        if (dice.Roll(site.Wandering.Faces) != site.Wandering.Trigger || sawMouse ||
            !group.Members.Any(m => m.Health.Mobile)) return;
        if (!DungeonContact.Creature.Meets(light > 0, ref contactDice)) return;
        sawMouse = true;
        Observe(light > 0 ? "SawQuarryMouse" : "HeardQuarryMouse", subject: site.Wandering.Id);
    }

    private void CheckWanderingTable(QuarryWanderingTable table, string? passage, bool finalMouth, bool chased)
    {
        if (dice.Roll(table.Gate.Faces) != table.Gate.Trigger || !group.Members.Any(m => m.Health.Mobile)) return;
        string selected = Decide("ThuinsWanderingTicket", [.. table.Results.Select(row => new WeightedAction(row.Id, row.Weight, []))]);
        var result = table.Results.Single(row => row.Id == selected);
        if (result.Outcome == "silence" || resolvedWandering.Contains(result.Id) ||
            !WanderingEligible(result, passage, finalMouth, chased)) return;
        var contact = result.Outcome == "grit" ? DungeonContact.Regular : DungeonContact.Creature;
        if (!contact.Meets(light > 0, ref contactDice)) return;
        resolvedWandering.Add(result.Id);

        var response = ChooseWanderingResponse(result);
        bool seen = light > 0 && result.Sight != null;
        var action = result.Outcome switch
        {
            "mouse" => seen ? "SawQuarryMouse" : "HeardQuarryMouse",
            "bats" when response?.Id == "WatchFlight" => "WatchedQuarryBats",
            "bats" => seen ? "SawQuarryBats" : "HeardQuarryBats",
            "grit" => seen ? "SawFallingGrit" : "HeardFallingGrit",
            "picker" => response?.Id == "ExchangeWords" ? "SpokeToSpoilPicker" : "PassedSpoilPicker",
            "marten" => seen ? "SawBayMarten" : "HeardBayMarten",
            _ => throw new InvalidOperationException("Unknown quarry wandering outcome.")
        };
        string cue = seen ? result.Sight! : result.Sound!;
        var suffix = seen ? response?.SightSuffix : response?.SoundSuffix;
        if (suffix != null) cue += " " + suffix;
        var witness = new Observation(tick, action, passage ?? location, Subject: result.Id) { WanderingCue = cue };
        group = group with { Log = group.Log.Add(witness) };
    }

    private bool WanderingEligible(QuarryWanderingResult result, string? passage, bool finalMouth, bool chased) =>
        result.Selector switch
        {
            "any-position" => true,
            "fork-or-recess" => !chased && passage == null && (location == site.Fork.Id || location == site.Recess.Id),
            "interior-or-passage" => passage != null || location != site.Mouth.Id,
            "final-arrival-mouth" => finalMouth && !chased,
            "bay-cleared-at-start" => !chased && passage == null && location == site.Bay.Id && bayClearedAtStart,
            _ => false
        };

    private QuarryWanderingResponse? ChooseWanderingResponse(QuarryWanderingResult result)
    {
        if (result.Responses.IsDefaultOrEmpty) return null;
        var eligible = result.Responses.Where(response => !response.RequiresLight || light > 0).ToArray();
        if (eligible.Length == 1) return eligible[0];
        var actions = eligible.Select(response => new WeightedAction(response.Id, response.Weight, [])).ToArray();
        if (result.Outcome == "picker")
        {
            // The picker can decline conversation. The party can always walk past.
            bool charmed = false;
            if (light > 0 && SpellPreparation.TryCast(town, group, "Charm Person", tick,
                new("Conversation", 1), true, ref trip, ref dice) is { } caster)
            {
                charmed = dice.Roll(20) < 14;
                group = group with { Log = group.Log.Add(new(tick, "DungeonReport", location, caster, Subject: result.Id)
                    { DungeonText = charmed ? "{actor} cast Charm Person. The picker warmed to us." :
                        "{actor} cast Charm Person, but the picker resisted." }) };
                if (charmed)
                    for (int i = 0; i < actions.Length; i++)
                        if (actions[i].Id == "ExchangeWords") actions[i] = AddWeight(actions[i], "Charmed", 8);
            }
            var attitude = DungeonContact.RollReaction(light > 0, charmed ? 4 : 0, ref contactDice);
            int adjustment = attitude switch
            {
                EncounterReaction.Hostile => -3, EncounterReaction.Unfriendly => -2,
                EncounterReaction.Talkative => 4, EncounterReaction.Helpful => 6, _ => 0
            };
            // Transfer weight between the two responses, keeping ten tickets.
            if (adjustment != 0)
                for (int i = 0; i < actions.Length; i++)
                    actions[i] = AddWeight(actions[i], "Reaction" + attitude,
                        actions[i].Id == "ExchangeWords" ? adjustment : -adjustment);
        }
        string chosen = Decide(result.Id, [.. actions]);
        return eligible.Single(response => response.Id == chosen);
    }

    private void InspectPay()
    {
        if (!tryRecover(site.Pay.Id, false))
        {
            Observe("FoundTrayEmpty", subject: site.Pay.Id);
            return;
        }
        Observe("FoundPayPouch", subject: site.Pay.Id);
        Take(site.Pay);
    }

    private void InspectRecess(bool recover)
    {
        if (light == 0) return;
        if (world.StashExposed)
        {
            Observe("FoundExposedStash", subject: site.Stash.Id, briefingTag: site.Stash.Id);
            bool available = tryRecover(site.Stash.Id, false);
            if (!available)
            {
                Observe("FoundStashEmpty", subject: site.Stash.Id);
                if (Briefing?.TargetId == site.Stash.Id) Observe("ExpeditionGoalBlocked", subject: site.Stash.Id);
            }
            if (ReturnOnSeeingStash()) return;
            if (available && (recover || !CarryingPay() || Briefing?.Variation == GoalVariation.MaximumHaul ||
                Briefing?.TargetId == site.Stash.Id))
                Take(site.Stash);
            return;
        }

        Observe("SawTallyScrape", subject: site.Stash.Id);
        while (LightRemaining > ReturnTurnsFromRecess() + 1)
        {
            BeforeAction();
            if (light == 0 || LightRemaining <= ReturnTurnsFromRecess()) return;
            if (site.WanderingTable != null)
                Observe("RakedTallyScrape", subject: lightSource);
            bool found = false;
            foreach (var member in group.Members.Where(m => m.Health.Mobile))
            {
                var person = town.Progress(member.Id).Person;
                person.SkillIncreases.TryGetValue(SpecialistSkill.Search, out int increase);
                int roll = dice.Roll(6);
                found |= roll <= Math.Min(5, 1 + increase) || (increase >= 5 && dice.Roll(6) < 6);
            }
            if (found)
            {
                world = world with { StashExposed = true };
                Observe("ExposedStash", subject: site.Stash.Id, value: site.Stash.Silver, briefingTag: site.Stash.Id);
            }
            else Observe("SearchedTallyRecess", subject: site.Stash.Id);
            EndTurn();
            if (found)
            {
                if (!ReturnOnSeeingStash() && (!CarryingPay() || Briefing?.Variation == GoalVariation.MaximumHaul))
                    Take(site.Stash);
                return;
            }
            var search = new WeightedAction("SearchAgain", 3, []);
            if (Briefing?.Variation == GoalVariation.MaximumHaul) search = AddWeight(search, "MaximumHaul", 5);
            if (Decide("AuthoredQuarrySearch", [search, new("Home", 2, [])]) == "Home") return;
        }
    }

    private bool ReturnOnSeeingStash()
    {
        if (Briefing?.ReturnWhenSeenId != site.Stash.Id ||
            Decide("AuthoredQuarryConditionalReturn", [new("Continue", 4, []),
                new("Home", 1, [new("ConditionalReturn", 12)])]) != "Home") return false;
        Observe("TurnedBack", subject: site.Stash.Id);
        return true;
    }

    private bool CarryingPay() => group.Members.Any(m => m.Loot.Any(i => i.Id == site.Pay.Id));

    private void Take(QuarryPickup pickup)
    {
        BeforeAction();
        if (light == 0 || pickup == site.Pay && dogAsleepUntil > 0 && turns >= dogAsleepUntil) return;
        var loot = new RecoveredLoot(pickup.Id, LootKind.Coins, pickup.Silver);
        int pace = Pace;
        var candidates = group.Members.Where(m => m.Health.Mobile).Select(m =>
        {
            var next = group.Members.Replace(m, m with { Loot = m.Loot.Add(loot) });
            return (m.Id, Members: next, Pace: QuarryDelve.CarryPace(group with { Members = next }, town, out _, includeCoinPurses: true));
        }).OrderByDescending(c => c.Pace).ToArray();
        if (candidates.Length == 0 || candidates[0].Pace == 0) return;
        var carrier = candidates[0];
        var take = new WeightedAction("Take", 10, [new("ExpeditionObjective", 10)]);
        var leave = new WeightedAction("Leave", 1, []);
        if (carrier.Pace < pace) take = take with { Contributions = take.Contributions.Add(new("SlowerReturn", -6)) };
        if (Briefing is { } briefing)
        {
            if (briefing.TargetId == pickup.Id) take = AddWeight(take, "RecoverKnownTarget", 12);
            else if (briefing.Variation == GoalVariation.FocusOnTarget) take = AddWeight(take, "FocusOnTarget", -12);
            else if (briefing.Variation == GoalVariation.AvoidAddedLoads) take = AddWeight(take, "AvoidAddedLoads", -8);
            else if (briefing.Variation is GoalVariation.CollectTreasure or GoalVariation.TakeOpportunities)
                take = AddWeight(take, briefing.Variation.ToString(), 4);
            if (briefing.Goal == ExpeditionGoal.GetTheGold) take = AddWeight(take, "GetTheGold", 6);
            var instruction = briefing.IndividualInstructions.FirstOrDefault(i => i.SubjectId == pickup.Id);
            if (instruction?.Choice == BriefingInstructionChoice.RecoverIfUseful)
                take = AddWeight(take, "RecoverIfUseful", 10);
            else if (instruction?.Choice == BriefingInstructionChoice.LeaveInPlace)
                leave = AddWeight(leave, "LeaveInPlace", 10);
        }
        if (Decide("AuthoredQuarryPickup", [take, leave]) == "Leave" || !tryRecover(pickup.Id)) return;
        group = group with { Members = carrier.Members };
        world = world with { ClaimedPickups = world.ClaimedPickups.Add(pickup.Id) };
        Observe("PackedCoins", carrier.Id, subject: pickup.Id, value: pickup.Silver);
        if (Briefing?.TargetId == pickup.Id) Observe("ExpeditionGoalCompleted", subject: pickup.Id);
        EndTurn();
    }

    private bool DistractDog()
    {
        // One opening, regardless of the number of edible items in the pack.
        var bait = group.Members.Where(m => m.Health.Mobile).SelectMany(m => m.Supplies)
            .FirstOrDefault(id => PlaytestEconomy.SupplyKind(id) is "lard" or "rations" or "rations-iron-day");
        if (bait == null) return false;
        int weight = Briefing?.Caution switch
        {
            ExpeditionCaution.Cautious => 8,
            ExpeditionCaution.Bold => 2,
            _ => 5
        };
        var stand = new WeightedAction("StandGround", 3, []);
        // A prepared party can still distract the dog or withdraw during the fight.
        if (followFirstLead && light > 0) stand = AddWeight(stand, "HeardDogWarning", 32);
        if (Decide("AuthoredQuarryDogOpening", [new("OfferFood", weight, []), stand]) != "OfferFood")
            return false;

        group = ExpeditionTravel.UseSupply(group, bait, tick, location, "OfferedBayDogFood");
        trip = trip with { UsedSupplies = trip.UsedSupplies.Add(bait) };
        bool follows = dice.Roll(6) <= 4;
        Observe(follows ? "BayDogDistracted" : "BayDogRefused", subject: site.Dog.Id);
        return follows;
    }

    private void FightDog()
    {
        int stamina = world.DogLastFightTick < tick ? site.Dog.Stamina : world.DogStamina;
        int wounds = world.DogWounds;
        if (world.DogLastFightTick is int past) wounds = Math.Min(site.Dog.Wounds, wounds + (tick - past) / 4);
        var witnesses = group.Members.Select(m => m.Id).ToImmutableArray();
        var opening = CombatOpening.Roll(ref openingDice);
        bool surprise = opening.Ambush;
        Observe(surprise ? "DogSurprisedParty" : "MetBayDog", subject: site.Dog.Id,
            value: warned && light > 0 ? site.Dog.WarnedDistance : null);
        int meeting = group.Log.Length - 1;
        if (!surprise && DistractDog())
        {
            // Tossing food takes a round. Retrieving the pay still takes a turn.
            // Neither victory nor clearance persists to a later expedition.
            dogDistracted = true;
            return;
        }
        group = group with { Log = group.Log.SetItem(meeting, group.Log[meeting] with { Opening = opening }) };
        var magic = new SpellPreparation.CombatEffects();
        for (int round = 1; Pace > 0; round++)
        {
            var openingGroup = group;
            int before = wounds;
            var target = group.Members.First(m => m.Health.Mobile);
            bool openingSurprise = surprise && round == 1;
            // Allocate rolls in formation order. Initiative orders the account,
            // not the random damage a combatant draws for a committed attack.
            bool dogFirst = round == 1 && opening.Opponents > opening.Party;
            ImmutableArray<string> attacks = [];
            if (!openingSurprise)
            {
                int pool = stamina + wounds;
                int left = QuarryWolfCombat.StrikeOpponent(group, town, light > 0 || magic.Glowing(round),
                    pool, ref dice, out attacks, defence: magic.Glowing(round) ? -2 : 0, enlarged: magic.Enlarged);
                wounds -= Math.Max(0, pool - left - stamina);
                stamina = Math.Max(0, stamina - (pool - left));
            }
            if (dogFirst) DogBite(target, false, magic);
            foreach (string attacker in attacks)
                Observe("StruckBayDog", attacker, subject: site.Dog.Id);
            if (!dogFirst) DogBite(target, openingSurprise, magic);

            if (!openingSurprise && wounds > 0)
            {
                var casts = SpellPreparation.Combat(town, openingGroup, group, tick, light > 0,
                    false, false, site.Dog.HitDice, 1, ref trip, ref dice, magic, round);
                foreach (var cast in casts.Where(c => c.Effect != null))
                {
                    magic.Apply(cast, town, group, round);
                    group = group with { Log = group.Log.Add(new(tick, "DungeonReport", location, cast.Caster,
                        Subject: site.Dog.Id) { DungeonText = "{actor} cast " + cast.Effect + "." }) };
                }
                foreach (var cast in casts.Where(c => c.Damage > 0))
                {
                    Observe("CastMagicMissile", cast.Caster, subject: site.Dog.Id, value: cast.Damage);
                    wounds -= Math.Max(0, cast.Damage - stamina);
                    stamina = Math.Max(0, stamina - cast.Damage);
                }
                foreach (var cast in casts.Where(c => c.Duration > 0))
                {
                    bool asleep = wounds > 0 && cast.SleepCapacity > 0;
                    Observe(asleep ? "BayDogAsleep" : "SleepFailed", cast.Caster, subject: site.Dog.Id, value: cast.Duration);
                    if (asleep) dogAsleepUntil = Math.Max(dogAsleepUntil, turns + cast.Duration);
                }
                if (wounds > 0 && dogAsleepUntil > turns)
                {
                    dogDistracted = true;
                    break;
                }
            }
            bool broke = wounds > 0 && before * 2 > site.Dog.Wounds && wounds * 2 <= site.Dog.Wounds &&
                dice.Roll(6) + dice.Roll(6) > site.Dog.Morale;
            if (wounds <= 0 || broke)
            {
                world = world with { BayCleared = true };
                if (group.Members.Any(m => m.Health.Mobile))
                {
                    Observe(broke ? "DogBroke" : "DogSlain", subject: site.Dog.Id, briefingTag: site.Dog.Id);
                    group = group with { Victories = group.Victories.Add(new(site.Dog.Id, witnesses, [site.Dog.HitDice])) };
                    group = EncounterEquipment.Reconsider(group, town, knownBows: false, tick, location, ref trip, ref dice);
                }
                break;
            }
            if (Pace == 0) break;
            var fighters = group.Members.Where(m => m.Health.CanFight && town.Progress(m.Id).Person.Role != FormationRole.Support)
                .ToImmutableArray();
            var assessment = RetreatAssessment.For(round, site.Dog.HitDice, fighters, false);
            var actions = assessment.Actions(town.Conversations, trip.Entry.DepartureTick);
            if (Briefing?.Caution == ExpeditionCaution.Cautious)
                actions = [.. actions.Select(a => a.Id == "Retreat" ? AddWeight(a, "Cautious", 4) : a)];
            if (Briefing?.Caution == ExpeditionCaution.Bold)
                actions = [.. actions.Select(a => a.Id == "Hold" ? AddWeight(a, "Bold", 4) : a)];
            if (Decide("AuthoredQuarryDog", actions) == "Retreat")
            {
                Observe("WithdrewFromBayDog", subject: site.Dog.Id);
                fleeingDog = true;
                break;
            }
        }
        world = world with { DogStamina = stamina, DogWounds = Math.Max(0, wounds), DogLastFightTick = tick };
        CheckWandering(chased: fleeingDog);
    }

    private void DogBite(Traveller target, bool surprise, SpellPreparation.CombatEffects magic)
    {
        var person = town.Progress(target.Id).Person;
        int protection = surprise || person.Role != FormationRole.Melee ? 10 : 11;
        protection += magic.Defence(target.Id);
        if (group.Members.Any(m => Devotion.Blessing(town, m.Id) == "Protection")) protection++;
        if (dice.Roll(20) + site.Dog.HitDice < protection ||
            ((target.ShieldReadied || person.Kind == HireKind.Infantry) && dice.Roll(6) == 1) ||
            target.Armour(town).StopsHit(ref dice)) return;
        var health = target.Health;
        int damage = HostileDamage.Roll(site.Dog.BiteDie, ref dice) - (magic.Shields.Contains(target.Id) ? 1 : 0);
        if (damage <= 0) return;
        int wounds = health.Wounds - (surprise ? damage : Math.Max(0, damage - health.Stamina));
        Observe("DogBite", target.Id, subject: site.Dog.Id, value: wounds);
        if (wounds <= -4)
        {
            group = group.ObserveDeath(tick, location, target);
            trip = trip with { UsedSupplies = trip.UsedSupplies.AddRange(target.Supplies) };
            return;
        }
        group = group with { Members = group.Members.Replace(target, target with
        {
            Health = health with { Wounds = wounds, Stamina = Math.Max(0, health.Stamina - damage), Mobile = wounds > 0 }
        }) };
    }

    private TravelGroup Stranded() => group = group with { Activity = Activity.Stranded };

    private string Decide(string context, ImmutableArray<WeightedAction> actions) =>
        Expedition.Decide(ref trip, tick, context, null,
            context == "ThuinsWanderingTicket" ? actions :
                PersonalChoices.Weigh(actions, group.Members.Where(m => m.Health.Mobile && !m.Health.Retired)
                    .Select(m => m.Id), town, context, light > 0), ref dice).Action;

    private void Observe(string action, string? actor = null, bool mappedRoom = false, string? subject = null, int? value = null,
        string? briefingTag = null) =>
        group = group.Observe(tick, action, location, actor, mappedRoom, subject, value, briefingTag);
}
