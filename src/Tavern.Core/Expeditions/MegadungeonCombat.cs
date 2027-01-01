using System;
using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Simulation;
using Tavern.Core.Town;

namespace Tavern.Core.Expeditions;

internal sealed partial class MegadungeonWatch
{
    private void Contact(int depth)
    {
        if (depth <= 0 || site.Opponents.IsEmpty) return;
        string prefix = $"bs-{journey.Region}-";
        var locals = site.Opponents.Where(o => o.Id.StartsWith(prefix, StringComparison.Ordinal)).ToArray();
        if (locals.Length == 0 || dice.Roll(12) > 3 + depth || !DungeonContact.Creature.Meets(lit, ref dice)) return;
        var id = Draw("RegionalContact", locals.Select(o => new WeightedAction(o.Id, 1, [])));
        var enemy = locals.Single(o => o.Id == id);
        var fighters = group.Members.Where(m => m.Health.CanFight && town.Applicant(m.Id)!.Role != FormationRole.Support)
            .ToImmutableArray();
        if (fighters.IsEmpty)
        {
            Note(id, "We heard movement ahead. No one could stand and fight.");
            TurnBack();
            return;
        }

        // These inhabitants can parley. Sleep immunity also covers machines
        // and must not be used to infer attitude or creature type.
        bool social = id.AsSpan(prefix.Length).StartsWith("folk-", StringComparison.Ordinal);
        bool hostile = true;
        EncounterReaction? mood = null;
        if (social)
        {
            var attitude = DungeonContact.RollReaction(lit, 0, ref dice);
            mood = DungeonContact.RollReaction(true, 0, ref dice);
            hostile = attitude == EncounterReaction.Hostile;
            Note(id, (lit ? $"We met {enemy.Name}. " : "We heard voices in the dark. ") + (attitude switch
            {
                EncounterReaction.Hostile => "They rushed us.",
                EncounterReaction.Unfriendly => "They warned us to keep away.",
                EncounterReaction.Indifferent => "They let us go by.",
                EncounterReaction.Talkative => "They called out a greeting.",
                _ => "They offered to show us a way through."
            }));
        }

        // Separate initiative from the expedition's stream, with a different
        // opening for each search even when the party meets the same foe again.
        var stream = CombatOpening.Stream(town.CampaignSeed ^ (uint)tick, trip.Entry.DepartureTick);
        var opening = CombatOpening.Roll(ref stream);
        if (!lit && hostile) opening = new(1, 0, 0);
        if (!hostile || !opening.Ambush)
        {
            var choice = Respond(enemy, fighters, hostile, mood);
            if (choice == "Retreat")
            {
                Note(id, lit ? $"We withdrew before {enemy.Name} could close with us." : "We backed away from the voices.");
                TurnBack();
                return;
            }
            if (choice != "Hold")
            {
                Note(id, choice == "ExchangeWords" ? "We exchanged news and parted." : "We gave them room and passed by.");
                return;
            }
            // Choosing to attack after an exchange cannot surprise the party.
            if (opening.Ambush) opening = new(6, stream.Roll(6), stream.Roll(6));
        }

        if (!lit) enemy = enemy with { Name = "something in the dark" };
        int before = group.Victories.Length;
        bool cleared = DungeonDelve.RegionalFight(town, group, journey.Region, tick, lit, flame,
            ReserveWatches - LightReserve.FlaskWatches >= journey.Trail.Length, enemy, opening, hostile,
            ref trip, ref dice, out group);
        if (!group.Members.Any(m => m.Health.Mobile))
        {
            group = group with { Activity = Activity.Stranded };
            return;
        }
        if (!cleared)
        {
            TurnBack();
            return;
        }
        // Sleep can let the party through without defeating the inhabitants.
        if (group.Victories.Length > before && lit)
            AwardFind(RegionalFind.Spoils, "We gathered what our foes left behind.");
    }

    private string Respond(DungeonOpponent enemy, ImmutableArray<Traveller> fighters, bool hostile, EncounterReaction? mood)
    {
        var choices = RetreatAssessment.For(1, enemy.HitDice * enemy.Count, fighters, false).Actions(town.Conversations, trip.Entry.DepartureTick);
        if (!hostile)
        {
            choices = choices.Add(new("give-room", 8, []));
            if (lit) choices = choices.Add(new("ExchangeWords", 7, []));
        }
        string? preference = mood switch
        {
            EncounterReaction.Hostile => "Hold",
            EncounterReaction.Unfriendly => "Retreat",
            EncounterReaction.Indifferent => hostile ? "Retreat" : "give-room",
            EncounterReaction.Talkative or EncounterReaction.Helpful => hostile ? "Retreat" : lit ? "ExchangeWords" : "give-room",
            _ => null
        };
        var order = trip.Entry.Briefing?.Caution;
        int overmatched = Math.Max(0, Here.Depth - PartyLevel);
        var weighted = choices.Select(action =>
        {
            var votes = action.Contributions;
            if (action.Id == preference) votes = votes.Add(new("Reaction", 12));
            if (action.Id == "Retreat" && overmatched > 0) votes = votes.Add(new("OutOfDepth", overmatched));
            if (action.Id == "Retreat" && order == ExpeditionCaution.Cautious) votes = votes.Add(new("KeeperCaution", 2));
            if (action.Id == "Hold" && order == ExpeditionCaution.Bold) votes = votes.Add(new("KeeperBoldness", 2));
            return action with { Contributions = votes };
        });
        var context = "RegionalReaction:" + enemy.Id;
        return Draw(context, PersonalChoices.Weigh([.. weighted], fighters.Select(m => m.Id), town, context, lit));
    }
}

internal sealed partial class DungeonDelve
{
    // Use the ordinary encounter resolver without running the room traversal,
    // extra noise checks, item claims or captive transfers of a pointcrawl.
    internal static bool RegionalFight(TownState town, TravelGroup party, string region, int tick, bool lit,
        string? flame, bool spareRefill, DungeonOpponent enemy, CombatOpening opening, bool hostile, ref Expedition trip, ref Dice dice,
        out TravelGroup survivors)
    {
        var encounter = new DungeonDelve(town.Beneath!, party, town, tick,
            static (_, _) => throw new InvalidOperationException("No pointcrawl claims in regional combat."),
            static (_, _) => throw new InvalidOperationException("No captive transfers in regional combat."), trip, dice)
        {
            room = region, light = lit ? 1 : 0, lightSource = flame, regionalSpareRefill = spareRefill,
            // One contact per watch. The ordinary fight ID includes the departure.
            fightNumber = tick - 1
        };
        bool cleared = encounter.Fight(enemy, enemy.Id, noisy: false, awardVictory: hostile, encounterOpening: opening);
        trip = encounter.trip;
        dice = encounter.dice;
        survivors = encounter.group;
        return cleared;
    }
}
