using System;
using System.Collections.Immutable;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using Tavern.Core.Expeditions;
using Tavern.Core.Town;
using Tavern.Core.World;
using SmallSiteRuntime = Tavern.Core.Expeditions.SmallSite;

namespace Tavern.Core.Simulation;

public sealed record TownState(
    [property: JsonRequired] int Tick,
    [property: JsonRequired] ulong CampaignSeed,
    [property: JsonRequired] ulong TownRandom,
    [property: JsonRequired] ImmutableSortedDictionary<string, Negotiation> Negotiations)
{
    // One seeded quirk on arrival. Saves can carry up to four per identity.
    public ImmutableSortedDictionary<string, Personality> Personalities { get; init; } =
        ImmutableSortedDictionary.Create<string, Personality>(StringComparer.Ordinal);
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? FirstFuneralTick { get; init; }
    public ImmutableSortedDictionary<string, string> PreparedSpells { get; init; } =
        ImmutableSortedDictionary.Create<string, string>(StringComparer.Ordinal);
    // Retain the single-slot field for existing saves. Promote the next copy on expenditure.
    public ImmutableSortedDictionary<string, ImmutableArray<string>> AdditionalPreparedSpells { get; init; } =
        ImmutableSortedDictionary.Create<string, ImmutableArray<string>>(StringComparer.Ordinal);
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PersonaJournal? Conversations { get; init; }
    public Introductions Introductions { get; init; } = new();
    public bool IsVolunteer(string id) => LinkedQuarries && Introductions.Shown.Contains(id) &&
        ApplicantProfiles.TryGetValue(id, out var person) && person.AuthoredPersona;
    public int? DebtDeadline { get; init; }
    public string? Bankruptcy { get; init; }
    [JsonIgnore]
    public string? GameOverReason => Expeditions.Any(e => e.Entry.Destination == CastleForecast.SiteId &&
        e.DungeonDelve?.World.Flags.Contains("rf-released") == true)
        ? "You reach for a cup. Everyone in the common room reaches with the same hand. " +
          "Then every mouth in Sterzing lets out the same long, grateful breath."
        : Bankruptcy;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LastReadNotice { get; init; }
    public ImmutableArray<KeeperEvent> KeeperEvents { get; init; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DayOpening? AccountOpening { get; init; }
    public ImmutableArray<DailyAccount> DailyAccounts { get; init; } = [];

    public QuarrySwordConditions QuarrySword { get; init; } = new();
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public QuarryLightRoute? QuarryLightRoute { get; init; }
    public QuarryContact? QuarryContact { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public QuarryWithdrawal? QuarryWithdrawal { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public QuarrySurrender? QuarrySurrender { get; init; }
    public HolyWaterRitual? HolyWater { get; init; }

    public ImmutableArray<Identification> Identifications { get; init; } = [];
    public ulong? ResearchPlanRandom { get; init; }
    public ulong? ResearchRandom { get; init; }
    public ResearchConditions? ResearchConditions { get; init; }
    public ImmutableArray<ResearchAttempt> Research { get; init; } = [];
    public ImmutableSortedDictionary<string, ResearchPlan> PendingResearch { get; init; } =
        ImmutableSortedDictionary.Create<string, ResearchPlan>(StringComparer.Ordinal);
    // Older saves have a fixed six-person call and no stored list.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<string> CallIds { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CallEmployer { get; init; }
    public int SearchNumber { get; init; }
    public RecruitmentPhase Search { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool GeneratedRecruitmentEnabled { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public HiringNamePack? HiringNames { get; init; }
    public ImmutableSortedDictionary<string, Adventurer> ApplicantProfiles { get; init; } =
        ImmutableSortedDictionary.Create<string, Adventurer>(StringComparer.Ordinal);
    public bool PreparingExpedition { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? PreparingSearchFor { get; init; }

    public bool Searchable(int departure) =>
        Expeditions.Any(e => e.Entry.DepartureTick == departure && CanSearchFor(e));

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ActiveTownVisit { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool RathausFixture { get; init; }
    public ImmutableArray<TownReceipt> TownReceipts { get; init; } = [];
    public ImmutableArray<RathausPetitionProgress> RathausPetitions { get; init; } = [];
    public ImmutableArray<RetainerAssignment> RetainerAssignments { get; init; } = [];
    public bool FirstPlayable { get; init; }
    // Older saves and fixed-cast playtests use the original opening balance.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? OpeningSechser { get; init; }
    public SmallSiteConditions SmallSite { get; init; } = new();
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AuthoredQuarry? AuthoredQuarry { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DungeonSite? Dungeon { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DungeonSite? Wiesen { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DungeonSite? Reifenstein { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DungeonSite? Beneath { get; init; }

    public IEnumerable<DungeonSite> Pointcrawls()
    {
        if (Dungeon != null) yield return Dungeon;
        if (Wiesen != null) yield return Wiesen;
        if (Reifenstein != null) yield return Reifenstein;
    }

    public DungeonSite? SiteFor(string destination) =>
        Dungeon?.Id == destination ? Dungeon : Wiesen?.Id == destination ? Wiesen :
        Reifenstein?.Id == destination ? Reifenstein : null;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<RumourHearing> RumourHistory { get; init; }
    public long TownCostsKreuzer { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SterzingMarketState? Market { get; init; }
    public ImmutableArray<string> PurchasedSupplies { get; init; } = [];
    public ImmutableArray<Expedition> Expeditions { get; init; } = [];
    public ImmutableSortedDictionary<string, long> WagesPaid { get; init; } =
        ImmutableSortedDictionary.Create<string, long>(StringComparer.Ordinal);

    public System.Collections.Generic.IEnumerable<Settlement> Settlements() =>
        Expeditions.SelectMany(e => e.Entry.Reports).Select(r => r.Settlement);

    public ParticipantAward? LastAward(string id) =>
        Settlements().SelectMany(s => s.Awards).LastOrDefault(a => a.Id == id);

    public Adventurer? Applicant(string? id) => id == null ? null : GeneratedRecruitmentEnabled
        ? ApplicantProfiles.GetValueOrDefault(id)
        : TownFixtures.FindApplicant(id, CampaignSeed, QuarrySword.FighterStartsWithDagger);

    public ImmutableArray<Adventurer> SearchApplicants()
    {
        if (Search != RecruitmentPhase.Bargaining) return [];
        if (!GeneratedRecruitmentEnabled)
            return TownFixtures.ForSearch(SearchNumber, CampaignSeed, QuarrySword.FighterStartsWithDagger);
        return [.. SearchApplicantIds().Select(id => ApplicantProfiles[id])];
    }

    public System.Collections.Generic.IEnumerable<string> SearchApplicantIds() => !CallIds.IsDefault ? CallIds :
        Enumerable.Range(1, GeneratedRecruitment.ClassedApplicants).Select(slot => $"recruit-{slot}")
            .Concat(["linkboy", "labourer"]).Select(id => GeneratedRecruitment.CohortId(id, SearchNumber));

    public TownState OpenRecruitment(string? target = null, string? employer = null, bool advertise = false)
    {
        int next = checked(SearchNumber + 1);
        var searching = this with { Search = RecruitmentPhase.Bargaining, SearchNumber = next, CallEmployer = employer };
        var people = GeneratedRecruitmentEnabled
            ? GeneratedRecruitment.Call(HiringNames ?? HiringNamePack.Default.Value, CampaignSeed, next, target, advertise)
            : searching.SearchApplicants();
        searching = searching with { Personalities = PersonalChoices.Assign(this, people.Select(p => p.Id)) };
        if (!GeneratedRecruitmentEnabled) return searching;
        return searching with
        {
            CallIds = [.. people.Select(p => p.Id)],
            ApplicantProfiles = ApplicantProfiles.AddRange(people.Select(p => KeyValuePair.Create(p.Id, p)))
        };
    }

    public (Adventurer Person, int Experience) Progress(string id)
    {
        var applicant = Applicant(id)!;
        if (applicant.AuthoredPersona && Conversations?.Level(id) == PersonaJournal.Maximum)
            applicant = applicant with { RelationshipBonus = 1 };
        var kit = Expeditions.SelectMany(e => e.Entry.Reports).SelectMany(r => r.Returned).LastOrDefault(m => m.Id == id)?.PersonalKit;
        if (kit is { IsDefault: false } retained)
            applicant = applicant with { Equipped = applicant.Equipped.Where(i => retained.Contains(i.Id)).ToImmutableArray() };
        if (applicant.Class == "Magic-User")
            applicant = applicant with { Spellbook = applicant.Spellbook.AddRange(Research
                .Where(a => a.Period.WizardId == id && a.Period.Status == ResearchStatus.Learned)
                .Select(a => a.Period.Subject)) };
        var award = LastAward(id);
        if (award == null) return (applicant, 0);
        return (applicant with { Level = award.LevelAfter, SkillIncreases = award.SkillIncreases }, award.ExperienceAfter);
    }

    public System.Collections.Generic.IEnumerable<RecoveredLoot> LibraryBooks() =>
        Settlements().SelectMany(s => s.CommonProperty).Where(item => item.Kind == LootKind.Book);

    public long ResearchLibrarySilver() => (ResearchConditions?.StartingLibrarySilver ?? 0L) +
        LibraryBooks().Sum(book => (long)book.SilverValue) + TownServices.ResearchValue(this);

    private long OpeningKreuzer() => Market is { Funded: true } ? SterzingMarketState.FundedStartingKreuzer :
        FirstPlayable ? (OpeningSechser ?? PlaytestEconomy.LegacyStartingSechser) * PlaytestEconomy.KreuzerPerSechser : 0;

    public TreasuryTotals TreasuryBooks()
    {
        const int unit = PlaytestEconomy.KreuzerPerSechser;
        var (work, services, expenses) = TownServices.TotalsSilver(this);
        long received = (Settlements().Sum(s => (long)s.TavernSilver) + Rathaus.RewardSilver(this) + work + services) * unit;
        long spent = (expenses + WagesPaid.Values.Sum()) * unit + TownCostsKreuzer;
        return new(OpeningKreuzer() + received - spent, received, work * unit, spent);
    }

    public long TreasuryKreuzer() => TreasuryBooks().Balance;

    // Campaigns with watch-close debt settlement may draw on the inn's credit.
    public long SpendableKreuzer() => Math.Max(0, TreasuryKreuzer() -
        (GeneratedRecruitmentEnabled ? KeeperDecisions.FloorKreuzer : 0));

    public long TreasurySilver() => TreasuryKreuzer() / PlaytestEconomy.KreuzerPerSechser;

    public long? PersonalSilver(Adventurer person)
    {
        if (person.Class is not ("Magic-User" or "Cleric")) return null;
        WagesPaid.TryGetValue(person.Id, out long wages);
        var awards = Settlements().SelectMany(s => s.Awards).Where(a => a.Id == person.Id);
        long costs = Research.Where(a => a.Period.WizardId == person.Id).Sum(a => (long)a.Period.CostSilver);
        return checked(wages + awards.Sum(a => (long)a.Silver) - costs - 100L * Identifications.Count(job => job.Wizard == person.Id));
    }

    public static TownState New(ulong seed) => new(0, seed, seed,
        ImmutableSortedDictionary.Create<string, Negotiation>(StringComparer.Ordinal)) { HolyWater = new(new()) };

    public bool ActiveHire(string id) => IsHired(id) && Negotiations[id].EndedTick == null;

    // Historical records remain valid even after the contract ends.
    public bool IsHired(string id) => Negotiations.TryGetValue(id, out var offer) && offer.Hired;

    public LibraryEntry ReportedEntry(Expedition trip) => trip.Journal?.PublishedEntry(trip, this) ?? trip.Entry;

    [JsonIgnore]
    public ImmutableArray<OpeningRumour> OpeningRumours
    {
        get
        {
            var pool = Beneath == null ? OrdinaryRumours : OrdinaryRumours.AddRange(MegadungeonEntrances.Rumours);
            return Reifenstein == null ? pool : pool.AddRange(Reifenstein.Rumours);
        }
    }
    private ImmutableArray<OpeningRumour> OrdinaryRumours => Wiesen == null
        ? AuthoredQuarry?.Rumours ?? Dungeon?.Rumours ?? []
        : AuthoredQuarry!.Rumours.AddRange(Wiesen.Rumours);

    [JsonIgnore]
    public bool LinkedQuarries => AuthoredQuarry != null && Dungeon != null;

    // A sighting in a travelling group's private log cannot teach the tavern a route.
    public bool HasSplitBlockReport(int? beforeTick = null) =>
        LinkedQuarries && Expeditions.Where(e => e.Entry.Destination == AuthoredQuarry!.Id)
            .Select(ReportedEntry).SelectMany(e => e.Reports)
            .Any(r => (beforeTick == null || r.ReturnTick < beforeTick) &&
                r.Log.Any(o => o.Action == "ReadSplitBlockMarker" && o.Location == AuthoredQuarry!.Fork.Id &&
                    o.Subject == Dungeon!.Approach.To));

    public bool KnowsDestination(string destination) =>
        (!LinkedQuarries && (destination == Expedition.Quarry || (FirstPlayable && destination == SmallSiteRuntime.Id))) ||
        (AuthoredQuarry is { } site && destination == site.Id && site.IsKnown(this)) ||
        (SiteFor(destination) is { } graph && graph.IsKnown(this)) ||
        (MegadungeonEntrances.For(destination) is { } entrance && MegadungeonMap.Known(this, entrance));

    public bool SupportsOrder(string destination, ExpeditionOrder order) =>
        order == ExpeditionOrder.BringEveryoneBack ||
        (order == ExpeditionOrder.Explore && (destination == SmallSiteRuntime.Id || destination == AuthoredQuarry?.Id || SiteFor(destination) != null ||
            Beneath != null && MegadungeonEntrances.For(destination) != null));

    public long EstimateReturn(string destination, long departure) =>
        Beneath != null && MegadungeonEntrances.For(destination) is { } entrance
            ? departure + entrance.OutwardWatches + entrance.HomewardWatches + 11 :
        SiteFor(destination) is { } graph ? graph.ReturnTick(departure) :
        AuthoredQuarry is { } site && destination == site.Id ? site.ReturnTick(departure) :
            Expedition.EstimateReturn(destination, departure);

    public bool CanSearchFor(Expedition trip)
    {
        if (MegadungeonEntrances.For(trip.Entry.Destination) != null) return false;
        var entry = ReportedEntry(trip);
        if (Tick < entry.ExpectedReturnTick && entry.Reports.IsEmpty) return false;
        return entry.Roster.Any(id => !entry.Reports.Any(r => r.Returned.Any(m => m.Id == id) ||
            r.Log.Any(o => o is { Action: "Died", Actor: var dead } && dead == id)) &&
            !IdentifiedDungeonDeath(id, entry.DepartureTick));
    }

    internal bool IdentifiedDungeonDeath(string id, int departure) =>
        Dungeon != null && Expeditions.SelectMany(e => e.Entry.Reports).SelectMany(r => r.Log)
            .Any(o => o.Action == "DungeonDeathIdentified" && o.Value == departure && o.Subject == id);

    public Whereabouts Status(string id)
    {
        var trip = Expeditions.LastOrDefault(e => e.Entry.Roster.Contains(id));
        if (trip == null) return Whereabouts.InTown;
        var entry = ReportedEntry(trip);
        if (entry.Reports.Any(r => r.Returned.Any(m => m.Id == id))) return Whereabouts.InTown;
        if (entry.Reports.Any(r => r.Log.Any(o => o.Action == "Died" && o.Actor == id)) ||
            IdentifiedDungeonDeath(id, entry.DepartureTick)) return Whereabouts.ConfirmedDead;
        if (entry.Disappeared.Contains(id)) return Whereabouts.Disappeared;
        return entry.Reports.IsEmpty ? Whereabouts.Away : Whereabouts.ReportedMissing;
    }

    public Condition TownCondition(string id)
    {
        var report = Expeditions.SelectMany(e => e.Entry.Reports)
            .LastOrDefault(r => r.Returned.Any(m => m.Id == id));
        if (report == null) return Condition.Initial(Applicant(id)!, CampaignSeed, GeneratedRecruitmentEnabled);
        var health = report.Returned.First(m => m.Id == id).Health;
        int nights = Tick / 4 - report.ReturnTick / 4;
        int wounds = Math.Min(health.MaxWounds, health.Wounds + nights + TownServices.Healing(this, id, report.ReturnTick));
        // A rescued casualty at -3 needs more than a watch's rest. Once healed
        // above zero in town they can travel again. Retirement stays permanent.
        bool mobile = Tick > report.ReturnTick
            ? health.MobileAfterRest || (health.Wounds == -3 && wounds > 0 && !health.Retired)
            : health.Mobile && !health.Retired;
        int stamina = health.Stamina;
        if (FirstPlayable && stamina < health.MaxStamina && Tick > report.ReturnTick)
        {
            // A private stream per returned character keeps recovery stable across reloads
            // and independent of roster order and other uses of the campaign dice.
            ulong seed = CampaignSeed ^ (ulong)report.ReturnTick ^ 0xD6E8FEB86659FD93UL;
            foreach (char ch in id) seed = unchecked((seed ^ ch) * 1099511628211UL);
            var dice = new Dice(seed);
            var person = Applicant(id)!;
            int die = ClassTable.For(person.Class).StaminaDie;
            int bonus = AbilityScores.Modifier(person.Abilities.Toughness);
            for (int tick = report.ReturnTick; die > 0 && tick < Tick && stamina < health.MaxStamina; tick++)
                stamina = Math.Min(health.MaxStamina, stamina + Math.Max(1, dice.Roll(die) + bonus));
        }
        return health with { Wounds = wounds, Mobile = mobile, Stamina = stamina,
            ToughnessLost = Math.Max(0, health.ToughnessLost - 2 * ((Tick - report.ReturnTick) / 4)) };
    }

    public bool CanDepart(string id) => ActiveHire(id) && Status(id) == Whereabouts.InTown && TownCondition(id) is { Mobile: true, Retired: false };

    public ImmutableArray<Item> TownStock()
    {
        var unavailable = Identifications.Where(job => job.End == null).Select(job => job.Item).Concat(
            Expeditions.SelectMany(e => e.UsedSupplies.Concat(
            e.AwayGroups().SelectMany(g => g.Members).SelectMany(m => m.Supplies))));
        foreach (var world in Expeditions.Where(e => e.DungeonDelve != null).GroupBy(e => e.Entry.Destination)
            .Select(trips => trips.MaxBy(e => e.DungeonDelve!.Tick)!.DungeonDelve!.World))
            unavailable = unavailable.Concat(world.StagedGear.Where(s => !s.Personal).Select(s => s.Id))
                .Concat(world.Decoys.Select(d => d.Id));
        var swords = Settlements().SelectMany(s => s.CommonProperty).Where(i => i.Kind == LootKind.MagicSword)
            .Select(i => TownFixtures.RecoveredSword(i.Id));
        var stock = FirstPlayable ? PlaytestEconomy.Offers.SelectMany(offer => PurchasedSupplies
            .Where(id => PlaytestEconomy.SupplyKind(id) == offer.SupplyId)
            .Select(id => offer.Item with { Id = id })).ToImmutableArray()
            : TownFixtures.Supplies;
        if (HolyWater?.VialBlessedTick != null) stock = stock.Add(HolyWaterRitual.FinishedVial);
        var recoveredKit = Settlements().SelectMany(s => s.CommonProperty).Where(i => i.Kind == LootKind.Equipment)
            .Select(i => RecoveredPersonalGear(i.Id)).OfType<Item>();
        return stock.Concat(swords).Concat(recoveredKit).Concat(RecoveredDungeonProps()).Concat(Market?.PackableStock(Tick) ?? [])
            .Where(s => !unavailable.Contains(s.Id)).ToImmutableArray();
    }

    public static string PersonalGearId(string owner, string item) => "kit:" + owner + ":" + item;

    public Item? RecoveredPersonalGear(string id)
    {
        var parts = id.Split(':');
        if (parts.Length != 3 || parts[0] != "kit") return null;
        return Applicant(parts[1])?.Equipped.FirstOrDefault(i => i.Id == parts[2]) is { } item
            ? item with { Id = id } : null;
    }

    // Campaign pickup IDs are unique across sites. The owning site defines the item's uses.
    public (DungeonSite Site, DungeonPickup Pickup)? FindPickup(string id)
    {
        foreach (var site in Pointcrawls())
            foreach (var pickup in site.Pickups)
                if (pickup.Id == id) return (site, pickup);
        return null;
    }

    internal Item? DungeonProp(string id) => FindPickup(id)?.Pickup is { Kind: "equipment" } prop
        ? new(prop.Id, prop.Name, LoadKind.Ordinary) : null;

    private IEnumerable<Item> RecoveredDungeonProps()
    {
        foreach (var site in Pointcrawls())
            foreach (var prop in RecoveredProps(site)) yield return prop;
    }

    private IEnumerable<Item> RecoveredProps(DungeonSite site)
    {
        var trips = Expeditions.Where(e => e.Entry.Destination == site.Id);
        var world = trips.Select(e => e.DungeonDelve).OfType<DungeonDelveRecord>().OrderBy(e => e.Tick).LastOrDefault()?.World;
        if (world == null) yield break;
        foreach (var item in world.Objects.Where(o => o.Claim.HasValue))
        {
            if (DungeonProp(item.Id) is not { } prop) continue;
            var owner = trips.FirstOrDefault(e => e.Entry.DepartureTick == item.Claim);
            if (owner?.Entry.Reports.SelectMany(r => r.Returned).Any(m => m.Supplies.Contains(item.Id) ||
                m.Loot.Any(i => i.Id == item.Id)) == true)
                yield return prop;
        }
    }
}
