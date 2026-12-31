using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Simulation;
using Tavern.Core.Town;
using Tavern.Core.World;

namespace Tavern.Core.Expeditions;

public sealed record RegionalSection(string Name, string Cue, string Check, string Tool,
    string Spell, string Success, string Failure);
public sealed record SurfaceJob(string Cue, string Check, string Tool, string Success);

public static class RegionalFind
{
    public const string Surface = "surface-job";
    public const string Section = "inner-cache";
    public const string Spoils = "spoils";
    public const int SurfaceRate = 100;

    internal static bool ValidRoom(string site, DungeonRoom room)
    {
        if (room.Depth == 0)
            return room.Surface.IsDefault && room.Sections.IsDefault &&
                (room.FindRate == 0 || site == MegadungeonEntrances.SiteId && room.FindRate is >= 1 and <= 100);
        static bool Check(string check) => check is "search" or "climb" or "doors" or "tinkering" or
            "architecture" or "sleight-of-hand" or "leadership";
        static bool Tool(string tool) => tool is "pole" or "rope" or "lantern" or "specialists-tools" or "crowbar";
        static bool Text(string value) => !string.IsNullOrWhiteSpace(value);
        return site == MegadungeonEntrances.SiteId && room.Depth is >= 1 and <= 5 && room.FindRate is >= 1 and <= 2000 &&
            !room.Sections.IsDefault && room.Sections.Length == 3 && room.Sections.All(s => s != null &&
                Text(s.Name) && Text(s.Cue) && Check(s.Check) && Tool(s.Tool) && Text(s.Success) && Text(s.Failure) &&
                Text(s.Spell) && SpellPreparation.CanStudy(s.Spell)) &&
            (MegadungeonEntrances.All.Any(e => e.RegionId == room.Id)
                ? !room.Surface.IsDefault && room.Surface.Length == 20 && room.Surface.All(j => j != null &&
                    Text(j.Cue) && Check(j.Check) && Tool(j.Tool) && Text(j.Success))
                : room.Surface.IsDefault);
    }

    // Subtable for a successful search. The top tier remains below the unique lens.
    public static (int Multiple, LootKind Kind, string Name) Grade(int face) => face switch
    {
        >= 1 and <= 50 => (1, LootKind.Coins, "loose silver"),
        >= 51 and <= 75 => (2, LootKind.Jewels, "a small garnet"),
        >= 76 and <= 90 => (4, LootKind.Coins, "a roll of gold coins"),
        >= 91 and <= 97 => (8, LootKind.Jewels, "a matched pair of sapphires"),
        >= 98 and <= 99 => (16, LootKind.Jewels, "a fiery ruby on a gold chain"),
        100 => (24, LootKind.Valuable, "a platinum brooch set with diamonds"),
        _ => throw new System.ArgumentOutOfRangeException(nameof(face))
    };

    public static LootKind? KindFor(DungeonRoom room, int amount, bool surface)
    {
        if (room.Depth == 0)
        {
            int oldRate = room.FindRate > 0 ? room.FindRate : Rate(room.Id);
            return oldRate > 0 && amount % oldRate == 0 && amount / oldRate is >= 2 and <= 12
                ? LootKind.Valuable : null;
        }
        int rate = surface ? SurfaceRate : room.FindRate;
        foreach (int face in new[] { 1, 51, 76, 91, 98, 100 })
        {
            var grade = Grade(face);
            if (grade.Multiple * rate == amount) return grade.Kind;
        }
        return null;
    }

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
                    AwardFind(effect.Id, effect.Value!);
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

    private void AwardFind(string source, string account)
    {
        int value;
        LootKind kind;
        if (Here.Depth == 0)
        {
            value = (dice.Roll(6) + dice.Roll(6)) * RegionalFind.Rate(site, journey.Region);
            kind = LootKind.Valuable;
        }
        else
        {
            var grade = RegionalFind.Grade(dice.Roll(100));
            value = grade.Multiple * (source == RegionalFind.Surface ? RegionalFind.SurfaceRate : Here.FindRate);
            kind = grade.Kind;
            account += $" The haul appraised as {grade.Name}.";
        }
        string id = RegionalFind.Id(trip.Entry.DepartureTick, tick, group.Log.Length, source);
        Take(new(id, kind, value), $"{account} It was worth {value} Sechser.");
    }

    private void Take(RecoveredLoot loot, string text)
    {
        var carrier = Here.Depth == 0 ? group.Members.First(m => m.Health.Mobile) :
            group.Members.Where(m => m.Health.Mobile).OrderBy(m => m.Loot.Length).First();
        group = group with { Members = group.Members.Replace(carrier, carrier with { Loot = carrier.Loot.Add(loot) }) };
        Note(loot.Id, text, "DungeonPickupTaken", carrier.Id, loot.SilverValue);
    }
}
