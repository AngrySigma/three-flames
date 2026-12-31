using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json.Serialization;
using Tavern.Core.Simulation;
using Tavern.Core.World;
using Tavern.Core.Town;

namespace Tavern.Core.Expeditions;

public enum ExpeditionOrder { BringEveryoneBack, Explore }
public enum Activity { OutboundRoad, Delve, EntranceRest, HomewardRoad, KilnTrail, Stranded }
public enum Whereabouts { InTown, Away, ReportedMissing, Disappeared, ConfirmedDead }

public sealed record Condition(int Wounds, int MaxWounds, int Stamina, int MaxStamina, bool Mobile)
{
    public bool NeedsTreatment => Wounds < MaxWounds;
    [JsonIgnore]
    public bool CanCrawl => Wounds == 0 && !Retired;
    [JsonIgnore]
    public bool CanFight => Mobile && Wounds > 0 && !Retired;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Retired { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int ToughnessLost { get; init; }

    internal bool MobileAfterRest => !Retired && (Mobile || Wounds >= -2);

    public static Condition Initial(Adventurer person, ulong seed, bool generatedRecruitment)
    {
        var table = ClassTable.For(person.Class);
        // Preserve the fixed adventure courses. Generated hires need independent rolls across cohorts.
        if (generatedRecruitment)
            foreach (char ch in person.Id) seed = unchecked((seed ^ ch) * 1099511628211UL);
        var dice = new Dice(seed ^ ((ulong)person.Role + 1));
        int wounds = table.BaseWounds, stamina = table.StaminaDie == 0 ? 0 : dice.Roll(table.StaminaDie);
        return new(wounds, wounds, stamina, stamina, true);
    }
}

public sealed record Traveller(string Id, Condition Health, ImmutableArray<string> Supplies)
{
    public ImmutableArray<RecoveredLoot> Loot { get; init; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<string> PersonalKit { get; init; }
    public bool ShieldReadied { get; init; }
    public string? ReadiedSwordId { get; init; }

    internal Adventurer WithCurrentKit(TownState town)
    {
        var person = town.Progress(Id).Person;
        return PersonalKit.IsDefault ? person : person with
            { Equipped = town.Applicant(Id)!.Equipped.Where(i => PersonalKit.Contains(i.Id)).ToImmutableArray() };
    }

    internal ArmourLoadout Armour(TownState town) => ArmourLoadout.For(WithCurrentKit(town), Supplies, town.Market);

    internal string? IssuedSword(TownState town) => Supplies.FirstOrDefault(supply =>
        town.Settlements().Any(receipt => receipt.CommonProperty.Any(i => i.Id == supply && i.Kind == LootKind.MagicSword)));

    internal Traveller EquipSword(string id)
    {
        var found = Loot.FirstOrDefault(i => i.Id == id && i.Kind == LootKind.MagicSword);
        if (found != null)
            return this with { ReadiedSwordId = id, Loot = Loot.Replace(found, found with { UsedDuringRecovery = true }) };
        if (Supplies.Contains(id)) return this with { ReadiedSwordId = id };
        throw new InvalidOperationException("The traveller must carry the sword to equip it.");
    }
}
public sealed record Observation(int Tick, string Action, string Location, string? Actor = null, bool Mapped = false, string? Subject = null, int? Value = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BriefingTag { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WitnessedEquipment? Equipment { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RoadWitness? RoadWitness { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? WanderingCue { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DungeonText { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CombatOpening? Opening { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int DefeatedHitDice { get; init; }
}
public sealed record WitnessedEquipment(ImmutableArray<string> CarriedIds, bool ShieldReadied, string? ReadiedSwordId);
public sealed record ExpeditionDecision(int Tick, string Context, string? Actor, WeightedDecision Selection)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LightForecast? Light { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DungeonLightForecast? DungeonLight { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ExplorationTurn { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RetreatAssessment? Retreat { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DoorResolution? Door { get; init; }
}
public sealed record ReturnReport(int ReturnTick, bool SideReport, ImmutableArray<Traveller> Returned,
    ImmutableArray<string> Missing, ImmutableArray<Observation> Log, int TreasureSilver = 0)
{
    public JournalDelivery? JournalDelivery { get; init; }
    public Settlement Settlement { get; init; } = Settlement.Empty;
}
public sealed record DispatchPacking(string MemberId, ImmutableArray<string> SupplyIds);
public sealed record LibraryEntry(int DepartureTick, string Destination, ExpeditionOrder Order,
    ImmutableArray<string> Roster, ImmutableArray<ReturnReport> Reports, ImmutableArray<string> Disappeared)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? PlannedReturnTick { get; init; }
    [JsonIgnore]
    public long ExpectedReturnTick => PlannedReturnTick ?? Expedition.EstimateReturn(Destination, DepartureTick);
    public ImmutableArray<DispatchPacking> DispatchPacking { get; init; } = [];
    public ImmutableArray<SupplyPurchase> SupplyPurchases { get; init; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ExpeditionBriefing? Briefing { get; init; }
    [JsonIgnore]
    public ImmutableArray<SupplyQuantity> PackedSupplies =>
        PlaytestEconomy.CountSupplies(DispatchPacking.SelectMany(p => p.SupplyIds));
    public ImmutableArray<EmployerGroup> EmployerGroups { get; init; } = [];
}

public sealed record TravelGroup(Activity Activity, int WatchesLeft, ImmutableArray<Traveller> Members,
    ImmutableArray<Observation> Log)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RoadDelay? RoadDelay { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<Item> MarketGear { get; init; }
    public ImmutableArray<Victory> Victories { get; init; } = [];
    public string SurfaceExit { get; init; } = "quarry-entrance";
    internal string? FindSupply(string kind) => Members.SelectMany(m => m.Supplies)
        .FirstOrDefault(id => PlaytestEconomy.SupplyKind(id) == kind);

    internal TravelGroup Observe(int tick, string action, string location, string? actor = null, bool mapped = false,
        string? subject = null, int? value = null, string? briefingTag = null) =>
        this with { Log = Log.Add(new Observation(tick, action, location, actor, mapped, subject, value) { BriefingTag = briefingTag }) };

    internal TravelGroup ObserveDeath(int tick, string location, Traveller casualty) =>
        this with
        {
            Log = Log.Add(new Observation(tick, "Died", location, casualty.Id)
            {
                Equipment = new(casualty.Supplies.AddRange(casualty.Loot.Select(i => i.Id)), casualty.ShieldReadied,
                    casualty.ReadiedSwordId)
            }),
            Members = Members.Remove(casualty)
        };
}

public sealed record Expedition(LibraryEntry Entry, TravelGroup? Main, TravelGroup? Fugitive,
    ulong RandomState, ImmutableArray<string> UsedSupplies)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TravelGroup? SecondFugitive { get; init; }
    public ImmutableArray<string> MissingJournals { get; init; } = [];
    public LostJournal? Journal { get; init; }
    public FoundSwordChoice? SwordChoice { get; init; }
    public ImmutableArray<Devotion> Prayers { get; init; } = [];
    public ImmutableArray<ExpeditionDecision> Decisions { get; init; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CaptiveParty? Captivity { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? SearchTarget { get; init; }
    public ImmutableArray<PursuitStep> Pursuit { get; init; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public QuarryDelveRecord? AuthoredDelve { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DungeonDelveRecord? DungeonDelve { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MegadungeonJourney? Beneath { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DungeonCaptivity? DungeonCaptivity { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<DungeonRemains> DungeonRemains { get; init; }

    public IEnumerable<TravelGroup> Groups() => new[] { Main, Fugitive, SecondFugitive }.OfType<TravelGroup>();
    public IEnumerable<TravelGroup> AwayGroups()
    {
        if (DungeonCaptivity != null) return Groups().Append(DungeonCaptivity.Group);
        return Captivity == null ? Groups() : Groups().Append(Captivity.Group);
    }
    public bool HasWatchWork(int tick) => Groups().Any() || Captivity != null || DungeonCaptivity != null ||
        (Journal?.IsCapture == true && tick - Entry.DepartureTick + 1 < 28);

    internal static WeightedDecision Decide(ref Expedition trip, int tick, string context, string? actor,
        ImmutableArray<WeightedAction> eligible, ref Dice dice, RetreatAssessment? retreat = null)
    {
        var selection = WeightedDecision.Draw(eligible, ref dice)
            ?? throw new InvalidOperationException("The quarry decision requires a selectable action.");
        trip = trip with { Decisions = trip.Decisions.Add(new ExpeditionDecision(tick, context, actor, selection) { Retreat = retreat }) };
        return selection;
    }

    public const string Quarry = "old-quarry";
    public const int RoadWatches = 2;
    public static int RoadWatchesFor(string destination) => destination == SmallSite.Id ? 1 : RoadWatches;
    public static long EstimateReturn(string destination, long departureTick) => departureTick + 2 * RoadWatchesFor(destination) + 1;

    public static Expedition Start(TownState state, PreparedParty party, ExpeditionOrder order,
        int? searchTarget = null, string destination = Quarry)
    {
        int departure = checked(state.Tick + 1);
        var swords = state.Settlements().SelectMany(s => s.CommonProperty).Where(i => i.Kind == LootKind.MagicSword)
            .Select(i => i.Id).ToHashSet(StringComparer.Ordinal);
        var members = party.Formation.Select(c => new Traveller(c.Member.Id, state.TownCondition(c.Member.Id),
            c.Supplies.Select(s => s.Id).ToImmutableArray())
            { ShieldReadied = c.Armour.Target == null && state.QuarryContact is { ShieldStartsReadied: true } &&
                c.Supplies.Any(s => s.SupplyId == TownFixtures.Shield.Id),
                PersonalKit = c.Member.Equipped.SequenceEqual(state.Applicant(c.Member.Id)!.Equipped) ? default :
                    c.Member.Equipped.Select(i => i.Id).ToImmutableArray() }).ToImmutableArray();
        var entry = new LibraryEntry(departure, destination, order, members.Select(m => m.Id).ToImmutableArray(), [], [])
        {
            DispatchPacking = members.Select(m => new DispatchPacking(m.Id, m.Supplies)).ToImmutableArray(),
            EmployerGroups = party.EmployerGroups,
            PlannedReturnTick = state.EstimateReturn(destination, departure)
        };
        var site = state.AuthoredQuarry;
        var graph = state.SiteFor(destination);
        var entrance = MegadungeonEntrances.For(destination);
        int outward = entrance != null ? entrance.OutwardWatches : graph != null ? graph.Approach.OutwardWatches :
            site?.Id == destination ? site.Approach.OutwardWatches : RoadWatchesFor(destination);
        var main = new TravelGroup(Activity.OutboundRoad, outward, members, [])
            .Observe(departure, "Dispatched", "town");
        var purchasedGear = party.Formation.SelectMany(c => c.Supplies)
            .Where(s => SterzingMarketState.IsMarketInstance(s.Id)).ToImmutableArray();
        if (!purchasedGear.IsEmpty) main = main with { MarketGear = purchasedGear };
        if (searchTarget is int target) main = main.Observe(departure, "DispatchedToSearch", "town", value: target);
        foreach (var member in members)
        {
            var issued = member.Supplies.FirstOrDefault(swords.Contains);
            if (issued != null)
                main = main.Observe(departure, "EquippedIssuedSword", "town", member.Id, subject: issued) with
                    { Members = main.Members.Replace(member, member.EquipSword(issued)) };
        }
        return new(entry, main, null, state.CampaignSeed ^ unchecked((ulong)departure * 0xD1B54A32D192ED03UL), [])
            { SearchTarget = searchTarget, Beneath = entrance == null ? null : new(entrance.RegionId) };
    }
}
