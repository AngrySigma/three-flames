using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;

namespace Tavern.Core.Town;

public sealed record PartyDraft(ImmutableArray<string> MemberIds, ImmutableArray<string> SupplyIds)
{
    public ImmutableArray<SupplyQuantity> SupplyQuantities { get; init; } = [];
    // Interactive campaigns buy at Market. Existing automated orders can still request resupply.
    public bool StockOnly { get; init; }
}
public sealed record Carrier(Adventurer Member, ImmutableArray<Item> Supplies, int LoadPoints, int FeetPerTurn)
{
    public ArmourLoadout Armour { get; init; } = new(null, null, 0);
    public IEnumerable<Item> EquippedKit => Member.Equipped.Where(item => !Stowed(item));
    public IEnumerable<Item> PackedOnly => Supplies.Where(item => !Armour.InUse(item.Id)).Concat(Member.Equipped.Where(Stowed));
    private bool Stowed(Item item) => Armour.Worn != null && item.Load == LoadKind.HeavyArmour;
}
public sealed record PreparedParty(ImmutableArray<Carrier> Formation, int FeetPerTurn)
{
    public ImmutableArray<EmployerGroup> EmployerGroups { get; init; } = [];
    private IEnumerable<string> SupplyIds => Formation.SelectMany(carrier => carrier.Supplies).Select(item => item.Id);
    public ImmutableArray<SupplyQuantity> PackedSupplies => PlaytestEconomy.CountSupplies(SupplyIds);
    public int LightTurns => LightReserve.Turns(SupplyIds);
    public int LightWatches => LightReserve.Watches(SupplyIds);
}

// Unspent supplies only. The delve tracks the charge already burning.
internal static class LightReserve
{
    internal const int FlaskTurns = 24, TorchTurns = 6, FlaskWatches = 2;
    internal static int Turns(IEnumerable<string> ids) => Reserve(ids, FlaskTurns, TorchTurns);
    internal static int Watches(IEnumerable<string> ids) => Reserve(ids, FlaskWatches, 1);

    private static int Reserve(IEnumerable<string> ids, int perFlask, int perTorch)
    {
        bool lantern = false;
        int oil = 0, torches = 0;
        foreach (var id in ids)
        {
            switch (PlaytestEconomy.SupplyKind(id))
            {
                case "lantern": lantern = true; break;
                case "lamp-oil": oil++; break;
                case "torch": torches++; break;
            }
        }
        return torches * perTorch + (lantern ? oil * perFlask : 0);
    }
}
public sealed record ResearchInterruption(string WizardId, string Subject, int WatchesLost)
{
    public int SilverAlreadySpent { get; init; }
}
public sealed record PartyPreview(PreparedParty? Party, string? Error)
{
    public ImmutableArray<ResearchInterruption> ResearchInterruptions { get; init; } = [];
    public ImmutableArray<MarketOffer> Purchases { get; init; } = [];
    public ImmutableArray<SupplyPurchase> SupplyPurchases => [.. Purchases.GroupBy(p => p.SupplyId)
        .Select(group => new SupplyPurchase(group.Key, group.Count(), group.First().PriceKreuzer))];
    public ImmutableArray<ContractExtension> ContractExtensions { get; init; } = [];
    public ExpeditionBriefing? Briefing { get; init; }
    public long ExpectedReturnTick { get; init; }
    public long CostKreuzer => Purchases.Sum(p => (long)p.PriceKreuzer) +
        PlaytestEconomy.KreuzerPerSechser * ContractExtensions.Sum(e => (long)e.PriceSechser);
}

public static class PartyPreparation
{
    public static ImmutableArray<ResearchInterruption> Interruptions(TownState state, PartyDraft draft) =>
        [.. state.Research.Select(a => a.Period)
            .Where(p => p.Status == ResearchStatus.InProgress && draft.MemberIds.Contains(p.WizardId))
            .Select(p => new ResearchInterruption(p.WizardId, p.Subject, state.Tick - p.StartTick)
                { SilverAlreadySpent = p.CostSilver })
            .Concat(state.Identifications.Where(job => job.End == null && draft.MemberIds.Contains(job.Wizard))
                .Select(job => new ResearchInterruption(job.Wizard, "Identify", state.Tick - job.Start)
                    { SilverAlreadySpent = 100 }))];

    public static PartyPreview Preview(TownState state, PartyDraft draft, string destination = Expedition.Quarry,
        ExpeditionBriefing? briefing = null)
    {
        if (draft is null || draft.MemberIds.IsDefaultOrEmpty)
            return new(null, "Select one to four available adventurers.");
        if (draft.MemberIds.Distinct().Count() != draft.MemberIds.Length)
            return new(null, "An adventurer can only occupy one place.");
        if (draft.MemberIds.Any(id => id == null || !state.CanDepart(id)))
            return new(null, "Select only adventurers available in town.");
        if (draft.SupplyIds.IsDefault || draft.SupplyIds.Distinct().Count() != draft.SupplyIds.Length)
            return new(null, "Select each town supply at most once.");
        if (draft.SupplyIds.Any(string.IsNullOrEmpty) || draft.SupplyQuantities.IsDefault ||
            draft.SupplyQuantities.Any(q => q == null || string.IsNullOrEmpty(q.SupplyId) || q.Quantity <= 0) ||
            draft.SupplyQuantities.Select(q => q.SupplyId).Distinct().Count() != draft.SupplyQuantities.Length)
            return new(null, "Enter one positive quantity per supply.");

        var members = draft.MemberIds.Select(id => state.Progress(id).Person).OrderBy(person => person.Role).ToArray();
        var employerError = Retainers.Organize(state, members, out var employerGroups);
        if (employerError != null) return new(null, employerError);
        var stock = state.TownStock();
        var market = draft.StockOnly ? ImmutableArray<MarketOffer>.Empty : PlaytestEconomy.Available(state);
        var purchases = market.Where(o => draft.SupplyIds.Contains(o.Item.Id)).ToImmutableArray().ToBuilder();
        var supplies = stock.Concat(purchases.Select(p => p.Item)).Where(item => draft.SupplyIds.Contains(item.Id)).ToList();
        if (supplies.Count != draft.SupplyIds.Length) return new(null, draft.StockOnly
            ? "Pack only supplies in stock. Buy missing supplies at the Market." : "A selected supply is unavailable.");
        long total = supplies.Count + draft.SupplyQuantities.Sum(q => (long)q.Quantity);
        if (total > members.Sum(m => 5 * (5 + m.StrengthModifier) - 1))
            return new(null, "The selected expedition cannot carry that quantity.");
        if (!draft.SupplyQuantities.IsEmpty)
        {
            foreach (var requested in draft.SupplyQuantities)
            {
                if (draft.SupplyIds.Any(id => PlaytestEconomy.SupplyKind(id) == requested.SupplyId))
                    return new(null, "Choose either a quantity or individual copies of a supply.");
                var offer = market.FirstOrDefault(o => o.SupplyId == requested.SupplyId);
                var owned = stock.Where(i => PlaytestEconomy.SupplyKind(i.Id) == requested.SupplyId)
                    .Take(requested.Quantity).ToArray();
                supplies.AddRange(owned);
                if (owned.Length < requested.Quantity)
                {
                    if (draft.StockOnly) return new(null, "Too few in stock. Buy missing supplies at the Market.");
                    if (offer == null) return new(null, "A selected market supply is unavailable.");
                    var buying = PlaytestEconomy.Quote(offer, requested.Quantity - owned.Length);
                    purchases.AddRange(buying);
                    supplies.AddRange(buying.Select(p => p.Item));
                }
            }
        }
        long expectedReturn = destination == CastleForecast.SiteId ?
            CastleForecast.For((long)state.Tick + 1, briefing?.EntryWatch).ReturnTick :
            state.EstimateReturn(destination, (long)state.Tick + 1);
        var extensions = state.FirstPlayable ? members.Where(m => state.Negotiations[m.Id].PaidThroughTick < expectedReturn)
            .Select(m => new ContractExtension(m.Id, PlaytestEconomy.WeeklyPay(m, state.Negotiations[m.Id].Terms))).ToImmutableArray() : [];
        // Reserve the fitted person's load before optimizing the remaining cargo.
        // Keep the physical IDs in Supplies so staging, loss and return use the same inventory.
        var fitted = supplies.ToLookup(i => state.Market?.FittedFor(i.Id));
        var armour = members.Select(m => ArmourLoadout.For(m, fitted[m.Id].Select(i => i.Id), state.Market)).ToArray();
        var reserved = members.Select((m, index) =>
            fitted[m.Id].Where(item => armour[index].InUse(item.Id)).ToImmutableArray()).ToArray();
        foreach (var item in reserved.SelectMany(items => items)) supplies.Remove(item);
        // Keep the original carrier tie-break for the small unique fixture kits.
        var packed = draft.SupplyQuantities.IsEmpty && supplies.Count <= 6 && members.Length <= 5 &&
            supplies.Select(item => PlaytestEconomy.SupplyKind(item.Id)).Distinct().Count() == supplies.Count
            ? PackSmallSelection(members, [.. supplies], reserved) : PackQuantities(members, [.. supplies], reserved);
        if (packed == null) return new(null, "The selected expedition cannot carry that quantity.");
        var formation = packed.Formation.Select((carrier, index) => carrier with
        {
            Supplies = reserved[index].AddRange(carrier.Supplies),
            Armour = armour[index]
        });
        var preview = new PartyPreview(packed with { EmployerGroups = employerGroups, Formation = [.. formation] }, null)
        {
            ExpectedReturnTick = expectedReturn,
            Briefing = briefing,
            Purchases = purchases.ToImmutable(),
            ResearchInterruptions = Interruptions(state, draft),
            ContractExtensions = extensions
        };
        return preview.CostKreuzer > 0 && preview.CostKreuzer > state.SpendableKreuzer()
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

    private static PreparedParty? PackSmallSelection(Adventurer[] members, Item[] supplies, ImmutableArray<Item>[] reserved)
    {
        var loads = members.Select((m, i) => m.Equipped.Concat(reserved[i]).Aggregate(new Load(), (load, item) => load.Add(item))).ToArray();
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
                if (members[i].Kind == HireKind.Linkboy && !SupportSupply(supplies[itemIndex]))
                    continue;
                var before = loads[i];
                loads[i] = before.Add(supplies[itemIndex]);
                carriers[itemIndex] = i;
                Assign(itemIndex + 1);
                loads[i] = before;
            }
        }

        Assign(0);
        if (bestScore.Item1 > 4) return null;
        var formation = ImmutableArray.CreateBuilder<Carrier>(members.Length);
        for (int i = 0; i < members.Length; i++)
        {
            var carried = supplies.Where((_, j) => bestCarriers[j] == i).ToImmutableArray();
            int points = carried.Aggregate(loads[i], (load, item) => load.Add(item)).Total(members[i]);
            formation.Add(new(members[i], carried, points, FeetPerTurn(points)));
        }
        return new(formation.MoveToImmutable(), FeetPerTurn(bestScore.Item1));
    }

    private static bool SupportSupply(Item item) => item.SupplyId is "torch" or "lantern" or "lamp-oil";

    // Identical loads are interchangeable for packing. Solve over counts so the
    // cost depends on quantities and carriers, without branching on each copy.
    private static PreparedParty? PackQuantities(Adventurer[] members, Item[] supplies, ImmutableArray<Item>[] reserved)
    {
        var ordinary = supplies.Where(i => i.Load == LoadKind.Ordinary).OrderBy(SupportSupply).ToArray();
        var bulky = supplies.Where(i => i.Load is LoadKind.Oversized or LoadKind.MetalArmour).ToArray();
        var heavy = supplies.Where(i => i.Load == LoadKind.HeavyArmour).ToArray();
        var flexible = ordinary.Count(SupportSupply);
        var loads = members.Select((m, i) => m.Equipped.Concat(reserved[i]).Aggregate(new Load(), (load, item) => load.Add(item))).ToArray();
        const int impossible = int.MaxValue;
        if (ordinary.Length + bulky.Length + heavy.Length != supplies.Length) return null;

        for (int cap = loads.Select((load, index) => load.Total(members[index])).Max(); cap <= 4; cap++)
        {
            var plans = new System.Collections.Generic.Dictionary<(int Member, int Ordinary, int Bulky, int Heavy),
                (int Score, int Ordinary, int Bulky, int Heavy)>();
            int Score(int index, int ordinaryLeft, int bulkyLeft, int heavyLeft)
            {
                if (index == members.Length) return ordinaryLeft == 0 && bulkyLeft == 0 && heavyLeft == 0 ? 0 : impossible;
                bool support = members[index].Kind == HireKind.Linkboy;
                if (support && (bulkyLeft > 0 || heavyLeft > 0 || ordinaryLeft > flexible)) return impossible;
                if (plans.TryGetValue((index, ordinaryLeft, bulkyLeft, heavyLeft), out var known)) return known.Score;
                var load = loads[index];
                int divisor = 5 + members[index].StrengthModifier;
                var best = (Score: impossible, Ordinary: 0, Bulky: 0, Heavy: 0);
                int spare = cap - load.Total(members[index]);
                for (int h = Math.Min(heavyLeft, spare / 2); h >= 0; h--)
                {
                    for (int b = Math.Min(bulkyLeft, spare - 2 * h); b >= 0; b--)
                    {
                        int fixedPoints = load.Points + 2 * h + b;
                        int remainder = (cap - fixedPoints + 1) * divisor - 1 - load.Ordinary;
                        for (int s = Math.Min(ordinaryLeft, remainder); s >= 0; s--)
                        {
                            int rest = Score(index + 1, ordinaryLeft - s, bulkyLeft - b, heavyLeft - h);
                            int own = fixedPoints + (load.Ordinary + s) / divisor;
                            if (rest != impossible && rest + own < best.Score) best = (rest + own, s, b, h);
                        }
                    }
                }
                plans.Add((index, ordinaryLeft, bulkyLeft, heavyLeft), best);
                return best.Score;
            }

            if (Score(0, ordinary.Length, bulky.Length, heavy.Length) == impossible) continue;
            var formation = ImmutableArray.CreateBuilder<Carrier>(members.Length);
            int ordinaryOffset = 0, bulkyOffset = 0, heavyOffset = 0;
            for (int i = 0; i < members.Length; i++)
            {
                var plan = plans[(i, ordinary.Length - ordinaryOffset, bulky.Length - bulkyOffset, heavy.Length - heavyOffset)];
                ImmutableArray<Item> carried = [.. ordinary.AsSpan(ordinaryOffset, plan.Ordinary),
                    .. bulky.AsSpan(bulkyOffset, plan.Bulky), .. heavy.AsSpan(heavyOffset, plan.Heavy)];
                int points = carried.Aggregate(loads[i], (load, item) => load.Add(item)).Total(members[i]);
                formation.Add(new(members[i], carried, points, FeetPerTurn(points)));
                ordinaryOffset += plan.Ordinary;
                bulkyOffset += plan.Bulky;
                heavyOffset += plan.Heavy;
            }
            return new(formation.MoveToImmutable(), FeetPerTurn(cap));
        }
        return null;
    }
}
