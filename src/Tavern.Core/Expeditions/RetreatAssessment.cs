using System;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json.Serialization;
using Tavern.Core.Simulation;
using Tavern.Core.Town;

namespace Tavern.Core.Expeditions;

public sealed record FighterStrength(string Id, int HitDice, bool WoundedOrExhausted);

public sealed record RetreatAssessment(int Round, int OpposingHitDice,
    ImmutableArray<FighterStrength> Fighters, bool CompanionFled)
{
    [JsonIgnore]
    public int PartyHitDice => Fighters.Sum(f => f.HitDice);

    internal static RetreatAssessment For(int round, int enemy, ImmutableArray<Traveller> fighters, bool companionFled) =>
        new(round, enemy, fighters.Select(m =>
        {
            var health = m.Health;
            long remaining = (long)health.Stamina + health.Wounds;
            long maximum = (long)health.MaxStamina + health.MaxWounds;
            int hitDice = remaining * 2 <= maximum ? 1 : 2;
            return new FighterStrength(m.Id, hitDice, health.NeedsTreatment || health.Stamina == 0);
        }).ToImmutableArray(), companionFled);

    public ImmutableArray<WeightedAction> Actions(PersonaJournal? journal = null, int departure = int.MaxValue)
    {
        // The intermediate bands and the condition/companion weights are provisional.
        int party = PartyHitDice;
        int enemy = OpposingHitDice;
        var (hold, retreat) = enemy * 2 <= party ? (9, 1)
            : enemy < party ? (8, 2)
            : enemy == party ? (6, 3)
            : enemy < party * 2 ? (4, 5)
            : (3, 6);
        var pressure = Fighters.Where(f => f.WoundedOrExhausted)
            .Select(f => new ActionContribution(f.Id, 2)).ToImmutableArray();
        if (CompanionFled) pressure = pressure.Add(new("CompanionFled", 1));
        ImmutableArray<ActionContribution> rivalry = [];
        bool supported = false;
        if (journal != null)
        {
            foreach (var bond in journal.BondsBefore(departure))
            {
                var partners = Fighters.Where(f => bond.Members.Contains(f.Id)).ToArray();
                if (partners.Length != 2) continue;
                bool hurt = partners.Any(f => f.WoundedOrExhausted);
                if (bond.Trigger == "friendship" && hurt && !supported)
                {
                    pressure = pressure.Add(new("Friendship:" + bond.Id, 1));
                    supported = true;
                }
                if (bond.Trigger == "rivalry" && !hurt && rivalry.IsEmpty)
                    rivalry = [new("Rivalry:" + bond.Id, 1)];
            }
        }
        return [new("Retreat", retreat, pressure), new("Hold", hold, rivalry)];
    }

    public bool Matches(WeightedDecision selection, ImmutableArray<string> roster,
        PersonaJournal? journal = null, int departure = int.MaxValue)
    {
        if (Round < 1 || OpposingHitDice != 2 || Fighters.IsDefaultOrEmpty ||
            Fighters.Any(f => f == null || !roster.Contains(f.Id) || f.HitDice is < 1 or > 2) ||
            Fighters.DistinctBy(f => f.Id, StringComparer.Ordinal).Count() != Fighters.Length) return false;
        return Actions(journal, departure).Zip(selection.EligibleActions,
                (expected, saved) => expected.Id == saved.Id && expected.BaseWeight == saved.BaseWeight &&
                    expected.Contributions.SequenceEqual(saved.Contributions)).All(equal => equal) &&
            selection.EligibleActions.Length == 2;
    }
}
