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

    public static bool Supported(string spell) => WizardResearch.SpellLevel(spell) > 0;
    // No viable dive or sustained dispellable enchantment in the reviewed sites.
    public static bool CanStudy(string spell) => Supported(spell) && spell is not ("Water Breathing" or "Dispel Magic");
    public static ImmutableArray<string> Miracles => SpellCatalogue.Current.Miracles;
    public static string Context(string spell) => SpellCatalogue.Current.Context(spell);
    private static bool FieldSpell(string spell) => spell != "Identify" && (Supported(spell) || Miracles.Contains(spell));

    public static int Slots(Adventurer person, int tier) => person.Class == "Cleric"
        ? Math.Clamp(person.Level - 1 - 2 * (tier - 1), 0, 2) : Slots(person.Level, tier);

    private static int Slots(int level, int tier) => Math.Clamp(level - 2 * (tier - 1), 0, 2);

    public static ImmutableArray<string> Prepared(TownState town, string actor) =>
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
            if (!town.IsHired(actor) || town.Applicant(actor)?.Class is not ("Magic-User" or "Cleric")) return false;
            var wizard = town.Progress(actor).Person;
            var spells = Prepared(town, actor);
            if (wizard.Class == "Cleric")
            {
                if (spells.Any(s => !Miracles.Contains(s)) || spells.Length > Slots(wizard, 1)) return false;
            }
            else if (spells.Any(s => !Supported(s) || !wizard.Spellbook.Contains(s)) ||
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
                    if (decision is { Context: "ExpeditionSpell", Actor: { } actor } && FieldSpell(decision.Selection.Action))
                        town = Replace(town, actor, Prepared(town, actor).Remove(decision.Selection.Action));

        // A whole night in town followed by an uninterrupted morning of study.
        // On the road, dawn never clears an unused preparation.
        if (town.Tick < 5 || town.Tick % 4 != 1) return town;
        int night = town.Tick - 2;
        foreach (var (id, contract) in town.Negotiations)
        {
            if (town.Applicant(id)?.Class is not ("Magic-User" or "Cleric") || contract.OfferTick >= night ||
                Identification.Busy(town, id, night) || !town.CanDepart(id) || town.Expeditions.Any(t => t.Entry.Roster.Contains(id) &&
                    t.Entry.Reports.Any(r => r.ReturnTick > night && r.Returned.Any(m => m.Id == id))) ||
                town.Research.Any(a => a.Period.WizardId == id && (a.Period.EndTick == null || a.Period.EndTick > night)))
                continue;
            var wizard = town.Progress(id).Person;
            bool prayer = wizard.Class == "Cleric";
            if (!prayer && !wizard.Equipped.Any(i => i.Id == "book" || i.Id == id + "-book")) continue;
            var dice = new Dice(town.CampaignSeed ^ ((ulong)town.Tick << 32));
            foreach (char c in id) dice = new Dice(unchecked((dice.State ^ c) * 1099511628211UL));
            if (prayer) dice = new Dice(dice.State ^ 0x505241594552UL);
            var ready = ImmutableArray.CreateBuilder<string>();
            var subjects = prayer ? Miracles : wizard.Spellbook.Where(s => CanStudy(s) &&
                (s != "Identify" || Identification.Blocker(town, wizard) == null));
            foreach (var tier in subjects.Distinct().GroupBy(s => prayer ? 1 : WizardResearch.SpellLevel(s)).OrderBy(g => g.Key))
            {
                ImmutableArray<WeightedAction> choices = [.. tier.Select(s => new WeightedAction(s, 1, []))];
                for (int i = 0; i < Slots(wizard, tier.Key) && !choices.IsEmpty; i++)
                {
                    string selected = WeightedDecision.Draw(choices, ref dice)!.Action;
                    ready.Add(selected);
                    // One uninterrupted job at a time. A second copy could not be used.
                    if (selected == "Identify") choices = choices.RemoveAll(c => c.Id == selected);
                }
            }
            if (ready.Remove("Identify") && Identification.Target(town) is { } item)
                town = Identification.Begin(town, id, item);
            town = Replace(town, id, ready.ToImmutable());
        }
        return town;
    }

    // Only this watch's decisions are pending. Earlier watches already debited the save.
    private static ImmutableArray<string> Available(TownState town, Traveller member, TravelGroup group, int tick, Expedition trip)
    {
        if (!member.Health.CanFight || !town.PreparedSpells.ContainsKey(member.Id) ||
            QuarryDelve.TravellerLoad(member, town, group.MarketGear, true, true) > 2) return [];
        if (town.Applicant(member.Id)?.Class == "Cleric" && (!HasSymbol(town, group) ||
            Devotion.Current(town, trip, member.Id, tick).Locked)) return [];
        var remaining = Prepared(town, member.Id);
        foreach (var d in trip.Decisions.Reverse().TakeWhile(d => d.Tick == tick))
            if (d.Context == "ExpeditionSpell" && d.Actor == member.Id && FieldSpell(d.Selection.Action))
                remaining = remaining.Remove(d.Selection.Action);
        return remaining;
    }

    public static bool IsSymbol(string id) =>
        PlaytestEconomy.SupplyKind(id) is "holy-symbol-wood" or "holy-symbol-steel" or "holy-symbol-silver";

    private static bool HasSymbol(TownState town, TravelGroup group) =>
        group.Members.Any(m => m.Health.Mobile && (m.Supplies.Any(IsSymbol) ||
            m.WithCurrentKit(town).Equipped.Any(i => IsSymbol(i.Id))));

    internal static int ReserveLight(TownState town, TravelGroup group, int tick, Expedition trip, bool includeGlow = false) =>
        town.PreparedSpells.IsEmpty ? 0 : group.Members.Sum(m =>
            Available(town, m, group, tick, trip).Sum(s => s == Light ? 3 * town.Progress(m.Id).Person.Level :
                includeGlow && s == "Faerie Fire" ? 1 : 0));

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

    internal sealed class CombatEffects
    {
        public System.Collections.Generic.HashSet<string> Shields { get; } = new();
        public string? Enlarged { get; private set; }
        private int glowThrough;
        public bool Glowing(int round) => round <= glowThrough;
        public int Defence(string id) => (Shields.Contains(id) ? 3 : 0) - (Enlarged == id ? 1 : 0);

        public void Apply(CombatCast cast, TownState town, TravelGroup group, int round)
        {
            switch (cast.Effect)
            {
                case "Shield": Shields.Add(cast.Caster); break;
                case "Faerie Fire": glowThrough = round + 2 * town.Progress(cast.Caster).Person.Level; break;
                case "Enlarge": Enlarged = group.Members.First(m => m.Health.CanFight).Id; break;
            }
        }
    }

    internal sealed record CombatCast(string Caster, int Damage, int SleepCapacity, int Duration, string? Effect = null);

    internal static ImmutableArray<CombatCast> Combat(TownState town, TravelGroup opening,
        TravelGroup survivors, int tick, bool visible, bool protectedTarget, bool sleepImmune, int hitDice, int standing,
        ref Expedition trip, ref Dice dice, CombatEffects effects, int round)
    {
        if (town.PreparedSpells.IsEmpty) return [];
        bool outlined = effects.Glowing(round);
        bool enlarged = effects.Enlarged != null;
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
            if (spells.Contains("Shield") && !effects.Shields.Contains(caster.Id))
                choices.Add(new("Shield", 1, hitDice > 1 ? [new("StrongAttack", 3)] : []));
            if (!outlined && spells.Contains("Faerie Fire"))
                choices.Add(new("Faerie Fire", 1, !visible || protectedTarget ? [new("HardTarget", 4)] : []));
            if (visible && !enlarged && spells.Contains("Enlarge"))
                choices.Add(new("Enlarge", 1, []));
            if (choices.Count == 0) continue;
            var selected = Choose(town, caster.Id, tick, choices.ToImmutable(), true, ref trip, ref dice);
            if (selected is "Shield" or "Faerie Fire" or "Enlarge")
            {
                outlined |= selected == "Faerie Fire";
                enlarged |= selected == "Enlarge";
                casts.Add(new(caster.Id, 0, 0, 0, selected));
            }
            else if (selected == Sleep)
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
