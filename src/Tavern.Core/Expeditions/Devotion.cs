using System.Linq;
using Tavern.Core.Simulation;
using Tavern.Core.Town;

namespace Tavern.Core.Expeditions;

// Per person, never per branch. Tick is the close of the watch of the invocation.
public sealed record Devotion(string Person, int Tick, bool Locked = false, int Points = 0, bool Granted = false)
{
    public static Devotion AtBoundary(TownState town, string id) =>
        Today(town.Expeditions.Reverse().SelectMany(t => t.Prayers).FirstOrDefault(p => p.Person == id),
            id, town.Tick + 1);

    private static Devotion Today(Devotion? record, string id, int tick) =>
        record != null && (record.Tick - 1) / 4 == (tick - 1) / 4 ? record : new(id, tick);

    internal static Devotion Current(TownState town, Expedition trip, string id, int tick)
    {
        var record = trip.Prayers.FirstOrDefault(p => p.Person == id) ??
            town.Expeditions.Reverse().SelectMany(t => t.Prayers).FirstOrDefault(p => p.Person == id);
        return Today(record, id, tick);
    }

    internal void Update(ref Expedition trip) =>
        trip = trip with { Prayers = trip.Prayers.RemoveAll(p => p.Person == Person).Add(this) };

    public static string? Blessing(TownState town, string id)
    {
        if (town.Applicant(id)?.Class != "Cleric") return null;
        ulong seed = town.CampaignSeed ^ 0x424C455353UL;
        foreach (char c in id) seed = unchecked((seed ^ c) * 1099511628211UL);
        return new Dice(seed).Roll(2) == 1 ? "Healing" : "Protection";
    }
}

internal sealed partial class DungeonDelve
{
    private void TendWounds()
    {
        if (!group.Members.Any(Injured)) return;
        var cleric = group.Members.FirstOrDefault(m => m.Health.CanFight &&
            Devotion.Blessing(town, m.Id) == "Healing" && !Devotion.Current(town, trip, m.Id, tick).Locked);
        if (cleric != null && Decide("DungeonInvoke", [new("Healing", 3, []), new("Save", 1, [])], cleric.Id) == "Healing")
        {
            int roll = dice.Roll(6);
            if (roll == 1)
            {
                var prayer = Devotion.Current(town, trip, cleric.Id, tick);
                (prayer with { Locked = true }).Update(ref trip);
                Observe("DungeonReport", "healing", "{actor}’s prayer went unanswered.", cleric.Id);
            }
            else
            {
                group = group with { Members = [.. group.Members.Select(m => Injured(m) ? Heal(m, 1) : m)] };
                Observe("DungeonReport", "healing", "{actor} invoked Healing for the wounded.", cleric.Id);
            }
        }
        if (group.Members.Where(Injured).OrderBy(m => m.Health.Wounds).FirstOrDefault() is { } target &&
            SpellPreparation.TryCast(town, group, "Cure Light Wounds", tick, new("Wounded", 2),
                true, ref trip, ref dice) is { } caster)
        {
            var healed = Heal(target, dice.Roll(6) + town.Progress(caster).Person.Level);
            group = group with { Members = group.Members.Replace(target, healed) };
            Observe("DungeonReport", "cure", "{actor} cast Cure Light Wounds on " +
                town.Progress(target.Id).Person.Name + ".", caster, value: healed.Health.Wounds - target.Health.Wounds);
        }

        static bool Injured(Traveller m) => m.Health is { Retired: false, Wounds: >= -2 } && m.Health.NeedsTreatment;
        static Traveller Heal(Traveller m, int amount)
        {
            int wounds = System.Math.Min(m.Health.MaxWounds, m.Health.Wounds + amount);
            return m with { Health = m.Health with { Wounds = wounds, Mobile = wounds > 0 } };
        }
    }

    private int BlessCheck(string actor, int chance)
    {
        if (chance >= 6 || chance < 0) return chance;
        var grant = Devotion.Current(town, trip, actor, tick);
        if (!grant.Granted && SpellPreparation.TryCast(town, group, "Bless", tick,
            new("Skill", 1), true, ref trip, ref dice) is { } caster)
        {
            grant = grant with { Granted = true, Points = dice.Roll(6) + town.Progress(caster).Person.Level };
            grant.Update(ref trip);
            Observe("DungeonReport", "bless", "{actor} blessed " + town.Progress(actor).Person.Name + ".", caster);
        }
        if (grant.Points == 0 || Decide("DungeonBlessSpend", [new("Keep", 1, []), new("Spend", 1, [])], actor) == "Keep")
            return chance;
        (grant with { Points = grant.Points - 1 }).Update(ref trip);
        return chance + 1;
    }
}
