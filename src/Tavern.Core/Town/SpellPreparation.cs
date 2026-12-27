using System;
using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;

namespace Tavern.Core.Town;

public static class SpellPreparation
{
    public const string Fall = "Feather Fall", Missile = "Magic Missile", Light = "Light",
        Sleep = "Sleep", Knock = "Knock";

    public static bool Supported(string spell) => spell is Fall or Missile or Light or Sleep or Knock;

    private static int Slots(int level, int tier) => Math.Clamp(level - 2 * (tier - 1), 0, 2);

    private static ImmutableArray<string> Prepared(TownState town, string actor) =>
        town.PreparedSpells.TryGetValue(actor, out var first)
            ? town.AdditionalPreparedSpells.TryGetValue(actor, out var rest) ? rest.Insert(0, first) : [first]
            : [];

    public static bool ValidLoadouts(TownState town)
    {
        if (town.PreparedSpells == null || town.AdditionalPreparedSpells == null ||
            town.AdditionalPreparedSpells.Any(p => !town.PreparedSpells.ContainsKey(p.Key) || p.Value.IsDefaultOrEmpty))
            return false;
        foreach (var actor in town.PreparedSpells.Keys)
        {
            if (!town.IsHired(actor) || town.Applicant(actor)?.Class != "Magic-User") return false;
            var wizard = town.Progress(actor).Person;
            var spells = Prepared(town, actor);
            if (spells.Any(s => !Supported(s) || !wizard.Spellbook.Contains(s)) ||
                spells.GroupBy(WizardResearch.SpellLevel).Any(g => g.Count() > Slots(wizard.Level, g.Key)))
                return false;
        }
        return true;
    }

    private static TownState Replace(TownState town, string actor, ImmutableArray<string> spells) => town with
    {
        PreparedSpells = spells.IsEmpty ? town.PreparedSpells.Remove(actor) : town.PreparedSpells.SetItem(actor, spells[0]),
        AdditionalPreparedSpells = spells.Length < 2 ? town.AdditionalPreparedSpells.Remove(actor) :
            town.AdditionalPreparedSpells.SetItem(actor, spells.RemoveAt(0))
    };

    internal static TownState CloseWatch(TownState town)
    {
        if (!town.PreparedSpells.IsEmpty)
            foreach (var trip in town.Expeditions)
                foreach (var decision in trip.Decisions.Reverse().TakeWhile(d => d.Tick == town.Tick))
                    if (decision is { Context: "ExpeditionSpell", Actor: { } actor } && Supported(decision.Selection.Action))
                        town = Replace(town, actor, Prepared(town, actor).Remove(decision.Selection.Action));

        // A whole night in town followed by an uninterrupted morning of study.
        // On the road, dawn never clears an unused preparation.
        if (town.Tick < 5 || town.Tick % 4 != 1) return town;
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
            var dice = new Dice(town.CampaignSeed ^ ((ulong)town.Tick << 32));
            foreach (char c in id) dice = new Dice(unchecked((dice.State ^ c) * 1099511628211UL));
            var ready = ImmutableArray.CreateBuilder<string>();
            foreach (var tier in wizard.Spellbook.Where(Supported).Distinct().GroupBy(WizardResearch.SpellLevel).OrderBy(g => g.Key))
            {
                ImmutableArray<WeightedAction> choices = [.. tier.Select(s => new WeightedAction(s, 1, []))];
                for (int i = 0; i < Slots(wizard.Level, tier.Key); i++)
                    ready.Add(WeightedDecision.Draw(choices, ref dice)!.Action);
            }
            town = Replace(town, id, ready.ToImmutable());
        }
        return town;
    }

    // Only this watch's decisions are pending. Earlier watches already debited the save.
    private static ImmutableArray<string> Available(TownState town, Traveller member, TravelGroup group, int tick, Expedition trip)
    {
        if (!member.Health.CanFight || !town.PreparedSpells.ContainsKey(member.Id) ||
            QuarryDelve.TravellerLoad(member, town, group.MarketGear, true, true) > 2) return [];
        var remaining = Prepared(town, member.Id);
        foreach (var d in trip.Decisions.Reverse().TakeWhile(d => d.Tick == tick))
            if (d.Context == "ExpeditionSpell" && d.Actor == member.Id && Supported(d.Selection.Action))
                remaining = remaining.Remove(d.Selection.Action);
        return remaining;
    }

    internal static int ReserveLight(TownState town, TravelGroup group, int tick, Expedition trip) =>
        town.PreparedSpells.IsEmpty ? 0 : group.Members.Sum(m =>
            Available(town, m, group, tick, trip).Sum(s => s == Light ? 3 * town.Progress(m.Id).Person.Level : 0));

    internal static string? Caster(TownState town, TravelGroup group, string spell, int tick, Expedition trip) =>
        group.Members.FirstOrDefault(m => Available(town, m, group, tick, trip).Contains(spell))?.Id;

    // A personal inclination to cast applies equally to each eligible spell.
    // Keep the actual names in the replay so expenditure is unambiguous.
    private static string Choose(TownState town, string actor, int tick, ImmutableArray<WeightedAction> casts,
        bool maySave, ref Expedition trip, ref Dice dice)
    {
        if (maySave)
        {
            var votes = PersonalChoices.Weigh([new("Cast", 1, []), new("Save", 1, [])], [actor], town);
            casts = [.. casts.Select(c => c with { Contributions = c.Contributions.AddRange(votes[0].Contributions) }), votes[1]];
        }
        return Expedition.Decide(ref trip, tick, "ExpeditionSpell", actor, casts, ref dice).Action;
    }

    // One choice per obstacle, even with multiple copies or casters.
    internal static string? TryCast(TownState town, TravelGroup group, string spell, int tick,
        ActionContribution reason, bool maySave, ref Expedition trip, ref Dice dice)
    {
        if (Caster(town, group, spell, tick, trip) is not { } caster) return null;
        var cast = new WeightedAction(spell, 1, reason.Weight == 0 ? [] : [reason]);
        return Choose(town, caster, tick, [cast], maySave, ref trip, ref dice) == spell ? caster : null;
    }

    internal static int Illuminate(TownState town, ref TravelGroup group, int tick, string location,
        ref Expedition trip, ref Dice dice)
    {
        if (TryCast(town, group, Light, tick, new("Darkness", 1), false, ref trip, ref dice) is not { } caster)
            return 0;
        int turns = 3 * town.Progress(caster).Person.Level;
        group = group.Observe(tick, "CastLight", location, caster, value: turns);
        return turns;
    }

    internal sealed record CombatCast(string Caster, int Damage, int SleepCapacity, int Duration);

    internal static ImmutableArray<CombatCast> Combat(TownState town, TravelGroup opening,
        TravelGroup survivors, int tick, bool visible, bool protectedTarget, bool sleepImmune, int hitDice, int standing,
        ref Expedition trip, ref Dice dice)
    {
        if (town.PreparedSpells.IsEmpty) return [];
        var casts = ImmutableArray.CreateBuilder<CombatCast>();
        foreach (var caster in survivors.Members)
        {
            var spells = Available(town, caster, survivors, tick, trip);
            if (spells.IsEmpty) continue;
            var before = opening.Members.FirstOrDefault(m => m.Id == caster.Id);
            if (before == null || before.Health.Stamina > caster.Health.Stamina || before.Health.Wounds > caster.Health.Wounds)
                continue;
            // Melee has closed by the spell phase. Targets are within short range.
            var choices = ImmutableArray.CreateBuilder<WeightedAction>();
            if (visible && spells.Contains(Missile))
                choices.Add(new(Missile, 1, protectedTarget ? [new("ArmouredTarget", 4)] : []));
            if (spells.Contains(Sleep) && !sleepImmune && hitDice <= 4)
                choices.Add(new(Sleep, 1, standing > 1 ? [new("MultipleThreats", 4)] : []));
            if (choices.Count == 0) continue;
            var selected = Choose(town, caster.Id, tick, choices.ToImmutable(), true, ref trip, ref dice);
            if (selected == Sleep)
                casts.Add(new(caster.Id, 0, (dice.Roll(8) + dice.Roll(8)) / Math.Max(1, hitDice), dice.Roll(4)));
            else if (selected == Missile)
            {
                int damage = 0;
                for (int level = town.Progress(caster.Id).Person.Level; level > 0; level--) damage += dice.Roll(3);
                casts.Add(new(caster.Id, damage, 0, 0));
            }
        }
        return casts.ToImmutable();
    }
}
