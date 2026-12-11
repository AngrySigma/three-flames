using System;
using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;

namespace Tavern.Core.Town;

public sealed record PartyDraft(ImmutableArray<string> MemberIds, ImmutableArray<string> SupplyIds);
public sealed record Carrier(Adventurer Member, ImmutableArray<Item> Supplies, int LoadPoints, int FeetPerTurn);
public sealed record PreparedParty(ImmutableArray<Carrier> Formation, int FeetPerTurn)
{
    public ImmutableArray<EmployerGroup> EmployerGroups { get; init; } = [];
}
public sealed record ResearchInterruption(string WizardId, string Subject, int WatchesLost)
{
    public int SilverAlreadySpent { get; init; }
}
public sealed record PartyPreview(PreparedParty? Party, string? Error)
{
    public ImmutableArray<ResearchInterruption> ResearchInterruptions { get; init; } = [];
    public ImmutableArray<MarketOffer> Purchases { get; init; } = [];
    public ImmutableArray<ContractExtension> ContractExtensions { get; init; } = [];
    public long ExpectedReturnTick { get; init; }
    public long CostKreuzer => Purchases.Sum(p => (long)p.PriceKreuzer) +
        PlaytestEconomy.KreuzerPerSechser * ContractExtensions.Sum(e => (long)e.PriceSechser);
}

public static class PartyPreparation
{
    public static PartyPreview Preview(TownState state, PartyDraft draft, string destination = Expedition.Quarry)
    {
        if (draft is null || draft.MemberIds.IsDefaultOrEmpty)
            return new(null, "Select one to four available adventurers.");
        if (draft.MemberIds.Distinct().Count() != draft.MemberIds.Length)
            return new(null, "An adventurer can only occupy one place.");
        if (draft.MemberIds.Any(id => id == null || !state.CanDepart(id)))
            return new(null, "Select only adventurers available in town.");
        if (draft.SupplyIds.IsDefault || draft.SupplyIds.Distinct().Count() != draft.SupplyIds.Length)
            return new(null, "Select each town supply at most once.");

        var members = draft.MemberIds.Select(id => state.Progress(id).Person).OrderBy(person => person.Role).ToArray();
        var employerError = Retainers.Organize(state, members, out var employerGroups);
        if (employerError != null) return new(null, employerError);
        var purchases = PlaytestEconomy.Available(state).Where(o => draft.SupplyIds.Contains(o.Item.Id)).ToImmutableArray();
        var supplies = state.TownStock().Concat(purchases.Select(p => p.Item)).Where(item => draft.SupplyIds.Contains(item.Id)).ToArray();
        if (supplies.Length != draft.SupplyIds.Length) return new(null, "A selected supply is unavailable.");
        long expectedReturn = state.EstimateReturn(destination, (long)state.Tick + 1);
        var extensions = state.FirstPlayable ? members.Where(m => state.Negotiations[m.Id].PaidThroughTick < expectedReturn)
            .Select(m => new ContractExtension(m.Id, PlaytestEconomy.WeeklyPay(m.Id, state.Negotiations[m.Id].Terms))).ToImmutableArray() : [];
        var preview = new PartyPreview(Pack(members, supplies) with { EmployerGroups = employerGroups }, null)
        {
            ExpectedReturnTick = expectedReturn,
            Purchases = purchases,
            ContractExtensions = extensions
        };
        return preview.CostKreuzer > 0 && preview.CostKreuzer > state.TreasuryKreuzer()
            ? preview with { Error = "The treasury cannot cover preparation costs." } : preview;
    }

    private readonly record struct Load(int Ordinary, int Points)
    {
        public Load Add(Item item) => item.Load switch
        {
            LoadKind.Ordinary => this with { Ordinary = Ordinary + 1 },
            LoadKind.HeavyArmour => this with { Points = Points + 2 },
            LoadKind.Oversized or LoadKind.MetalArmour => this with { Points = Points + 1 },
            _ => throw new ArgumentOutOfRangeException(nameof(item))
        };

        public int Total(Adventurer member) => Points + Ordinary / (5 + member.StrengthModifier);
    }

    internal static int LoadPoints(Adventurer member, System.Collections.Generic.IEnumerable<Item> supplies) =>
        member.Equipped.Concat(supplies).Aggregate(new Load(), (load, item) => load.Add(item)).Total(member);

    public static int FeetPerTurn(int points) => points switch
    {
        < 0 => throw new ArgumentOutOfRangeException(nameof(points)),
        <= 1 => 120, 2 => 90, 3 => 60, 4 => 30, _ => 0
    };

    private static PreparedParty Pack(Adventurer[] members, Item[] supplies)
    {
        var loads = members.Select(m => m.Equipped.Aggregate(new Load(), (load, item) => load.Add(item))).ToArray();
        var carriers = new int[supplies.Length];
        var bestCarriers = new int[supplies.Length];
        var bestScore = (int.MaxValue, int.MaxValue);

        // Compare complete plans for the small stock of fixture supplies so a
        // locally attractive carrier cannot force a slower pace for a later item.
        void Assign(int itemIndex)
        {
            if (itemIndex == supplies.Length)
            {
                int worst = 0, total = 0;
                for (int i = 0; i < members.Length; i++)
                {
                    int points = loads[i].Total(members[i]);
                    worst = Math.Max(worst, points);
                    total += points;
                }
                var score = (worst, total);
                if (score.CompareTo(bestScore) < 0)
                {
                    bestScore = score;
                    carriers.CopyTo(bestCarriers, 0);
                }
                return;
            }

            for (int i = 0; i < members.Length; i++)
            {
                if (members[i].Role == FormationRole.Support && supplies[itemIndex].Id is not ("torch" or "lantern"))
                    continue;
                var before = loads[i];
                loads[i] = before.Add(supplies[itemIndex]);
                carriers[itemIndex] = i;
                Assign(itemIndex + 1);
                loads[i] = before;
            }
        }

        Assign(0);
        var formation = ImmutableArray.CreateBuilder<Carrier>(members.Length);
        for (int i = 0; i < members.Length; i++)
        {
            var carried = supplies.Where((_, j) => bestCarriers[j] == i).ToImmutableArray();
            int points = carried.Aggregate(loads[i], (load, item) => load.Add(item)).Total(members[i]);
            formation.Add(new(members[i], carried, points, FeetPerTurn(points)));
        }
        return new(formation.MoveToImmutable(), FeetPerTurn(bestScore.Item1));
    }
}
