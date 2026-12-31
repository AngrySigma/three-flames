using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Simulation;
using Tavern.Core.Town;

namespace Tavern.Core.Expeditions;

public static class RegionalFind
{
    // Embedded sites keep their own rates. Changing the campaign file must not
    // change the value of an existing expedition or invalidate an old receipt.
    public static int Rate(DungeonSite site, string region) =>
        site.Rooms.FirstOrDefault(r => r.Id == region) is { FindRate: > 0 } room
            ? room.FindRate : Rate(region);

    // Rates for saves made before they were authored on individual regions.
    public static int Rate(string region) => region switch
    {
        "split-workings" => 3,
        "hanging-pasture" or "bellwater" => 5,
        "kiln-bank" => 8,
        "blue-larder" => 10,
        "white-shore" => 12,
        "engine-cradle" => 16,
        _ => 0
    };

    public static string Id(int departure, int tick, int index, string source) =>
        $"regional:{departure}:{tick}:{index}:{source}";
}

internal sealed partial class MegadungeonWatch
{
    private bool Knows(string cue)
    {
        bool Matches(Observation o) => o.Action switch
        {
            "DungeonCue" => o.Subject == cue,
            "DungeonRoomMapped" => site.Rooms.Any(r => r.Id == o.Subject && r.Cue.Id == cue),
            "DungeonPassageMapped" => site.Edges.Any(e => e.Id == o.Subject && e.Cue.Id == cue),
            _ => false
        };
        return group.Log.Any(Matches) || town.Expeditions.Where(e => e.Beneath != null)
            .Select(town.ReportedEntry).SelectMany(e => e.Reports)
            .Any(r => r.ReturnTick < trip.Entry.DepartureTick && r.Log.Any(Matches));
    }

    private bool Available(DungeonRequirement? rule) => rule == null ||
        rule.Set.All(flags.Contains) && !rule.Clear.Any(flags.Contains) &&
        (rule.KnownCue == null || Knows(rule.KnownCue)) && DungeonDelve.PartyMeets(town, group, rule);

    private ImmutableArray<ActionContribution> Preference(string? purpose) =>
        DungeonDelve.Preference(purpose, trip.Entry.Briefing, false);

    // Use only visible approaches. Outcome effects and the contents of a hiding
    // place must never influence a choice. Each personality can vote once.
    private static IEnumerable<string> Actions(DungeonOption option)
    {
        if (option.Spell != null) yield return "Cast";
        switch (option.Purpose)
        {
            case "treasure": yield return "take"; break;
            case "rescue": yield return "release"; break;
            case "safe": yield return "take-cover"; break;
            case "risk": yield return "Hold"; break;
            case "withdraw": yield return "withdraw"; yield return "leave"; break;
        }
        switch (option.Check?.Kind)
        {
            case "search": yield return "search"; yield return "examine"; break;
            case "tinkering" or "sleight-of-hand": yield return "PickLock"; break;
            case "architecture": yield return "read-the-fault"; break;
            case "doors" or "strength": yield return "force-catch"; break;
            case "leadership": yield return "ExchangeWords"; break;
            case "climb": yield return "cross"; break;
        }
        if (option.Requires is not { Equipment.IsDefault: false } rule) yield break;
        var needs = rule.Equipment.SelectMany(k => k.AllOf);
        if (needs.Any(n => n.Consume && n.AnyOf.Any(i => i is "rations" or "lard"))) yield return "give-provisions";
        if (needs.Any(n => n.AnyOf.Contains("rope"))) yield return "rig-hoist";
    }

    private void ResolveStage(string id)
    {
        var stage = site.Stages.Single(s => s.Id == id);
        var options = stage.Options.Where(o => Available(o.Requires) &&
            (o.Spell == null || SpellPreparation.Caster(town, group, o.Spell, tick, trip) != null)).ToArray();
        if (options.Length == 0) return;
        var choices = PersonalChoices.Weigh([.. options.Select(o => new WeightedAction(o.Id, o.Weight, Preference(o.Purpose)))],
            group.Members.Where(m => m.Health.Mobile && !m.Health.Retired).Select(m => m.Id), town, id, lit,
            key => Actions(options.Single(o => o.Id == key)));
        var selected = Draw(id, choices);
        var option = options.Single(o => o.Id == selected);
        if (option.Spell is { } spell)
        {
            var caster = SpellPreparation.TryCast(town, group, spell, tick, new("Opportunity", 1), false, ref trip, ref dice);
            Note(option.Id, "{actor} cast " + spell + ".", actor: caster);
        }
        foreach (var supply in DungeonDelve.MatchEquipment(town, group, option.Requires?.Equipment ?? default))
        {
            group = ExpeditionTravel.UseSupply(group, supply, tick, journey.Region);
            trip = trip with { UsedSupplies = trip.UsedSupplies.Add(supply) };
        }

        var outcome = option.Result;
        if (option.Check != null)
        {
            var (passed, natural) = DungeonDelve.ResolveFieldCheck(town, group, option.Check, option.Requires, ref dice);
            if (natural == 6 && option.OnNaturalSix != null) outcome = option.OnNaturalSix;
            else if (!passed) outcome = option.Failure!;
        }

        foreach (var effect in outcome.Effects)
        {
            switch (effect.Kind)
            {
                case "set-flag":
                    if (flags.Add(effect.Id)) journey = journey with { Flags = journey.Flags.Add(effect.Id) };
                    break;
                case "report":
                    Note(effect.Id, effect.Value!);
                    break;
                case "expose" when claimed.Add(effect.Id):
                    var item = site.Pickups.Single(p => p.Id == effect.Id);
                    journey = journey with { Claimed = journey.Claimed.Add(item.Id) };
                    Take(new(item.Id, item.Kind == "coins" ? LootKind.Coins : LootKind.Valuable, item.Silver),
                        "We took " + item.Name + ".");
                    break;
                case "regional-find":
                    int silver = (dice.Roll(6) + dice.Roll(6)) * RegionalFind.Rate(site, journey.Region);
                    string find = RegionalFind.Id(trip.Entry.DepartureTick, tick, group.Log.Length, effect.Id);
                    Take(new(find, LootKind.Valuable, silver), $"{effect.Value} It was worth {silver} Sechser.");
                    break;
                case "damage":
                    int damage = 0;
                    for (int i = 0; i < effect.Damage!.Dice; i++) damage += dice.Roll(effect.Damage.Faces);
                    Hurt(group.Members.First(m => m.Health.Mobile), damage, effect.Id, effect.Value!, effect.Damage.DirectWounds);
                    if (group.Activity == Activity.Stranded) return;
                    break;
            }
        }
    }

    private void Take(RecoveredLoot loot, string text)
    {
        var carrier = group.Members.First(m => m.Health.Mobile);
        group = group with { Members = group.Members.Replace(carrier, carrier with { Loot = carrier.Loot.Add(loot) }) };
        Note(loot.Id, text, "DungeonPickupTaken", carrier.Id, loot.SilverValue);
    }
}
