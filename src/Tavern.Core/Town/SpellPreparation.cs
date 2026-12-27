using System;
using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;

namespace Tavern.Core.Town;

// First expedition slot. Other book entries remain available for research.
public static class SpellPreparation
{
    public const string Fall = "Feather Fall", Missile = "Magic Missile";

    public static bool Supported(string spell) => spell is Fall or Missile;

    internal static TownState CloseWatch(TownState town)
    {
        if (!town.LinkedQuarries) return town;
        var ready = town.PreparedSpells;
        if (!ready.IsEmpty)
            foreach (var trip in town.Expeditions)
                foreach (var decision in trip.Decisions.Reverse().TakeWhile(d => d.Tick == town.Tick))
                    if (decision is { Context: "ExpeditionSpell", Selection.Action: "Cast", Actor: { } actor })
                        ready = ready.Remove(actor);

        // A whole night in town followed by an uninterrupted morning of study.
        // On the road, dawn never clears an unused preparation.
        if (town.Tick >= 5 && town.Tick % 4 == 1)
        {
            int night = town.Tick - 2;
            foreach (var (id, contract) in town.Negotiations)
            {
                if (town.Applicant(id)?.Class != "Magic-User" || contract.OfferTick >= night ||
                    !town.CanDepart(id) || town.Expeditions.Any(t => t.Entry.Roster.Contains(id) &&
                        t.Entry.Reports.Any(r => r.ReturnTick > night && r.Returned.Any(m => m.Id == id))) ||
                    town.Research.Any(a => a.Period.WizardId == id && (a.Period.EndTick == null || a.Period.EndTick > night)))
                    continue;
                var wizard = town.Progress(id).Person;
                if (!wizard.Equipped.Any(i => i.Id == "book" || i.Id == id + "-book")) continue;
                var spells = wizard.Spellbook.Where(Supported).Distinct().ToArray();
                if (spells.Length == 0) continue;
                var dice = new Dice(town.CampaignSeed ^ ((ulong)town.Tick << 32));
                foreach (char c in id) dice = new Dice(unchecked((dice.State ^ c) * 1099511628211UL));
                var selected = WeightedDecision.Draw([.. spells.Select(s => new WeightedAction(s, 1, []))], ref dice)!;
                ready = ready.SetItem(id, selected.Action);
            }
        }
        return town with { PreparedSpells = ready };
    }

    internal static bool Cast(TownState town, string actor, string spell, int tick,
        ref Expedition trip, ref Dice dice, bool protectedTarget = false)
    {
        if (!town.PreparedSpells.TryGetValue(actor, out string? prepared) || prepared != spell ||
            trip.Decisions.Any(d => d.Actor == actor && d.Context == "ExpeditionSpell" && d.Selection.Action == "Cast"))
            return false;
        var choices = PersonalChoices.Weigh(
            [new("Cast", 1, protectedTarget ? [new("ProtectedTarget", 4)] : []), new("Save", 1, [])],
            [actor], town, "ExpeditionSpell");
        return Expedition.Decide(ref trip, tick, "ExpeditionSpell", actor, choices, ref dice).Action == "Cast";
    }

    internal static ImmutableArray<(string Caster, int Damage)> Missiles(TownState town, TravelGroup opening,
        TravelGroup survivors, int tick, bool protectedTarget, ref Expedition trip, ref Dice dice)
    {
        if (town.PreparedSpells.IsEmpty) return [];
        var hits = ImmutableArray.CreateBuilder<(string, int)>();
        foreach (var caster in survivors.Members.Where(m => m.Health.CanFight))
        {
            var before = opening.Members.FirstOrDefault(m => m.Id == caster.Id);
            if (before == null || before.Health.Stamina > caster.Health.Stamina || before.Health.Wounds > caster.Health.Wounds ||
                !Cast(town, caster.Id, Missile, tick, ref trip, ref dice, protectedTarget)) continue;
            int damage = 0;
            for (int level = town.Progress(caster.Id).Person.Level; level > 0; level--) damage += dice.Roll(3);
            hits.Add((caster.Id, damage));
        }
        return hits.ToImmutable();
    }
}
