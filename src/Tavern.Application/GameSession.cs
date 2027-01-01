using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;
using Tavern.Core.World;
using Tavern.Core.Town;

namespace Tavern.Application;

public abstract record TownCommand(int ExpectedTick)
{
    public bool Confirmed { get; init; }
}
public sealed record ResolveContract(int ExpectedTick, string MemberId, bool Renew) : TownCommand(ExpectedTick);
public sealed record AnswerIntroduction(int ExpectedTick, string Id, bool Accept) : TownCommand(ExpectedTick);
public sealed record RunInn(int ExpectedTick) : TownCommand(ExpectedTick);
public sealed record Pass(int ExpectedTick) : TownCommand(ExpectedTick);
public sealed record GatherRumours(int ExpectedTick) : TownCommand(ExpectedTick);
// Older clients may still submit this command. The Wizard now owns this decision.
public sealed record CommitResearchPeriod(int ExpectedTick, string WizardId, int Days) : TownCommand(ExpectedTick);
public sealed record StartRecruitment(int ExpectedTick, string? Target = null) : TownCommand(ExpectedTick)
{
    public string? EmployerId { get; init; }
    public bool Advertise { get; init; }
}
public sealed record FinishRecruitment(int ExpectedTick) : TownCommand(ExpectedTick);
public sealed record StartExpeditionPreparation(int ExpectedTick, int? SearchFor = null) : TownCommand(ExpectedTick);
public sealed record SetSearchTarget(int ExpectedTick, int? SearchFor) : TownCommand(ExpectedTick);
public sealed record FinishExpeditionPreparation(int ExpectedTick) : TownCommand(ExpectedTick);
public sealed record StartTownVisit(int ExpectedTick, string SiteId) : TownCommand(ExpectedTick);
public sealed record FinishTownVisit(int ExpectedTick) : TownCommand(ExpectedTick)
{
    public ServiceOrder? Service { get; init; }
    public bool Conversation { get; init; }
    public RathausVisitAction? RathausAction { get; init; }
    public MarketPurchaseRequest? MarketPurchase { get; init; }
    public CollectMarketOrder? MarketCollection { get; init; }
}
public sealed record AssignRetainer(int ExpectedTick, string RetainerId, string EmployerId) : TownCommand(ExpectedTick);
public sealed record Dispatch(int ExpectedTick, PartyDraft Draft, string Destination = Expedition.Quarry,
    ExpeditionOrder Order = ExpeditionOrder.BringEveryoneBack) : TownCommand(ExpectedTick)
{
    public ExpeditionBriefing? Briefing { get; init; }
}
public sealed record SearchExpedition(int ExpectedTick, int DepartureTick, PartyDraft Draft) : TownCommand(ExpectedTick);
public sealed record Offer(int ExpectedTick, string ApplicantId, OfferTerms Terms) : TownCommand(ExpectedTick)
{
    public string? EmployerId { get; init; }
}

public sealed record ApplicantView(Adventurer Person, OfferTerms? LastRefusedTerms)
{
    public Personality Personality { get; init; }
    public bool OfferClosed { get; init; }
    public HiringQuote StandardOffer { get; init; } = new(HirePay.FullShare, null);
    public HiringQuote ImprovedOffer { get; init; } = new(HirePay.FullShare, null);
    public Condition? StartingCondition { get; init; }
}
public enum TownActivity { Town, Recruitment, ExpeditionPreparation, TownVisit }
public sealed record DestinationView(string Id, string Name, ExpeditionOrder DefaultOrder, long ExpectedReturnTick,
    ImmutableArray<string> KnownTags)
{
    public QuarrySiteKnowledge? SiteKnowledge { get; init; }
    public MegadungeonView? Megadungeon { get; init; }
    public DungeonKnowledgeView? DungeonKnowledge { get; init; }
    public BriefingOptions Briefings { get; init; } = BriefingOptions.Empty;
    public BriefingOptions RecordedBriefings { get; init; } = BriefingOptions.Empty;
    public bool CanAuthorizeRelease => Briefings.CanAuthorizeRelease;
}
public sealed record RumourView(RumourHearing Hearing, string Text, string Subject, ImmutableArray<string> Grants);
public sealed record ReportReference(int DepartureTick, int ReportIndex);
public sealed record HireView(Adventurer Person, OfferTerms AgreedTerms, Whereabouts Status, Condition? Condition)
{
    public Personality Personality { get; init; }
    public HirePay Pay { get; init; } = HirePay.FullShare;
    public long WagesPaid { get; init; }
    public int Experience { get; init; }
    public ImmutableArray<ResearchPeriod> Research { get; init; } = [];
    public ResearchPlan? PendingResearch { get; init; }
    public ImmutableArray<SpellView> Spells { get; init; } = [];
    public ImmutableArray<Identification> Identifications { get; init; } = [];
    public string? Blessing { get; init; }
    public int? BlessPoints { get; init; }
    public bool? PrayerLocked { get; init; }
    public HolyWaterRitual? HolyWater { get; init; }
    public long? PersonalSilver { get; init; }
    public int? PaidThroughTick { get; init; }
    public bool Volunteer { get; init; }
    public string? EmployerId { get; init; }
    public int? RetainerAllowance { get; init; }
}
public sealed record RecoveredPropertyView(string Id, string Name, LootKind Kind);
public sealed record TavernView(TownClock Time, ImmutableArray<ApplicantView> Applicants,
    ImmutableArray<HireView> Roster, ImmutableArray<Item> Stock, RecruitmentPhase Recruitment,
    ImmutableArray<LibraryEntry> Library, ImmutableArray<string> KnownLocations)
{
    // A name in a published account outlives the contract. Keep past hires out of Roster.
    internal ImmutableDictionary<string, string> FormerHireNames { get; init; } = ImmutableDictionary<string, string>.Empty;

    public string? HireName(string? id) => id == null ? null :
        Roster.FirstOrDefault(h => h.Person.Id == id)?.Person.Name ??
        (FormerHireNames.TryGetValue(id, out var name) ? name : null);

    public ImmutableArray<SupplyQuantity> StockQuantities => PlaytestEconomy.CountSupplies(Stock.Select(item => item.Id));
    public ImmutableArray<RecoveredLoot> LibraryBooks { get; init; } = [];
    public long ResearchLibrarySilver { get; init; }
    public ImmutableArray<PersonaView> Personas { get; init; } = [];
    public ImmutableArray<PersonaSceneView> SceneHistory { get; init; } = [];
    public Introduction? Visitor { get; init; }
    public ImmutableArray<DailyAccount> DailyAccounts { get; init; } = [];
    public long InnEarningsDueKreuzer => (Services?.WatchesWorkedToday ?? 0) *
        (long)TownServices.WorkSilver * PlaytestEconomy.KreuzerPerSechser;
    public string? LastReadNotice { get; init; }
    public KeeperNotice? BlockingNotice { get; init; }
    public ImmutableArray<KeeperNotice> Notices { get; init; } = [];
    public ImmutableArray<KeeperNotice> UnreadNotices { get; init; } = [];
    public ImmutableArray<ContractDue> ContractsDue { get; init; } = [];
    public string? RecruitmentEmployerId { get; init; }
    public bool TargetedRecruitment { get; init; }
    public int RecruitmentFeeSilver { get; init; }
    public string? GameOverReason { get; init; }
    public long TreasurySilver { get; init; }
    public long TreasuryKreuzer { get; init; }
    public long SpendableKreuzer { get; init; }
    public TownActivity Activity { get; init; }
    public ImmutableArray<DestinationView> Destinations { get; init; } = [];
    public bool OpeningRecruitment { get; init; }
    public bool EmptySearch { get; init; }
    public RegionalMapView RegionalMap { get; init; } = RegionalMapView.Opening;
    public ImmutableArray<MarketOffer> MarketSupplies { get; init; } = [];
    public ImmutableArray<EquipmentSellerView> EquipmentSellers { get; init; } = [];
    public ImmutableArray<MarketPurchaseReceipt> MarketReceipts { get; init; } = [];
    public ImmutableArray<OwnedMarketUnit> MarketInventory { get; init; } = [];
    public ImmutableArray<RecoveredPropertyView> OtherRecoveredProperty { get; init; } = [];
    public ImmutableArray<RecoveredLoot> CommonProperty { get; init; } = [];
    public int? PreparingSearchFor { get; init; }
    public ImmutableArray<int> SearchableDepartures { get; init; } = [];
    public ImmutableArray<RumourView> Rumours { get; init; } = [];
    public ImmutableArray<MemorialEntry> Memorial { get; init; } = [];
    public string? TownName { get; init; }
    public ImmutableArray<CitySite> CitySites { get; init; } = [];
    public CitySite? ActiveTownVisit { get; init; }
    public TownServiceView? Services { get; init; }
    public RathausView Rathaus { get; init; } = new(false, []);
}
public enum TownOutcome { Rejected, Passed, Refused, Hired, SearchStarted, SearchFinished, Dispatched, ResearchStarted,
    PreparationStarted, PreparationFinished, RumoursGathered, VisitStarted, VisitFinished, RetainerAssigned, InnWorked, ContractRenewed, ContractEnded, IntroductionDeclined, Talked, SpentWatchTogether }
public sealed record ArrivalNotice(int DepartureTick, TownClock ReturnedAt, bool SideReport, ImmutableArray<string> MemberIds);
public sealed record CommandResult(TownOutcome Outcome, string? Error, TavernView View)
{
    public ImmutableArray<PersonaSceneView> Scenes { get; init; } = [];
    public string? Confirmation { get; init; }
    public ImmutableArray<ArrivalNotice> Arrivals { get; init; } = [];
    public RathausVisitResult? RathausVisit { get; init; }
    public MarketPurchaseReceipt? MarketReceipt { get; init; }
    public bool Committed => Outcome != TownOutcome.Rejected;
}

public sealed class GameSession
{
    private volatile TownState state;
    private bool creditConfirmedThisWatch;
    private string? savePath;
    private readonly SemaphoreSlim commitGate = new(1, 1);
    private Task<CompletedWatch> openWatch;

    private GameSession(TownState state, string? savePath)
    {
        this.state = state;
        this.savePath = savePath;
        openWatch = BeginWatch(state);
    }

    // Fixture seed 1555 gives the first applicant's first offer an acceptance roll of 10.
    public static GameSession New(string? savePath = null, ulong seed = 1555, ResearchConditions? research = null,
        QuarrySwordConditions? quarrySword = null, QuarryContact? quarryContact = null, HolyWaterConditions? holyWater = null,
        QuarryLightRoute? quarryLightRoute = null, QuarryWithdrawal? quarryWithdrawal = null,
        QuarrySurrender? quarrySurrender = null, bool firstPlayable = false, SmallSiteConditions? smallSite = null,
        bool rathausFixture = false, bool generatedRecruitment = false) =>
        Create(savePath, seed, research, quarrySword, quarryContact, holyWater, quarryLightRoute, quarryWithdrawal,
            quarrySurrender, firstPlayable, smallSite, rathausFixture: rathausFixture,
            generatedRecruitment: generatedRecruitment);

    public static GameSession NewWithContent(string contentPath, string? savePath = null, ulong seed = 1555,
        string? roadEncountersPath = null, string? roadProfileOverride = null,
        string? marketCataloguePath = null, bool fundedMarket = false, string? wanderingPath = null,
        bool generatedRecruitment = false, string? hiringNamesPath = null)
    {
        var (quarry, dungeon) = BoundaryFile.ReadContent(contentPath, wanderingPath, roadEncountersPath, roadProfileOverride);
        if (dungeon?.Id == MegadungeonEntrances.SiteId)
            throw new InvalidDataException("Beneath Sterzing requires a campaign with its two surface approaches.");
        return Create(savePath, seed, firstPlayable: true, authored: quarry, dungeon: dungeon,
            market: ReadMarket(marketCataloguePath, fundedMarket), generatedRecruitment: generatedRecruitment,
            hiringNames: ReadHiringNames(hiringNamesPath));
    }

    public static GameSession NewCampaign(string contentRoot, string? savePath = null, ulong seed = 4,
        string? roadProfile = null, bool fundedMarket = false) =>
        CreateCampaign(path => File.OpenRead(Path.Combine(contentRoot, path)), savePath, seed, roadProfile, fundedMarket,
            includeWiesen: File.Exists(Path.Combine(contentRoot, "dungeons", "wiesen.json")),
            includeBeneath: File.Exists(Path.Combine(contentRoot, "dungeons", "beneath-sterzing.json")),
            includeCastle: File.Exists(Path.Combine(contentRoot, "dungeons", "reifenstein.json")),
            includePersonas: File.Exists(Path.Combine(contentRoot, PersonaContent.Path)));

    internal static Stream BundledFile(string path) =>
        typeof(GameSession).Assembly.GetManifestResourceStream("content/" + path) ??
        throw new InvalidDataException($"Missing bundled campaign file {path}.");

    public static GameSession NewBundledCampaign(string? savePath = null, ulong seed = 4, string? roadProfile = null) =>
        CreateCampaign(BundledFile, savePath, seed, roadProfile, false, includeWiesen: true);

    // Editorial check. Use the same readers and cross-site checks as the desktop game.
    // Never open a player's town or advance its random streams.
    public static (int Conversations, int Equipment, int JournalActions, long StartingSilver) CheckBundledContent()
    {
        var session = NewBundledCampaign();
        var town = session.state;
        var opening = session.GetView();
        var quarry = town.AuthoredQuarry!;
        ReifensteinApproach.Validate(quarry.RoadEncounters!);
        var quarryRooms = new[] { quarry.Mouth, quarry.Fork, quarry.Recess, quarry.Bay };
        foreach (var petition in Rathaus.Catalogue(town))
        {
            bool exists = petition.RequiredDestinationId == quarry.Id
                ? quarryRooms.Any(r => r.Id == petition.RequiredLocationId)
                : town.SiteFor(petition.RequiredDestinationId)?.Rooms.Any(r => r.Id == petition.RequiredLocationId) == true;
            if (!exists) throw new InvalidDataException(
                $"content/world/rathaus-petitions.json has unknown room {petition.RequiredLocationId} for {petition.Id}.");
        }
        // A fresh town has no hires or expeditions yet. Check their tables too.
        foreach (var applicant in TownFixtures.Applicants)
        {
            _ = applicant.BaseSavingThrows;
            _ = PlaytestEconomy.WeeklyPay(applicant, OfferTerms.Standard);
        }
        _ = Introduction.Terms;
        _ = SpellPreparation.Miracles;
        _ = PersonalChoices.Valid(Personality.None);
        _ = NamedStartingProfile.Ingrid;
        _ = GeneratedRecruitment.Targets;
        _ = GeneratedRecruitment.PreferredFaces;
        _ = TownServices.Catalogue;
        _ = CitySite.Sterzing;
        _ = DungeonFurnishing.RoomSpecial("ktt-baths", 1, []);
        var dice = new Dice(1);
        _ = LivingStatue.Roll(ref dice).Silver;
        return (town.Conversations!.Book.Dialogues.Length, town.Market!.Catalogue.Items.Length,
            JournalSentences.ByAction.Count, opening.TreasurySilver);
    }

    // Review fixture only. The reports have no dates in the campaign calendar yet.
    public static GameSession NewWorldNewsPreview(string? savePath = null, ulong seed = 4) =>
        CreateCampaign(BundledFile, savePath, seed, null, false, includeWiesen: true, previewWorldNews: true);

    private static GameSession CreateCampaign(System.Func<string, Stream> open, string? savePath, ulong seed,
        string? roadProfile, bool fundedMarket, bool includeWiesen, bool includeBeneath = true, bool previewWorldNews = false,
        bool includeCastle = true, bool includePersonas = true)
    {
        var (quarry, _) = BoundaryFile.ReadContent("dungeons/thuins-old-quarry.json",
            "dungeons/thuins-old-quarry-wandering.json", "region/basin-road-encounters.json", roadProfile, open);
        var (_, dungeon) = BoundaryFile.ReadContent("dungeons/keep-them-at-table.json", null, null, null, open);
        if (quarry?.Id != "thuins-old-quarry" || dungeon?.Id != "ktt-old-quarry")
            throw new InvalidDataException("Expected the two linked Sterzing quarries.");
        DungeonSite? wiesen = null;
        if (includeWiesen)
        {
            (_, wiesen) = BoundaryFile.ReadContent("dungeons/wiesen.json", null, null, null, open);
            if (!BoundaryFile.ValidWiesen(wiesen, quarry, dungeon))
                throw new InvalidDataException("Expected a distinct Wiesen pointcrawl with a quiet approach and dairymaid lead.");
        }
        DungeonSite? beneath = null;
        if (includeWiesen && includeBeneath)
        {
            (_, beneath) = BoundaryFile.ReadContent("dungeons/beneath-sterzing.json", null, null, null, open);
            if (!BoundaryFile.ValidBeneath(beneath))
                throw new InvalidDataException("Expected the seven regions of Beneath Sterzing.");
        }
        DungeonSite? castle = null;
        if (includeCastle && beneath != null)
        {
            (_, castle) = BoundaryFile.ReadContent("dungeons/reifenstein.json", null, null, null, open);
            if (!BoundaryFile.ValidCastle(castle)) throw new InvalidDataException("Invalid Reifenstein pointcrawl.");
        }
        using var catalogue = open("equipment/vogelfrei.json");
        return Create(savePath, seed, firstPlayable: true, generatedRecruitment: true, authored: quarry, dungeon: dungeon,
            wiesen: wiesen, beneath: beneath, castle: castle, market: new(MarketView.ReadCatalogue(catalogue), fundedMarket, []),
            personas: includePersonas ? PersonaContent.Read(open(PersonaContent.Path)) : null,
            openingNotices: previewWorldNews ? KeeperInbox.WorldNewsPreview(0) : [InnOpening.Welcome]);
    }

    public static GameSession NewWithMarket(string cataloguePath, string? savePath = null, ulong seed = 1555,
        bool funded = false) => Create(savePath, seed, firstPlayable: true, market: ReadMarket(cataloguePath, funded));

    private static SterzingMarketState? ReadMarket(string? cataloguePath, bool funded) =>
        cataloguePath != null ? new(MarketView.ReadCatalogue(cataloguePath), funded, []) :
        funded ? throw new System.ArgumentException("A funded market start needs a catalogue.", nameof(cataloguePath)) : null;

    private static HiringNamePack? ReadHiringNames(string? path)
    {
        if (path == null) return null;
        using var stream = File.OpenRead(path);
        return HiringNamePack.Read(stream);
    }

    private static GameSession Create(string? savePath, ulong seed, ResearchConditions? research = null,
        QuarrySwordConditions? quarrySword = null, QuarryContact? quarryContact = null, HolyWaterConditions? holyWater = null,
        QuarryLightRoute? quarryLightRoute = null, QuarryWithdrawal? quarryWithdrawal = null,
        QuarrySurrender? quarrySurrender = null, bool firstPlayable = false, SmallSiteConditions? smallSite = null,
        AuthoredQuarry? authored = null, bool rathausFixture = false, SterzingMarketState? market = null,
        bool generatedRecruitment = false, HiringNamePack? hiringNames = null, DungeonSite? dungeon = null,
        DungeonSite? wiesen = null, DungeonSite? beneath = null, DungeonSite? castle = null,
        ImmutableArray<KeeperEvent> openingNotices = default, PersonaBook? personas = null)
    {
        generatedRecruitment |= hiringNames != null;
        if (research is { IsValid: false })
            throw new System.ArgumentOutOfRangeException(nameof(research));
        quarrySword ??= new();
        if (!System.Enum.IsDefined(quarrySword.Appearance) || !System.Enum.IsDefined(quarrySword.Risk))
            throw new System.ArgumentOutOfRangeException(nameof(quarrySword));
        if (quarryContact != null && !System.Enum.IsDefined(quarryContact.Opponents))
            throw new System.ArgumentOutOfRangeException(nameof(quarryContact));
        if (quarryLightRoute is { Valid: false } || new object?[] { quarryLightRoute, quarryContact, quarryWithdrawal, quarrySurrender }
            .Count(course => course != null) > 1)
            throw new System.ArgumentException("Select a single valid quarry course.", nameof(quarryLightRoute));
        if (quarrySurrender is { Valid: false }) throw new System.ArgumentOutOfRangeException(nameof(quarrySurrender));
        holyWater ??= new();
        if (!holyWater.Valid()) throw new System.ArgumentOutOfRangeException(nameof(holyWater));
        var initial = TownState.New(seed) with { ResearchConditions = research, QuarrySword = quarrySword,
            QuarryLightRoute = quarryLightRoute, QuarryContact = quarryContact, QuarryWithdrawal = quarryWithdrawal,
            QuarrySurrender = quarrySurrender, HolyWater = new(holyWater), FirstPlayable = firstPlayable || generatedRecruitment,
            GeneratedRecruitmentEnabled = generatedRecruitment, HiringNames = hiringNames,
            OpeningSechser = generatedRecruitment && market is not { Funded: true } ? PlaytestEconomy.StartingSechser : null,
            SmallSite = smallSite ?? new(), RathausFixture = rathausFixture,
            Conversations = personas == null ? null : new(personas, []),
            AuthoredQuarry = authored, Dungeon = dungeon, Wiesen = wiesen, Beneath = beneath, Reifenstein = castle,
            RumourHistory = authored == null && dungeon == null ? default : [], Market = market };
        if (!openingNotices.IsDefault) initial = initial with { KeeperEvents = openingNotices };
        if (savePath != null)
        {
            savePath = Path.GetFullPath(savePath);
            BoundaryFile.Write(savePath, initial);
        }
        return new GameSession(initial, savePath);
    }

    public static GameSession Load(string path)
    {
        path = Path.GetFullPath(path);
        var saved = BoundaryFile.Read(path, out bool confirmed);
        return FromSave(saved, path, confirmed);
    }

    internal static GameSession FromSave(TownState saved, string path, bool confirmed) =>
        new(KeeperInbox.RestoreHistory(saved), path) { creditConfirmedThisWatch = confirmed };

    // Finish any pending commit before archiving the town. If the switch fails,
    // the current session retains its autosave. Stale UI callbacks cannot overwrite a new town.
    internal void ReleaseAutosave(System.Action? switchTown = null)
    {
        commitGate.Wait();
        try
        {
            switchTown?.Invoke();
            savePath = null;
        }
        finally { commitGate.Release(); }
    }

    // Export the committed boundary, including from an in-memory session.
    public Task SaveCopyAsync(string path) => SaveCopyAsync(path, replaceExisting: true);

    internal async Task SaveCopyAsync(string path, bool replaceExisting)
    {
        await commitGate.WaitAsync().ConfigureAwait(false);
        try { BoundaryFile.Write(path, state, creditConfirmedThisWatch, replaceExisting); }
        finally { commitGate.Release(); }
    }

    public Task<TavernView> AcknowledgeNoticeAsync(string id) =>
        UpdateInboxAsync(town => KeeperInbox.Acknowledge(town, id));

    public Task<TavernView> AcknowledgeDailyAccountsAsync(int day) =>
        UpdateInboxAsync(town => MorningAccounts.Acknowledge(town, day));

    private async Task<TavernView> UpdateInboxAsync(System.Func<TownState, TownState> update)
    {
        await commitGate.WaitAsync().ConfigureAwait(false);
        try
        {
            var next = update(state);
            if (next != state)
            {
                if (savePath != null) BoundaryFile.Write(savePath, next, creditConfirmedThisWatch);
                state = next;
            }
            return Project(state);
        }
        finally { commitGate.Release(); }
    }

    // Acknowledge only the history the player saw, even if a command won the gate.
    public async Task<TavernView> ReadNoticesThroughAsync(string id)
    {
        await commitGate.WaitAsync().ConfigureAwait(false);
        try
        {
            var newest = state.KeeperEvents.Reverse()
                .FirstOrDefault(n => n.Id == id || n.Id == state.LastReadNotice);
            if (newest?.Id == id && id != state.LastReadNotice)
            {
                var next = state with { LastReadNotice = id };
                if (savePath != null) BoundaryFile.Write(savePath, next, creditConfirmedThisWatch);
                state = next;
            }
            return Project(state);
        }
        finally { commitGate.Release(); }
    }

    public TavernView GetView() => Project(state);

    // Diagnostic clients only. Player journals expose witnessed actions.
    public ImmutableArray<ExpeditionDecision> GetDeveloperDecisions(int departureTick) =>
        state.Expeditions.FirstOrDefault(e => e.Entry.DepartureTick == departureTick)?.Decisions ?? [];
    public ImmutableArray<PursuitStep> GetDeveloperPursuit(int departureTick) =>
        state.Expeditions.FirstOrDefault(e => e.Entry.DepartureTick == departureTick)?.Pursuit ?? [];
    public QuarryDelveRecord? GetDeveloperQuarryDelve(int departureTick) =>
        state.Expeditions.FirstOrDefault(e => e.Entry.DepartureTick == departureTick)?.AuthoredDelve;

    private static TavernView Project(TownState current)
    {
        ApplicantView Applicant(Adventurer person) =>
            new(person, current.Negotiations.TryGetValue(person.Id, out var offer) ? offer.Terms : null)
            {
                Personality = PersonalChoices.For(current, person.Id),
                OfferClosed = Hiring.Closed(current, person.Id),
                StandardOffer = Hiring.Quote(current, person, OfferTerms.Standard),
                ImprovedOffer = Hiring.Quote(current, person, OfferTerms.Improved),
                StartingCondition = Condition.Initial(person, current.CampaignSeed, current.GeneratedRecruitmentEnabled)
            };
        var applicants = current.SearchApplicants().Where(a => !current.IsHired(a.Id)).Select(Applicant);
        var roster = current.Negotiations.Where(n => current.ActiveHire(n.Key)).Select(n => current.Progress(n.Key))
            .OrderBy(h => h.Person.Role).Select(h =>
            {
                var a = h.Person;
                var status = current.Status(a.Id);
                var agreement = current.Negotiations[a.Id];
                current.WagesPaid.TryGetValue(a.Id, out long wages);
                var devotion = status == Whereabouts.InTown ? Devotion.AtBoundary(current, a.Id) : null;
                return new HireView(a, agreement.Terms, status,
                    status == Whereabouts.InTown ? current.TownCondition(a.Id) : null)
                {
                    Personality = PersonalChoices.For(current, a.Id),
                    Spells = SpellView.For(current, a, status),
                    Blessing = Devotion.Blessing(current, a.Id),
                    BlessPoints = devotion?.Points,
                    PrayerLocked = a.Class == "Cleric" ? devotion?.Locked : null,
                    Identifications = [.. current.Identifications.Where(job => job.Wizard == a.Id)],
                    Pay = agreement.Pay,
                    WagesPaid = wages,
                    HolyWater = current.HolyWater?.Conditions.ClericId == a.Id ? current.HolyWater : null,
                    Experience = h.Experience,
                    Research = current.Research.Select(attempt => attempt.Period).Where(p => p.WizardId == a.Id).ToImmutableArray(),
                    PendingResearch = current.PendingResearch.TryGetValue(a.Id, out var plan) ? plan : null,
                    PersonalSilver = current.PersonalSilver(a),
                    PaidThroughTick = agreement.PaidThroughTick,
                    Volunteer = current.IsVolunteer(a.Id),
                    EmployerId = Retainers.CurrentAssignment(current, a.Id)?.EmployerId,
                    RetainerAllowance = Retainers.IsRetainer(a) ? null : Retainers.Allowance(a)
                };
            }).ToImmutableArray();
        var library = current.Expeditions.Select(current.ReportedEntry).ToImmutableArray();
        var pool = current.OpeningRumours;
        var rumours = pool.IsEmpty ? [] : current.RumourHistory.Select(h =>
        {
            var rumour = pool.First(r => r.Id == h.Id);
            return new RumourView(h, rumour.Text, rumour.Subject, rumour.Grants);
        }).ToImmutableArray();
        var known = library.SelectMany(e => e.Reports).SelectMany(r => r.Log)
            .SelectMany(o => o.RoadWitness is { } road ? road.LearnedWaypoints.AddRange(road.LearnedConnections) :
                o.Mapped ? [o.Location] : ImmutableArray<string>.Empty).Concat(rumours.SelectMany(r => r.Grants))
            .Distinct().ToImmutableArray();
        if (current.LinkedQuarries)
        {
            var approach = current.AuthoredQuarry!.Approach;
            known = known.Add(approach.Id).Add(approach.To);
            if (current.Reifenstein is { } castle && castle.IsKnown(current))
                known = known.Add(castle.Approach.Id).Add(castle.Approach.To);
            if (current.HasSplitBlockReport())
                known = known.Add(current.Dungeon!.Approach.Id).Add(current.Dungeon.Approach.To);
            known = known.Distinct().ToImmutableArray();
        }
        var memorial = roster.Where(h => h.Status == Whereabouts.ConfirmedDead)
            .Select(h => MemorialEntry.FromPublishedDeath(h, library, current.TownCondition(h.Person.Id),
                current.Market, current.Pointcrawls())).ToImmutableArray();
        var destinations = Destinations(current, library);
        var stock = current.TownStock();
        var view = new TavernView(new TownClock(current.Tick), applicants.ToImmutableArray(), roster,
            stock, current.Search, library, known)
        {
            Personas = current.Conversations == null ? [] : [.. roster.Where(h => h.Volunteer)
                .Select(h => Resident(current, h.Person.Id, h.Person.Name))],
            SceneHistory = PersonaContent.History(current.Conversations),
            FormerHireNames = current.Negotiations.Where(n => n.Value.EndedTick != null)
                .ToImmutableDictionary(n => n.Key, n => current.Applicant(n.Key)!.Name),
            GameOverReason = current.GameOverReason,
            RecruitmentEmployerId = current.CallEmployer,
            TargetedRecruitment = current.GeneratedRecruitmentEnabled,
            RecruitmentFeeSilver = Hiring.CallFee(current),
            ContractsDue = current.GameOverReason != null ? [] : [.. roster.Where(h => KeeperDecisions.Due(current, h.Person.Id))
                .Select(h => new ContractDue(h.Person.Id, h.Person.Name, KeeperDecisions.WeeklyCost(current, h.Person.Id),
                    h.PaidThroughTick!.Value) { Overrun = KeeperDecisions.EarnedOverrun(current, h.Person.Id) })],
            TreasurySilver = current.TreasurySilver(),
            TreasuryKreuzer = current.TreasuryKreuzer(),
            SpendableKreuzer = current.SpendableKreuzer(),
            Activity = current.ActiveTownVisit != null ? TownActivity.TownVisit :
                current.PreparingExpedition ? TownActivity.ExpeditionPreparation :
                current.Search == RecruitmentPhase.Bargaining ? TownActivity.Recruitment : TownActivity.Town,
            Destinations = destinations,
            OpeningRecruitment = current.GeneratedRecruitmentEnabled && current.SearchNumber == 0,
            EmptySearch = current.Search == RecruitmentPhase.Bargaining && !current.CallIds.IsDefault && current.CallIds.IsEmpty,
            RegionalMap = RegionalMapView.Project(destinations, library),
            MarketSupplies = PlaytestEconomy.Available(current),
            EquipmentSellers = MarketView.Project(current),
            MarketReceipts = current.Market?.Receipts ?? [],
            MarketInventory = current.Market?.Inventory(current, stock) ?? [],
            LibraryBooks = current.LibraryBooks().ToImmutableArray(),
            ResearchLibrarySilver = current.ResearchLibrarySilver(),
            OtherRecoveredProperty = [.. current.Settlements().SelectMany(s => s.CommonProperty)
                .DistinctBy(item => item.Id).Where(item => !stock.Any(unit => unit.Id == item.Id))
                .Select(item => new RecoveredPropertyView(item.Id, current.RecoveredPersonalGear(item.Id)?.Name ??
                    current.FindPickup(item.Id)?.Pickup.Name ?? (item.Kind switch
                    {
                        LootKind.Journal => "Expedition journal",
                        LootKind.MagicSword => "Recovered magic sword",
                        _ => item.Id.Replace('-', ' ')
                    }), item.Kind))],
            CommonProperty = current.Settlements().SelectMany(s => s.CommonProperty).ToImmutableArray(),
            PreparingSearchFor = current.PreparingSearchFor,
            SearchableDepartures = current.Expeditions.Where(current.CanSearchFor).Select(e => e.Entry.DepartureTick).ToImmutableArray(),
            Rumours = rumours,
            Visitor = current.GameOverReason == null ? current.Introductions.Scheduled(current.Tick) : null,
            Memorial = memorial,
            TownName = "Sterzing",
            CitySites = CitySite.Sterzing,
            ActiveTownVisit = CitySite.Find(current.ActiveTownVisit),
            Services = TownServiceView.Project(current),
            Rathaus = RathausView.Project(current)
        };
        return view with
        {
            DailyAccounts = current.DailyAccounts,
            Notices = KeeperInbox.Read(current, view),
            UnreadNotices = KeeperInbox.Unread(current),
            LastReadNotice = current.LastReadNotice,
            BlockingNotice = KeeperInbox.Blocking(current)
        };
    }

    private static ImmutableArray<DestinationView> Destinations(TownState current, ImmutableArray<LibraryEntry> library)
    {
        var quarry = new DestinationView(Expedition.Quarry, "Old quarry", ExpeditionOrder.BringEveryoneBack,
            Expedition.EstimateReturn(Expedition.Quarry, (long)current.Tick + 1), []);
        if (!current.FirstPlayable) return [quarry];
        ImmutableArray<DestinationView> destinations = [];
        if (current.KnowsDestination(SmallSite.Id))
        {
            var smallSiteTags = library.Where(e => e.Destination == SmallSite.Id).SelectMany(e => e.Reports)
                .SelectMany(r => r.Log).Select(o => o.BriefingTag).OfType<string>().Prepend(SmallSite.Entrance)
                .Distinct().ToImmutableArray();
            destinations = [new(SmallSite.Id, "Small site", ExpeditionOrder.Explore,
                Expedition.EstimateReturn(SmallSite.Id, (long)current.Tick + 1), smallSiteTags), quarry];
        }
        foreach (var graph in current.Pointcrawls().Where(d => current.KnowsDestination(d.Id)))
        {
            var knowledge = DungeonKnowledgeView.Project(graph, library);
            destinations = destinations.Add(new(graph.Id, current.LinkedQuarries && graph == current.Dungeon ? "Old Quarry (Split Block)" : graph.Name, ExpeditionOrder.Explore,
                current.EstimateReturn(graph.Id, (long)current.Tick + 1), knowledge.CueIds.Prepend(graph.Approach.Id)
                    .Prepend(graph.Approach.To).Distinct().ToImmutableArray())
                { DungeonKnowledge = knowledge, Briefings = BriefingOptions.For(current, graph.Id),
                    RecordedBriefings = BriefingOptions.For(current, graph.Id, int.MaxValue) });
        }
        foreach (var entrance in MegadungeonEntrances.All.Where(e => current.KnowsDestination(e.DestinationId)))
        {
            var map = MegadungeonMap.Reported(current, entrance);
            var options = BriefingOptions.For(current, entrance.DestinationId);
            destinations = destinations.Add(new(entrance.DestinationId, entrance.Name, ExpeditionOrder.Explore,
                current.EstimateReturn(entrance.DestinationId, (long)current.Tick + 1), [entrance.ApproachId])
                { Megadungeon = MegadungeonView.Project(map), Briefings = options, RecordedBriefings = options });
        }
        if (current.AuthoredQuarry is not { } site || !current.KnowsDestination(site.Id)) return destinations;
        var tags = library.Where(e => e.Destination == site.Id).SelectMany(e => e.Reports)
            .SelectMany(r => r.Log).Select(o => o.BriefingTag).OfType<string>()
            .Prepend(site.Approach.Id).Prepend(site.Mouth.Id).Distinct().ToImmutableArray();
        return destinations.Add(new(site.Id, current.LinkedQuarries ? "Thuins Quarry" : site.Name, ExpeditionOrder.Explore,
            current.EstimateReturn(site.Id, (long)current.Tick + 1), tags)
            { SiteKnowledge = site.Knowledge(current), Briefings = BriefingOptions.For(current, site.Id),
                RecordedBriefings = BriefingOptions.For(current, site.Id, int.MaxValue) });
    }

    public DungeonDelveRecord? GetDeveloperDungeonDelve(int departureTick) =>
        state.Expeditions.FirstOrDefault(e => e.Entry.DepartureTick == departureTick)?.DungeonDelve;

    // Drafts belong to the caller. A preview never reserves stock, spends time or dispatches the party.
    public PartyPreview PreviewParty(PartyDraft draft, string destination = Expedition.Quarry)
        => PreviewParty(draft, destination, null);

    public PartyPreview PreviewParty(PartyDraft draft, string destination, ExpeditionBriefing? briefing)
    {
        var current = state;
        if (!current.KnowsDestination(destination)) return new(null, "Unknown destination.");
        if (briefing != null && !BriefingOptions.For(current, destination).Supports(briefing))
            return new(null, "Choose an available goal and briefing for this destination.");
        return PartyPreparation.Preview(current, draft, destination, briefing);
    }

    public ImmutableArray<SpellView> PreviewSpells(PartyDraft draft, string destination, string memberId)
    {
        if (PreviewParty(draft, destination).Party is not { } party ||
            party.Formation.FirstOrDefault(c => c.Member.Id == memberId) is not { } carrier) return [];
        bool symbol = party.Formation.Any(c => c.Member.Equipped.Concat(c.Supplies).Any(i => SpellPreparation.IsSymbol(i.Id)));
        return [.. SpellView.For(state, carrier.Member, Whereabouts.InTown).Select(s => s.PreparedCopies is not > 0
            ? s : s with { BlockedReason = carrier.LoadPoints > 2 ? "Too heavily loaded to cast." :
                carrier.Member.Class == "Cleric" && Devotion.AtBoundary(state, memberId).Locked ? "Prayer blocked until dawn." :
                carrier.Member.Class == "Cleric" && !symbol ? "Needs a holy symbol in the party." :
                s.Name == "Identify" ? "Town study only." : null })];
    }

    private static Task<CompletedWatch> BeginWatch(TownState opening) =>
        opening.Expeditions.Any(e => e.HasWatchWork(opening.Tick))
            ? Task.Run(() => new CompletedWatch(opening)) : Task.FromResult(new CompletedWatch(opening));

    public string? Validate(TownCommand command) => Validate(command, state, out _);

    private static PersonaView Resident(TownState current, string member, string name)
    {
        var journal = current.Conversations!;
        PersonaPreview? Preview(PersonaCommand request) =>
            CheckWatch(request, current) == null &&
            journal.Next(current, member, request is SpendWatchTogether) is { } scene
                ? new(request, scene, journal.History.Length) : null;
        var talk = Preview(new TalkTo(current.Tick, member));
        var watch = Preview(new SpendWatchTogether(current.Tick, member));
        return new(member, name, journal.Level(member), talk != null, watch != null, PersonaContent.Benefit)
            { Talk = talk, Watch = watch };
    }

    private static string? CheckConversation(PersonaCommand command, TownState current)
    {
        bool spend = command is SpendWatchTogether;
        if (current.Conversations is not { } journal ||
            journal.Next(current, command.MemberId, spend) is not { } scene)
            return spend ? "No further watch together is available with this resident." :
                "No conversation is available with this resident.";
        // Old clients can still request a linear scene without a preview.
        if (scene.Choices.IsDefault && command.SceneId == null && command.HistoryLength == null &&
            command.Reply == null) return null;
        if (command.SceneId != scene.Id || command.HistoryLength != journal.History.Length)
            return "This conversation has changed. Open it again.";
        return scene.Accepts(command.Reply) ? null : "Choose one of the offered replies.";
    }

    private static string? CheckWatch(TownCommand command, TownState current)
    {
        if (command is null || command.ExpectedTick != current.Tick)
            return "This action does not belong to the current watch.";
        if (current.GameOverReason != null) return current.GameOverReason;
        var visitor = current.Introductions.Scheduled(current.Tick);
        if (command is AnswerIntroduction answer)
            return visitor != null && answer.Id == visitor.Id && current.Applicant(answer.Id) == null
                ? null : "This visitor is unavailable.";
        if (visitor != null) return $"Answer {visitor.Name} before continuing.";
        if (command is ResolveContract contract)
            return !string.IsNullOrEmpty(contract.MemberId) && KeeperDecisions.Due(current, contract.MemberId)
                ? null : "This contract is not due.";
        if (current.GeneratedRecruitmentEnabled && current.Negotiations.Keys.Any(id => KeeperDecisions.Due(current, id)))
            return "Settle the expired contracts before continuing.";
        if (current.Tick == int.MaxValue) return "The campaign clock is at its limit.";
        if (current.Search == RecruitmentPhase.Bargaining && command is not (Offer or FinishRecruitment))
            return "Finish bargaining to close the recruitment watch.";
        if (current.PreparingExpedition && command is not (Dispatch or SearchExpedition or SetSearchTarget or FinishExpeditionPreparation))
            return "Dispatch the party or cancel expedition preparation first.";
        if (current.ActiveTownVisit != null && command is not FinishTownVisit)
            return "Finish the town visit to close this watch.";
        return null;
    }

    private static string? Validate(TownCommand command, TownState current, out PartyPreview? preview)
    {
        preview = null;
        var error = CheckWatch(command, current);
        if (error != null || command is AnswerIntroduction or ResolveContract) return error;
        return command switch
        {
            TalkTo talk => CheckConversation(talk, current),
            SpendWatchTogether watch => CheckConversation(watch, current),
            Pass => null,
            RunInn => current.FirstPlayable ? null : "The inn is not open for business.",
            GatherRumours => !current.OpeningRumours.IsEmpty ? null : "No town rumour pool is loaded.",
            CommitResearchPeriod => "The Wizard chooses her own research commitment.",
            StartRecruitment { Target: { } target } when !current.GeneratedRecruitmentEnabled ||
                target is not (GeneratedRecruitment.AnyClass or GeneratedRecruitment.AnyOccupation) && !GeneratedRecruitment.Targets.Contains(target) =>
                "Choose a listed class or occupation.",
            StartRecruitment { Advertise: true } call when !current.GeneratedRecruitmentEnabled ||
                GeneratedRecruitment.OpeningCall(current.SearchNumber, call.Target) => "The opening call already brings four adventurers.",
            StartRecruitment { EmployerId: not null, Target: var job } when !GeneratedRecruitment.IsOccupation(job) =>
                "Only a retainer needs an employer.",
            StartRecruitment { EmployerId: null, Target: var job } when GeneratedRecruitment.IsOccupation(job) =>
                "Choose a character in town with a free retainer place.",
            StartRecruitment { EmployerId: { } employer } when Retainers.CheckVacancy(current, employer) is string reason => reason,
            StartRecruitment call when Hiring.CallFee(current, call.Advertise) > 0 &&
                current.SpendableKreuzer() < Hiring.CallFee(current, call.Advertise) * PlaytestEconomy.KreuzerPerSechser =>
                "The treasury cannot cover the recruitment call.",
            StartRecruitment => null,
            FinishRecruitment => current.Search == RecruitmentPhase.Bargaining ? null : "No recruitment search is open.",
            SetSearchTarget when !current.PreparingExpedition => "Open expedition preparation first.",
            SetSearchTarget { SearchFor: int selected } when !current.Searchable(selected) =>
                "Select an absent expedition to search for.",
            StartExpeditionPreparation { SearchFor: int target } when !current.Searchable(target) =>
                "Select an absent expedition to search for.",
            StartExpeditionPreparation or SetSearchTarget => null,
            FinishExpeditionPreparation => current.PreparingExpedition ? null : "Expedition preparation is not open.",
            StartTownVisit visit => CitySite.Find(visit.SiteId) switch
            {
                { WatchCost: 1 } => null,
                { WatchCost: 0 } => "This location is free to inspect.",
                _ => "Unknown town site."
            },
            FinishTownVisit when current.ActiveTownVisit == null => "No town visit is open.",
            FinishTownVisit finish when new object?[] { finish.Service, finish.MarketPurchase,
                finish.MarketCollection, finish.RathausAction }.Count(action => action != null) > 1 =>
                    "Choose one action for this visit.",
            FinishTownVisit { Service: { } order } => TownServices.Check(current, order),
            FinishTownVisit { MarketPurchase: { } purchase } => current.Market is { } market
                ? market.Check(current, purchase) : "No town equipment catalogue is loaded.",
            FinishTownVisit { MarketCollection: { } collection } => current.Market is { } market
                ? market.CheckCollection(current, collection) : "No town equipment catalogue is loaded.",
            FinishTownVisit { RathausAction: null } => null,
            FinishTownVisit when current.ActiveTownVisit != Rathaus.SiteId => "Open a Rathaus visit first.",
            FinishTownVisit { RathausAction: RathausInquiry } => null,
            FinishTownVisit { RathausAction: ClaimRathausReward claim } => Rathaus.CheckClaim(current, claim.PetitionId),
            FinishTownVisit => "Choose an available Rathaus action.",
            AssignRetainer assignment when string.IsNullOrEmpty(assignment.RetainerId) || !current.ActiveHire(assignment.RetainerId) ||
                current.Status(assignment.RetainerId) != Whereabouts.InTown => "Select a hired retainer in town.",
            AssignRetainer assignment => Retainers.CheckEmployer(current, assignment.RetainerId, assignment.EmployerId),
            Dispatch or SearchExpedition when current.FirstPlayable && !current.PreparingExpedition =>
                "Open expedition preparation first.",
            Dispatch when current.PreparingSearchFor != null => "Finish or change the search order first.",
            SearchExpedition s when current.PreparingSearchFor is int target && s.DepartureTick != target =>
                "The selected search is for a different expedition.",
            Dispatch d when !current.KnowsDestination(d.Destination) || !current.SupportsOrder(d.Destination, d.Order) =>
                "Unknown destination or orders.",
            Dispatch { Briefing: { } briefing } d when d.Order != ExpeditionOrder.Explore ||
                !BriefingOptions.For(current, d.Destination).Supports(briefing) => "Choose an available goal and briefing for this destination.",
            Dispatch when current.Expeditions.Any(e => e.Main != null) => "An organised expedition is already away.",
            Dispatch d => (preview = PartyPreparation.Preview(current, d.Draft, d.Destination, d.Briefing)).Error,
            SearchExpedition s when !current.Searchable(s.DepartureTick)
                => "Select an absent expedition to search for.",
            SearchExpedition s when current.Expeditions.Any(e => e.Main != null && e.Entry.DepartureTick != s.DepartureTick)
                => "An organised expedition is already away.",
            SearchExpedition s => (preview = PartyPreparation.Preview(current, s.Draft, SearchDestination(current, s.DepartureTick))).Error,
            Offer offer => Hiring.Check(current, offer.ApplicantId, offer.Terms) ??
                CheckOfferEmployer(current, offer),
            _ => "Unknown town action."
        };
    }

    private static string? CheckOfferEmployer(TownState current, Offer offer)
    {
        if (current.CallEmployer != null && offer.EmployerId != null && current.CallEmployer != offer.EmployerId)
            return "This search is for another employer.";
        if ((current.CallEmployer ?? offer.EmployerId) is string employer)
            return Retainers.CheckEmployer(current, offer.ApplicantId, employer);
        return Retainers.IsMercenary(Hiring.AvailableApplicant(current, offer.ApplicantId)!) ?
            "Select an adventurer in town as employer." : null;
    }

    private static string SearchDestination(TownState state, int target) =>
        state.Expeditions.First(e => e.Entry.DepartureTick == target).Entry.Destination;

    private static TownState StageDispatch(TownState current, PartyPreview preview, ExpeditionOrder order,
        string destination, int? target = null, ExpeditionBriefing? briefing = null)
    {
        var party = preview.Party!;
        var prepared = PlaytestEconomy.CommitDispatch(current, preview);
        foreach (var group in party.EmployerGroups)
            foreach (string retainer in group.RetainerIds)
                if (Retainers.CurrentAssignment(prepared, retainer) == null)
                    prepared = Retainers.Assign(prepared, new(retainer, group.EmployerId));
        var trip = Expedition.Start(prepared, party, order, target, destination);
        trip = trip with { Entry = trip.Entry with { SupplyPurchases = preview.SupplyPurchases, Briefing = briefing,
            PlannedReturnTick = preview.ExpectedReturnTick } };
        return WizardResearch.Interrupt(prepared, [.. party.Formation.Select(m => m.Member.Id)]) with
        {
            PreparingExpedition = false, PreparingSearchFor = null,
            Expeditions = current.Expeditions.Add(trip)
        };
    }

    public async Task<CommandResult> CommitAsync(TownCommand command)
    {
        await commitGate.WaitAsync().ConfigureAwait(false);
        try
        {
            var current = state;
            var error = Validate(command, current, out var preview);
            if (error != null) return new(TownOutcome.Rejected, error, Project(current));

            var question = KeeperInbox.Confirm(current, command, preview, out bool usesCredit);
            if (!command.Confirmed && question != null)
                return new(TownOutcome.Rejected, question, Project(current)) { Confirmation = question };

            var staged = current;
            TownOutcome outcome;
            bool closeWatch = true;
            switch (command)
            {
                case TalkTo talk:
                    staged = PersonaJournal.Play(current, talk.MemberId, false, talk.Reply);
                    outcome = TownOutcome.Talked;
                    closeWatch = false;
                    break;
                case SpendWatchTogether watch:
                    staged = PersonaJournal.Play(current, watch.MemberId, true, watch.Reply);
                    outcome = TownOutcome.SpentWatchTogether;
                    break;
                case ResolveContract contract:
                    staged = KeeperDecisions.Resolve(current, contract.MemberId, contract.Renew);
                    outcome = contract.Renew ? TownOutcome.ContractRenewed : TownOutcome.ContractEnded;
                    closeWatch = false;
                    break;
                case AnswerIntroduction answer:
                    staged = Introductions.Answer(current, answer.Accept);
                    outcome = answer.Accept ? TownOutcome.Hired : TownOutcome.IntroductionDeclined;
                    closeWatch = false;
                    break;
                case RunInn:
                    staged = TownServices.Record(current, false, null);
                    outcome = TownOutcome.InnWorked;
                    break;
                case GatherRumours:
                    staged = AuthoredQuarry.GatherRumours(current);
                    outcome = TownOutcome.RumoursGathered;
                    break;
                case StartRecruitment call:
                    staged = current.OpenRecruitment(call.Target, call.EmployerId, call.Advertise) with
                    {
                        TownCostsKreuzer = checked(current.TownCostsKreuzer +
                            Hiring.CallFee(current, call.Advertise) * PlaytestEconomy.KreuzerPerSechser)
                    };
                    outcome = TownOutcome.SearchStarted;
                    closeWatch = false;
                    break;
                case Offer offer:
                    staged = Hiring.MakeOffer(current, offer.ApplicantId, offer.Terms);
                    outcome = staged.IsHired(offer.ApplicantId) ? TownOutcome.Hired : TownOutcome.Refused;
                    if (outcome == TownOutcome.Hired && (current.CallEmployer ?? offer.EmployerId) is string employer)
                        staged = Retainers.Assign(staged, new(offer.ApplicantId, employer));
                    closeWatch = false;
                    break;
                case AssignRetainer assignment:
                    staged = Retainers.Assign(current, new(assignment.RetainerId, assignment.EmployerId));
                    outcome = TownOutcome.RetainerAssigned;
                    closeWatch = false;
                    break;
                case StartTownVisit visit:
                    staged = current with { ActiveTownVisit = visit.SiteId };
                    outcome = TownOutcome.VisitStarted;
                    closeWatch = false;
                    break;
                case FinishTownVisit finish:
                    var visited = finish switch
                    {
                        { MarketPurchase: { } purchase } => current.Market!.Buy(current, purchase),
                        { MarketCollection: { } collection } => current.Market!.Collect(current, collection),
                        { RathausAction: RathausInquiry } => Rathaus.Inquire(current),
                        { RathausAction: ClaimRathausReward claim } => Rathaus.Claim(current, claim.PetitionId),
                        _ => current
                    };
                    staged = TownServices.Record(visited, finish.Conversation, finish.Service) with { ActiveTownVisit = null };
                    outcome = TownOutcome.VisitFinished;
                    break;
                case FinishRecruitment:
                    staged = current with { Search = RecruitmentPhase.Closed, CallEmployer = null };
                    outcome = TownOutcome.SearchFinished;
                    break;
                case StartExpeditionPreparation:
                case SetSearchTarget:
                    int? target = command is StartExpeditionPreparation start ? start.SearchFor : ((SetSearchTarget)command).SearchFor;
                    staged = current with { PreparingExpedition = true, PreparingSearchFor = target };
                    outcome = TownOutcome.PreparationStarted;
                    closeWatch = false;
                    break;
                case FinishExpeditionPreparation:
                    staged = current with { PreparingExpedition = false, PreparingSearchFor = null };
                    outcome = TownOutcome.PreparationFinished;
                    closeWatch = false;
                    break;
                case Dispatch d:
                    staged = StageDispatch(current, preview!, d.Order, d.Destination, briefing: d.Briefing);
                    outcome = TownOutcome.Dispatched;
                    break;
                case SearchExpedition s:
                    staged = StageDispatch(current, preview!, ExpeditionOrder.BringEveryoneBack,
                        SearchDestination(current, s.DepartureTick), s.DepartureTick);
                    outcome = TownOutcome.Dispatched;
                    break;
                default:
                    outcome = TownOutcome.Passed;
                    break;
            }

            var next = staged;
            if (closeWatch)
            {
                try
                {
                    var completed = await openWatch.ConfigureAwait(false);
                    next = completed.CloseAfterPlayerAction(staged);
                }
                catch
                {
                    openWatch = BeginWatch(current);
                    throw;
                }
            }
            if (closeWatch) next = Introductions.AtBoundary(next);
            // Compare with the accepted action, so only independent watch results enter history.
            // A release can still cause an unquoted research loss outside a watch close.
            bool credit = creditConfirmedThisWatch || usesCredit && (closeWatch || staged.TreasuryKreuzer() < current.TreasuryKreuzer());
            next = KeeperInbox.Record(closeWatch ? staged : current, next, credit);
            var view = Project(next);
            next = MorningAccounts.Record(current, next, view);
            view = view with { DailyAccounts = next.DailyAccounts };
            bool carryCredit = !closeWatch && credit && next.DebtDeadline == null;
            if (savePath != null) BoundaryFile.Write(savePath, next, carryCredit);
            creditConfirmedThisWatch = carryCredit;
            state = next;
            if (closeWatch || command is ResolveContract or AnswerIntroduction) openWatch = BeginWatch(next);
            var result = new CommandResult(outcome, null, view)
            {
                Scenes = view.SceneHistory[(current.Conversations?.History.Length ?? 0)..],
                MarketReceipt = command switch
                {
                    FinishTownVisit { MarketPurchase: { } } => view.MarketReceipts[^1],
                    FinishTownVisit { MarketCollection: { } collection } =>
                        view.MarketReceipts.Single(receipt => receipt.PurchaseTick == collection.PurchaseTick),
                    _ => null
                },
                RathausVisit = command switch
                {
                    FinishTownVisit { RathausAction: RathausInquiry } => new(
                        [.. view.Rathaus.Petitions.Where(p => p.LearnedTick == next.Tick).Select(p => p.Petition)], null),
                    FinishTownVisit { RathausAction: ClaimRathausReward claim } => new(
                        [], view.Rathaus.Petitions.Single(p => p.Petition.Id == claim.PetitionId).Petition),
                    _ => null
                }
            };
            if (!closeWatch) return result;
            var arrivals = from entry in view.Library
                           from report in entry.Reports
                           where report.ReturnTick == view.Time.Tick && report.JournalDelivery == null
                           select new ArrivalNotice(entry.DepartureTick, view.Time, report.SideReport,
                               report.Returned.Select(m => m.Id).ToImmutableArray());
            return result with { Arrivals = arrivals.ToImmutableArray() };
        }
        finally
        {
            commitGate.Release();
        }
    }
}
