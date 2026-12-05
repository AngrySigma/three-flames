using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Simulation;
using Tavern.Core.Town;

namespace Tavern.Core.Expeditions;

public enum LootKind { Coins, Jewels, Book, Equipment }

public sealed record RecoveredLoot(string Id, LootKind Kind, int SilverValue, bool QualifiesForXp = true,
    bool UsedDuringRecovery = false)
{
    public bool Divisible => Kind is LootKind.Coins or LootKind.Jewels;
    public int TreasureXp => QualifiesForXp && !UsedDuringRecovery ? SilverValue : 0;
}

// Record only victories against eligible hostile threats, at resolution. All
// witnesses carry the same fight ID through a split. Reading a journal does
// not make its finder a participant.
public sealed record Victory(string FightId, ImmutableArray<string> ParticipantIds, ImmutableArray<int> EffectiveHitDice)
{
    public int Experience => EffectiveHitDice.Sum(hd => hd switch
    {
        < 0 => throw new ArgumentOutOfRangeException(nameof(EffectiveHitDice)),
        0 => 5, 1 => 10, 2 => 25, 3 => 50, 4 => 75, 5 => 100,
        6 => 250, 7 => 500, 8 => 750, 9 => 1000, 10 => 1250, _ => 1500
    });
}

public sealed record ParticipantAward(string Id, decimal Shares, int DailyWageSilver, int TreasureXp, int CombatXp, int Silver,
    int ExperienceAfter, int LevelAfter);
public sealed record Settlement(int TavernShares, int TavernSilver, ImmutableArray<ParticipantAward> Awards,
    ImmutableArray<RecoveredLoot> CommonProperty, ImmutableArray<string> CreditedFights)
{
    public static Settlement Empty { get; } = new(0, 0, [], [], []);
}

public static class ExpeditionSettlement
{
    // Reserved for a future rule based on the expedition's dispatch roster.
    public static int TavernShares(Expedition expedition) => 3;

    internal static ReturnReport Settle(Expedition trip, TravelGroup group, ReturnReport report, TownState town, ref Dice dice)
    {
        var loot = group.Members.SelectMany(m => m.Loot).ToArray();
        int silver = loot.Where(item => item.Divisible).Sum(item => item.SilverValue);
        var shares = group.Members.ToDictionary(m => m.Id, m => town.Negotiations[m.Id].Pay.Shares);
        var treasureXp = Divide(loot.Sum(item => item.TreasureXp), shares);
        var combatXp = CreditVictories(trip.Entry, group, shares, out var credited);

        const string tavern = "tavern";
        int tavernShares = TavernShares(trip);
        var cashShares = new Dictionary<string, decimal>(shares) { [tavern] = tavernShares };
        var cash = Divide(silver, cashShares);
        var awards = ImmutableArray.CreateBuilder<ParticipantAward>();
        var members = group.Members.ToBuilder();
        for (int i = 0; i < members.Count; i++)
        {
            var member = members[i];
            var prior = town.LastAward(member.Id);
            var definition = TownFixtures.FindApplicant(member.Id)!;
            int level = prior?.LevelAfter ?? definition.Level;
            long xp = (long)(prior?.ExperienceAfter ?? 0) + treasureXp[member.Id] + combatXp[member.Id];
            // The currently supported class tables run through level six.
            if (level is >= 1 and < 6)
            {
                bool wizard = definition.Class == "Magic-User";
                int threshold = (wizard ? 2250 : 2000) << (level - 1);
                if (xp >= threshold)
                {
                    level++;
                    xp = threshold;
                    int stamina = dice.Roll(wizard ? 2 : 6);
                    int wounds = (wizard ? level == 4 : level % 2 == 0) ? 1 : 0;
                    var h = member.Health;
                    members[i] = member with { Health = h with { Stamina = h.Stamina + stamina,
                        MaxStamina = h.MaxStamina + stamina, Wounds = h.Wounds + wounds, MaxWounds = h.MaxWounds + wounds } };
                }
            }
            awards.Add(new(member.Id, shares[member.Id], town.Negotiations[member.Id].Pay.DailyWageSilver,
                treasureXp[member.Id], combatXp[member.Id],
                cash[member.Id], checked((int)xp), level));
        }
        return report with { TreasureSilver = silver, Returned = members.ToImmutable(),
            Settlement = new(tavernShares, cash[tavern], awards.ToImmutable(),
                loot.Where(item => !item.Divisible).ToImmutableArray(), credited) };
    }

    private static Dictionary<string, int> CreditVictories(LibraryEntry entry, TravelGroup group,
        Dictionary<string, decimal> shares, out ImmutableArray<string> credited)
    {
        var xp = shares.Keys.ToDictionary(id => id, _ => 0);
        var paid = entry.Reports.SelectMany(r => r.Settlement.CreditedFights).ToHashSet(StringComparer.Ordinal);
        var ids = ImmutableArray.CreateBuilder<string>();
        // Pool fights with the same eligible participants before rounding.
        var pools = group.Victories.Where(v => !paid.Contains(v.FightId) && shares.Keys.Any(v.ParticipantIds.Contains))
            .DistinctBy(v => v.FightId)
            .GroupBy(v => string.Join(',', shares.Keys.Where(v.ParticipantIds.Contains).Order(StringComparer.Ordinal)));
        foreach (var pool in pools)
        {
            var participants = shares.Where(p => pool.First().ParticipantIds.Contains(p.Key)).ToDictionary();
            foreach (var (id, amount) in Divide(pool.Sum(v => v.Experience), participants))
                xp[id] = checked(xp[id] + amount);
            ids.AddRange(pool.Select(v => v.FightId));
        }
        credited = ids.ToImmutable();
        return xp;
    }

    // Silver and XP use whole units. Allocate remaining units by largest
    // remainder, with ordinal participant ID as the reproducible tie-break.
    private static Dictionary<string, int> Divide(int amount, IReadOnlyDictionary<string, decimal> shares)
    {
        var result = shares.Keys.ToDictionary(id => id, _ => 0);
        decimal total = shares.Values.Sum();
        if (total == 0 || amount == 0) return result;
        var remainders = new List<(string Id, decimal Remainder)>();
        foreach (var (id, weight) in shares)
        {
            decimal numerator = amount * weight;
            result[id] = (int)decimal.Floor(numerator / total);
            remainders.Add((id, numerator % total));
        }
        int remaining = amount - result.Values.Sum();
        foreach (var part in remainders.OrderByDescending(r => r.Remainder).ThenBy(r => r.Id, StringComparer.Ordinal).Take(remaining))
            result[part.Id]++;
        return result;
    }
}
