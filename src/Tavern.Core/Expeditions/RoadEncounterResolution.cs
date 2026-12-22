using System;
using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Simulation;

namespace Tavern.Core.Expeditions;

public sealed record RoadWitness(string Report, ImmutableArray<string> LearnedWaypoints,
    ImmutableArray<string> LearnedConnections, string? Cue = null);

public sealed record RoadDelay(string EncounterId, string ChoiceId, string ConnectionId, string? LeadId, int WatchesLeft);

internal static class RoadEncounterResolution
{
    internal static TravelGroup AfterTravel(ref Expedition trip, TravelGroup group, RoadEncounterPack pack,
        RoadStretch stretch, string? profileOverride, int tick, ref Dice dice)
    {
        var profile = pack.Profiles[profileOverride ?? stretch.Profile];
        if (profile.CheckPercent == 0 || dice.Roll(100) > profile.CheckPercent) return group;

        var lead = group.Members.FirstOrDefault(member => member.Health.Mobile);
        var decisions = trip.Decisions;
        bool daylight = new TownClock(tick - 1).Watch != Watch.Night;
        bool dryGround = !profile.Biome.StartsWith("moos-", StringComparison.Ordinal) &&
            stretch.AnchorConnection is not ("stange--mareit-road" or "trens--stilfes" or
                "moos-margin--moos-site" or "reed-bank--reed-mouth");
        bool Eligible(RoadEncounter entry) =>
            (entry.When == null || entry.When.Matches(stretch, daylight, dryGround, lowWater: true)) &&
            entry.Choices.Any(choice => !choice.RequiresLead || lead != null) &&
            (!entry.OncePerExpedition || !decisions.Any(decision => decision.Context == entry.Id));
        var local = pack.Tables[profile.Biome].Where(Eligible).ToImmutableArray();
        var shared = pack.Tables["shared"].Where(Eligible).ToImmutableArray();
        var eligible = shared.IsEmpty || (!local.IsEmpty && dice.Roll(100) <= profile.LocalPercent) ? local : shared;
        if (eligible.IsEmpty) return group;

        string encounterId = Expedition.Decide(ref trip, tick, "RoadEncounter", null,
            eligible.Select(e => new WeightedAction(e.Id, e.Weight, [])).ToImmutableArray(), ref dice).Action;
        var encounter = eligible.Single(entry => entry.Id == encounterId);
        var briefing = trip.Entry.Briefing;
        var choices = encounter.Choices.Where(choice => !choice.RequiresLead || lead != null).Select(choice =>
            new WeightedAction(choice.Id, choice.Weight,
                choice.RumourTable != null && briefing?.Goal == ExpeditionGoal.Explore
                    ? [new ActionContribution("ExpeditionObjective", 1)] : [])).ToImmutableArray();
        string choiceId = Expedition.Decide(ref trip, tick, encounterId, lead?.Id, choices,
            ref dice).Action;
        var choice = encounter.Choices.Single(option => option.Id == choiceId);
        if (choice.DelayWatches > 0)
        {
            return Witness(group, tick, stretch.AnchorConnection, encounterId, lead?.Id, "RoadWorkStarted",
                choice.StartReport!, [], encounter.Cue) with
            {
                RoadDelay = new(encounterId, choiceId, stretch.AnchorConnection, lead?.Id, choice.DelayWatches)
            };
        }

        var outcome = choice.Check is { } check
            ? dice.Roll(check.Die) >= check.SuccessOnOrAbove ? choice.Success! : choice.Failure!
            : choice.Result!;
        group = Witness(group, tick, stretch.AnchorConnection, encounterId, lead?.Id, "RoadEncounterResolved",
            outcome.Report, outcome.Effects, encounter.Cue);
        if (lead != null) group = Apply(ref trip, group, outcome.Effects, lead, tick, stretch.AnchorConnection);
        if (choice.RumourTable == null) return group;
        var rumours = pack.RumourTables[choice.RumourTable];
        string rumourId = Expedition.Decide(ref trip, tick, choice.RumourTable, lead?.Id,
            rumours.Select(rumour => new WeightedAction(rumour.Id, rumour.Weight, [])).ToImmutableArray(), ref dice).Action;
        var heard = rumours.Single(rumour => rumour.Id == rumourId);
        return heard.Report == null ? group : Witness(group, tick, stretch.AnchorConnection, heard.Id, lead?.Id,
            "RoadRumourHeard", heard.Report, heard.Effects);
    }

    internal static TravelGroup ContinueWork(ref Expedition trip, TravelGroup group, RoadEncounterPack pack, int tick)
    {
        var delay = group.RoadDelay!;
        if (delay.WatchesLeft > 1)
            return group with { RoadDelay = delay with { WatchesLeft = delay.WatchesLeft - 1 } };
        var result = pack.Tables.Values.SelectMany(table => table).Single(entry => entry.Id == delay.EncounterId)
            .Choices.Single(choice => choice.Id == delay.ChoiceId).Result!;
        var lead = group.Members.FirstOrDefault(member => member.Id == delay.LeadId);
        group = Witness(group, tick, delay.ConnectionId, delay.EncounterId, delay.LeadId, "RoadWorkFinished",
            result.Report, result.Effects) with { RoadDelay = null };
        return lead == null ? group : Apply(ref trip, group, result.Effects, lead, tick, delay.ConnectionId);
    }

    private static TravelGroup Apply(ref Expedition trip, TravelGroup group, ImmutableArray<RoadEffect> effects,
        Traveller lead, int tick, string connectionId)
    {
        var health = lead.Health;
        foreach (var effect in effects)
        {
            if (effect.Kind == "recover_stamina")
                health = health with { Stamina = Math.Min(health.MaxStamina, health.Stamina + effect.Amount!.Value) };
            else if (effect.Kind == "ordinary_damage")
            {
                int damage = effect.Amount!.Value;
                int wounds = health.Wounds - Math.Max(0, damage - health.Stamina);
                health = health with { Wounds = wounds, Stamina = Math.Max(0, health.Stamina - damage), Mobile = wounds > 0 };
            }
        }

        if (health.Wounds <= -4)
        {
            trip = trip with { UsedSupplies = trip.UsedSupplies.AddRange(lead.Supplies) };
            group = group.ObserveDeath(tick, connectionId, lead);
        }
        else group = group with { Members = group.Members.Replace(lead, lead with { Health = health }) };
        return group.Members.Any(member => member.Health.Mobile) ? group : group with { Activity = Activity.Stranded };
    }

    private static TravelGroup Witness(TravelGroup group, int tick, string connectionId, string encounterId,
        string? lead, string action, string report, ImmutableArray<RoadEffect> effects, string? cue = null)
    {
        var observation = new Observation(tick, action, connectionId, lead, Subject: encounterId)
        {
            RoadWitness = new(report, effects.Select(effect => effect.Waypoint).OfType<string>().ToImmutableArray(),
                effects.Select(effect => effect.Connection).OfType<string>().ToImmutableArray(), cue)
        };
        return group with { Log = group.Log.Add(observation) };
    }
}
