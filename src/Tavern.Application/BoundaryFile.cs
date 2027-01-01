using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;
using Tavern.Core.World;
using Tavern.Core.Town;

namespace Tavern.Application;

internal static class BoundaryFile
{
    private const int DecemberVersion = 25, HiringNamesVersion = 26;
    private const string DecemberRules = "december-playtest-1", HiringNamesRules = "authored-hiring-names-1";
    private const string Content = "quarry-fixtures-8";
    private const string AuthoredContent = "authored-quarry-1";
    private const string WanderingContent = "authored-quarry-wandering-1";
    private const string PointcrawlContent = "authored-pointcrawl-1";
    private const string CampaignContent = "sterzing-quarries-1";
    private const string BeneathContent = "beneath-sterzing-1";
    private const string CastleContent = "reifenstein-1";
    private const string CastleRumourRules = "reifenstein-rumours-1";
    private const string WiesenContent = "sterzing-wiesen-1";
    private sealed record Save(int SaveVersion, string RulesVersion, string ContentVersion, TownState State)
    {
        // A paid offer or renewal can cross zero without advancing the watch.
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool CreditConfirmedThisWatch { get; init; }
    }

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        WriteIndented = true
    };

    internal static (AuthoredQuarry? Quarry, DungeonSite? Dungeon) ReadContent(string path, string? wanderingPath,
        string? roadPath, string? roadProfile, Func<string, Stream>? open = null)
    {
        open ??= File.OpenRead;
        using var stream = open(path);
        try
        {
            using var document = JsonDocument.Parse(stream);
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("kind", out var kind) &&
                kind.ValueKind == JsonValueKind.String && kind.GetString() == DungeonSite.Format)
            {
                if (wanderingPath != null || roadPath != null || roadProfile != null)
                    throw new InvalidDataException("A pointcrawl uses its own authored approach and wandering profiles.");
                var graph = root.Deserialize<DungeonSite>(Options);
                return graph != null && graph.IsValid() ? (null, graph)
                    : throw new InvalidDataException($"Invalid pointcrawl in {path}. Check the rooms, stage and effect references.");
            }

            var site = root.Deserialize<AuthoredQuarry>(Options);
            if (site is not { WanderingTable: null, RoadEncounters: null, RoadProfileOverride: null } || !site.IsValid())
                throw new InvalidDataException($"Invalid quarry in {path}.");
            if (wanderingPath == null) return (ReadRoadContent(site, roadPath, roadProfile, open), null);

            using var sidecar = open(wanderingPath);
            var wandering = JsonSerializer.Deserialize<QuarryWanderingTable>(sidecar, Options);
            var weighted = site with { WanderingTable = wandering };
            return wandering != null && weighted.IsValid() ? (ReadRoadContent(weighted, roadPath, roadProfile, open), null) :
                throw new InvalidDataException($"Invalid wandering table in {wanderingPath}.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"Could not read dungeon {path}.", exception);
        }
    }

    private static AuthoredQuarry ReadRoadContent(AuthoredQuarry site, string? path, string? profileOverride, Func<string, Stream> open)
    {
        if (path == null && profileOverride == null) return site;
        if (path == null) throw new InvalidDataException("A road profile requires its encounter pack.");
        using var stream = open(path);
        try
        {
            var pack = JsonSerializer.Deserialize<RoadEncounterPack>(stream, Options);
            var withRoad = site with { RoadEncounters = pack, RoadProfileOverride = profileOverride };
            return pack != null && withRoad.ValidRoadEncounters() ? withRoad :
                throw new InvalidDataException("Invalid road encounter content or quarry route binding.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"Could not read road encounters in {path}.", exception);
        }
    }

    internal static TownState Read(string path, out bool creditConfirmed)
    {
        using var stream = File.OpenRead(path);
        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;
        Save? save;
        if (root.TryGetProperty("save_version", out var version) && version.GetInt32() == 5)
        {
            // Preserve each actual period and private requirement. The global fixture
            // duration used by v5 no longer governs the Wizard's future decisions.
            var old = JsonNode.Parse(root.GetRawText())!;
            if (old["state"]?["research_conditions"] is JsonObject conditions) conditions.Remove("committed_days");
            save = old.Deserialize<Save>(Options);
        }
        else save = root.Deserialize<Save>(Options);
        bool legacy = save is { SaveVersion: 1, RulesVersion: "town-1", ContentVersion: "town-fixtures-1" };
        bool expeditionV2 = save is { SaveVersion: 2, RulesVersion: "expedition-1", ContentVersion: "quarry-fixtures-1" };
        bool settlementV3 = save is { SaveVersion: 3, RulesVersion: "settlement-1", ContentVersion: "quarry-fixtures-2" };
        bool advancesV4 = save is { SaveVersion: 4, RulesVersion: "class-advances-1", ContentVersion: "quarry-fixtures-3" };
        bool researchV5 = save is { SaveVersion: 5, RulesVersion: "wizard-research-1", ContentVersion: "quarry-fixtures-4" };
        bool researchV6 = save is { SaveVersion: 6, RulesVersion: "autonomous-research-1", ContentVersion: "quarry-fixtures-4" };
        bool booksV7 = save is { SaveVersion: 7, RulesVersion: "library-settlement-1", ContentVersion: "quarry-fixtures-4" };
        bool swordsV8 = save is { SaveVersion: 8, RulesVersion: "recovery-use-1", ContentVersion: "quarry-fixtures-5" };
        bool swordsV9 = save is { SaveVersion: 9, RulesVersion: "sword-choice-1", ContentVersion: "quarry-fixtures-6" };
        bool equipmentV10 = save is { SaveVersion: 10, RulesVersion: "encounter-equipment-1", ContentVersion: "quarry-fixtures-7" };
        bool journalsV11 = save is { SaveVersion: 11, RulesVersion: "journal-recovery-1", ContentVersion: "quarry-fixtures-7" };
        bool researchV12 = save is { SaveVersion: 12, RulesVersion: "research-funding-1", ContentVersion: "quarry-fixtures-7" };
        bool holyWaterV13 = save is { SaveVersion: 13, RulesVersion: "holy-water-1", ContentVersion: Content };
        bool decisionsV14 = save is { SaveVersion: 14, RulesVersion: "weighted-decisions-1", ContentVersion: Content };
        bool requestsV15 = save is { SaveVersion: 15, RulesVersion: "action-requests-1", ContentVersion: Content };
        bool lightV16 = save is { SaveVersion: 16, RulesVersion: "light-return-1", ContentVersion: Content };
        bool combatV17 = save is { SaveVersion: 17, RulesVersion: "quarry-combat-1", ContentVersion: Content };
        bool withdrawalV18 = save is { SaveVersion: 18, RulesVersion: "quarry-withdrawal-1", ContentVersion: Content };
        bool captureV19 = save is { SaveVersion: 19, RulesVersion: "covered-withdrawal-and-capture-1", ContentVersion: Content };
        bool firstPlayableV20 = save is { SaveVersion: 20, RulesVersion: "first-playable-1", ContentVersion: Content };
        bool authoredV21 = save is { SaveVersion: 21, RulesVersion: "first-playable-1", ContentVersion: AuthoredContent };
        bool townVisitsV22 = save is { SaveVersion: 22, RulesVersion: "town-visits-1", ContentVersion: Content or AuthoredContent };
        bool preparationV23 = save is { SaveVersion: 23, RulesVersion: "expedition-preparation-2", ContentVersion: Content or AuthoredContent };
        bool rathausV24 = save is { SaveVersion: 24, RulesVersion: "rathaus-visits-1", ContentVersion: Content or AuthoredContent or WanderingContent };
        bool december = save is { SaveVersion: DecemberVersion, RulesVersion: DecemberRules, ContentVersion: Content or AuthoredContent or WanderingContent };
        bool hiringNames = save is { SaveVersion: HiringNamesVersion, RulesVersion: HiringNamesRules, ContentVersion: AuthoredContent or WanderingContent };
        bool pointcrawl = save is { SaveVersion: 27, RulesVersion: PointcrawlContent, ContentVersion: PointcrawlContent }
            or { SaveVersion: 28, RulesVersion: CampaignContent, ContentVersion: CampaignContent }
            or { SaveVersion: 29, RulesVersion: WiesenContent, ContentVersion: WiesenContent }
            or { SaveVersion: 30, RulesVersion: BeneathContent, ContentVersion: BeneathContent }
            or { SaveVersion: 31, RulesVersion: CastleContent, ContentVersion: CastleContent }
            or { SaveVersion: 32, RulesVersion: CastleRumourRules, ContentVersion: CastleContent };
        bool current = rathausV24 || december || hiringNames || pointcrawl;
        if (save == null || !(legacy || expeditionV2 || settlementV3 || advancesV4 || researchV5 || researchV6 || booksV7 || swordsV8 || swordsV9 || equipmentV10 || journalsV11 || researchV12 || holyWaterV13 || decisionsV14 || requestsV15 || lightV16 || combatV17 || withdrawalV18 || captureV19 || firstPlayableV20 || authoredV21 || townVisitsV22 || preparationV23 || current))
            throw new InvalidDataException("Unsupported town save, rules or fixture version.");
        if (save.State?.QuarrySword == null || !Enum.IsDefined(save.State.QuarrySword.Appearance) ||
            !Enum.IsDefined(save.State.QuarrySword.Risk) ||
            save.State.QuarryLightRoute is { Valid: false } || save.State.QuarrySurrender is { Valid: false } ||
            new object?[] { save.State.QuarryLightRoute, save.State.QuarryContact, save.State.QuarryWithdrawal,
                save.State.QuarrySurrender }.Count(course => course != null) > 1 ||
            (save.State.QuarryContact is { } contact && !Enum.IsDefined(contact.Opponents)) || save.State.Tick < 0 || save.State.Negotiations == null ||
            save.State.SmallSite == null || !ValidAuthoredContent(save.State, save.ContentVersion) ||
            (save.State.OpeningSechser is int opening && (!save.State.GeneratedRecruitmentEnabled ||
                save.State.Market is { Funded: true } || !PlaytestEconomy.ValidStartingGrant(opening))) ||
            save.State.TownCostsKreuzer < 0 || !PlaytestEconomy.ValidPurchasedSupplies(save.State.PurchasedSupplies) ||
            !TownServices.ValidLedger(save.State) ||
            (!current && save.State.TownReceipts.Any(r => r.Order != null || r.SiteId == "tavern")) ||
            (save.State.Market != null && (!current || !save.State.Market.IsValid(save.State))) ||
            (save.State.PreparingExpedition && save.State.Search == RecruitmentPhase.Bargaining) ||
            (save.State.ActiveTownVisit != null && (!(current || preparationV23 || townVisitsV22) ||
                CitySite.Find(save.State.ActiveTownVisit) is not { WatchCost: 1 } ||
                save.State.PreparingExpedition || save.State.Search == RecruitmentPhase.Bargaining)) ||
            (save.State.RathausFixture && !current) || save.State.RathausPetitions.IsDefault ||
            (!save.State.RathausFixture && !save.State.LinkedQuarries && !save.State.RathausPetitions.IsEmpty) ||
            (!pointcrawl && (save.State.HiringNames != null) != hiringNames) ||
            (pointcrawl && save.State.HiringNames is { IsValid: false }) ||
            (hiringNames && (!save.State.GeneratedRecruitmentEnabled || save.State.HiringNames is not { IsValid: true })) ||
            (save.State.GeneratedRecruitmentEnabled && (!(december || hiringNames || pointcrawl) || !save.State.FirstPlayable)) ||
            save.State.Conversations is { } journal && (journal.Book == null || !journal.Book.Valid() ||
                journal.History.IsDefault || journal.History.Any(h => h == null)) ||
            !ValidApplicantProfiles(save.State) ||
            save.State.Introductions == null || !save.State.Introductions.ValidFor(save.State) ||
            save.State.Negotiations.Any(pair => save.State.Applicant(pair.Key) == null ||
                pair.Value?.Pay == null || pair.Value.Pay.Shares < 0 || pair.Value.Pay.DailyWageSilver < 0 ||
                (save.State.GeneratedRecruitmentEnabled && pair.Value.Pay != Hiring.Quote(save.State,
                    save.State.Applicant(pair.Key)!, pair.Value.Terms).Pay) ||
                (save.State.FirstPlayable && pair.Value.Hired !=
                    (pair.Value.PaidThroughTick is > 0 || save.State.IsVolunteer(pair.Key))) ||
                (pair.Value.OfferTick is int offered && (offered < 0 || offered > save.State.Tick)) ||
                (pair.Value.EndedTick is int ended && (!pair.Value.Hired || ended < 0 || ended > save.State.Tick)) ||
                pair.Value.AcceptanceRoll is < 3 or > 18 ||
                pair.Value.MoraleRoll is < 3 or > 18 || !Enum.IsDefined(pair.Value.Terms)))
            throw new InvalidDataException("Invalid town state.");
        // Earlier towns receive the fixture at load, with no backdated castings.
        if (save.SaveVersion < 13) save = save with { State = save.State with { HolyWater = new(new()) } };
        if (save.State.KeeperEvents.IsDefault || save.State.KeeperEvents.Length > KeeperDecisions.HistoryLimit ||
            save.State.KeeperEvents.Any(e => e == null || string.IsNullOrEmpty(e.Id) || e.Tick < 0 ||
                e.Tick > save.State.Tick || string.IsNullOrEmpty(e.Title) || e.Text == null ||
                e.AwaitingAcknowledgement && !e.Important) ||
            save.State.KeeperEvents.Select(e => e.Id).Distinct().Count() != save.State.KeeperEvents.Length ||
            save.State.FirstFuneralTick is <= 0 || save.State.FirstFuneralTick > save.State.Tick ||
            save.State.DebtDeadline is < 0 || save.State.DebtDeadline > (long)save.State.Tick + KeeperDecisions.DebtWatches)
            throw new InvalidDataException("Invalid keeper history or debt deadline.");
        creditConfirmed = save.CreditConfirmedThisWatch;
        if (!ValidRetainerAssignments(save.State)) throw new InvalidDataException("Invalid retainer assignment.");
        if (legacy)
        {
            // Existing hires, private rolls and the already-spent watches survive.
            // The first new search uses the old fixture identities.
            return save.State with { Expeditions = [], Search = RecruitmentPhase.Unsearched, SearchNumber = 0,
                Personalities = PersonalChoices.Assign(save.State, save.State.Negotiations.Keys),
                Negotiations = save.State.Negotiations.WithComparers(StringComparer.Ordinal) };
        }
        var stateJson = document.RootElement.GetProperty("state");
        if ((save.SaveVersion >= 5 && !stateJson.TryGetProperty("research", out _)) || !stateJson.TryGetProperty("expeditions", out _) || !stateJson.TryGetProperty("search", out _) ||
            !stateJson.TryGetProperty("search_number", out _) || !Enum.IsDefined(save.State.Search) ||
            save.State.SearchNumber < 0 || (save.State.SearchNumber == 0) != (save.State.Search == RecruitmentPhase.Unsearched) ||
            save.State.WagesPaid == null || save.State.WagesPaid.Any(p => !save.State.IsHired(p.Key) || p.Value < 0) ||
            save.State.Expeditions.IsDefault || !ValidExpeditions(save.State, save.SaveVersion == 31) ||
            !ValidResearch(save.State) || !Identification.Valid(save.State))
            throw new InvalidDataException("Invalid recruitment or expedition boundary.");
        if (save.State.Conversations != null && !save.State.Conversations.ValidFor(save.State))
            throw new InvalidDataException("Invalid persona scene history.");
        if (save.State.FirstFuneralTick != null && (!save.State.LinkedQuarries ||
            !save.State.Negotiations.Keys.Any(id => save.State.Status(id) == Whereabouts.ConfirmedDead)))
            throw new InvalidDataException("A funeral requires a confirmed expedition death.");
        if (save.State.PreparingSearchFor is int target && (!save.State.PreparingExpedition || !save.State.Searchable(target)))
            throw new InvalidDataException("Invalid rescue preparation target.");
        if (!SpellPreparation.ValidLoadouts(save.State))
            throw new InvalidDataException("Invalid prepared spell.");
        if (save.State.HolyWater == null || !save.State.HolyWater.ValidAt(save.State))
            throw new InvalidDataException("Invalid holy-water ritual.");
        if (TownServices.Treatment(save.State).GroupBy(day => (day.PatientId, day.StartTick)).Any(days => days.Count() > 1))
            throw new InvalidDataException("Overlapping treatment.");
        if (!Rathaus.ValidProgress(save.State)) throw new InvalidDataException("Invalid Rathaus petition progress.");
        if (!MorningAccounts.Valid(save.State)) throw new InvalidDataException("Invalid daily accounts.");
        // Older campaigns did not record the first negative watch. Start the
        // grace period at migration, but honour a breach of the hard floor now.
        if (!stateJson.TryGetProperty("keeper_events", out _))
            save = save with { State = KeeperDecisions.Settle(save.State) };
        // A legacy request may still refer to the morning it was first made,
        // even if the keeper has already reached another morning.
        if (save.State.Introductions.Current != null)
            save = save with { State = save.State with
                { Introductions = save.State.Introductions.OpenMorning(save.State.Tick) } };
        // Older volunteers may already have prepaid lodging. Keep the historical
        // expense and retire the renewal date, including during a trip.
        foreach (var id in save.State.Introductions.Shown)
            if (save.State.IsVolunteer(id) && save.State.Negotiations.TryGetValue(id, out var agreement) &&
                agreement.PaidThroughTick != null)
                save = save with { State = save.State with
                    { Negotiations = save.State.Negotiations.SetItem(id, agreement with { PaidThroughTick = null }) } };
        return save.State with { Market = save.State.Market is { } market ? MarketView.RestoreArmour(market) : null,
            Negotiations = save.State.Negotiations.WithComparers(StringComparer.Ordinal),
            Personalities = PersonalChoices.Assign(save.State, save.State.ApplicantProfiles.Keys
                .Concat(save.State.Negotiations.Keys).Concat(save.State.SearchApplicants().Select(a => a.Id))),
            ApplicantProfiles = save.State.ApplicantProfiles.WithComparers(StringComparer.Ordinal) };
    }

    private static bool ValidApplicantProfiles(TownState state)
    {
        if (state.ApplicantProfiles == null || state.Personalities == null ||
            state.Personalities.Any(p => string.IsNullOrWhiteSpace(p.Key) || !PersonalChoices.Valid(p.Value))) return false;
        if (state.CallEmployer is string employer && (!state.GeneratedRecruitmentEnabled ||
            state.Search != RecruitmentPhase.Bargaining || state.CallIds.IsDefault ||
            !state.ActiveHire(employer) || state.Applicant(employer) is not { Kind: HireKind.Adventurer } ||
            state.CallIds.Any(id => string.IsNullOrEmpty(id) || state.Applicant(id) is not { } person ||
                !Retainers.IsRetainer(person)))) return false;
        if (!state.GeneratedRecruitmentEnabled) return state.ApplicantProfiles.IsEmpty;
        if (!state.CallIds.IsDefault && (state.SearchNumber == 0 ||
            state.CallIds.Any(string.IsNullOrWhiteSpace) || state.CallIds.Distinct().Count() != state.CallIds.Length ||
            state.CallIds.Any(id => !state.ApplicantProfiles.ContainsKey(id)))) return false;
        if (state.Search == RecruitmentPhase.Bargaining && state.SearchApplicantIds().Any(id => !state.ApplicantProfiles.ContainsKey(id)))
            return false;
        var items = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (id, person) in state.ApplicantProfiles)
        {
            if (person == null || string.IsNullOrWhiteSpace(id) || id != person.Id || string.IsNullOrWhiteSpace(person.Name) ||
                person.PortraitVariant is not { } portrait || !Enum.IsDefined(portrait) ||
                // Pre-selection saves may omit the index. Later ones may specify an optional outfit.
                person.PortraitIndex is int index && (index < 1 || index > GeneratedRecruitment.PortraitCount(person.Kind, portrait)) ||
                person.OriginId is { } origin && string.IsNullOrWhiteSpace(origin) ||
                !Enum.IsDefined(person.Kind) || !Enum.IsDefined(person.Role) || person.Abilities is not { } scores ||
                new[] { scores.Strength, scores.Intelligence, scores.Willpower, scores.Agility, scores.Toughness, scores.Leadership }
                    .Any(score => score is < 3 or > 18) ||
                person.Equipped.IsDefault || person.Equipped.Any(item => item == null || string.IsNullOrWhiteSpace(item.Id) ||
                    !Enum.IsDefined(item.Load) || !Enum.IsDefined(item.MeleeWeapon) || !items.Add(item.Id)) ||
                person.Spellbook.IsDefault || person.SkillIncreases == null) return false;
            bool validClass = person.Kind switch
            {
                HireKind.Adventurer => person.Level == 1 && person.Role != FormationRole.Support &&
                    person.Class is "Fighter" or "Magic-User" or "Specialist" or "Cleric",
                HireKind.Linkboy => person.Level == 0 && person.Role == FormationRole.Support && person.Class == "Linkboy",
                HireKind.Labourer => person.Level == 0 && person.Role == FormationRole.Support && person.Class == "Labourer",
                HireKind.Marksman => ValidMercenary(FormationRole.Ranged),
                _ => ValidMercenary(FormationRole.Melee)
            };
            if (!validClass) return false;

            bool ValidMercenary(FormationRole role) => person.Level == 0 && person.Role == role &&
                person.Class == "Warrior" && scores == new AbilityScores(10, 10, 10, 10, 10, 10);
        }
        return true;
    }

    private static bool ValidRetainerAssignments(TownState state)
    {
        var retainers = new HashSet<string>(StringComparer.Ordinal);
        return !state.RetainerAssignments.IsDefault && state.RetainerAssignments.All(a => a != null &&
            state.Applicant(a.RetainerId) is { } hired && Retainers.IsRetainer(hired) &&
            state.ActiveHire(a.RetainerId) && retainers.Add(a.RetainerId) &&
            state.Applicant(a.EmployerId) is { Kind: HireKind.Adventurer } && state.IsHired(a.EmployerId)) &&
            (!state.GeneratedRecruitmentEnabled || state.Negotiations.Where(pair => state.ActiveHire(pair.Key))
                .All(pair => !Retainers.IsMercenary(state.Applicant(pair.Key)!) || retainers.Contains(pair.Key)));
    }

    private static bool ValidEmployerGroups(TownState state, LibraryEntry entry)
    {
        if (entry.EmployerGroups.IsDefault) return false;
        if (entry.EmployerGroups.IsEmpty) return true; // Departures saved before employer groups have no receipt.
        var employerIds = new HashSet<string>(StringComparer.Ordinal);
        var retainerIds = new HashSet<string>(StringComparer.Ordinal);
        return entry.EmployerGroups.All(group => group != null && !group.RetainerIds.IsDefault &&
            state.Applicant(group.EmployerId) is { Kind: HireKind.Adventurer } employer &&
            employerIds.Add(group.EmployerId) && group.Allowance == Retainers.Allowance(employer) &&
            group.RetainerIds.Length <= group.Allowance && group.RetainerIds.All(id =>
                state.Applicant(id) is { } candidate && Retainers.IsRetainer(candidate) && retainerIds.Add(id))) &&
            employerIds.Concat(retainerIds).ToHashSet(StringComparer.Ordinal).SetEquals(entry.Roster);
    }

    private static bool ValidObservation(Observation? observation, LibraryEntry entry)
    {
        if (observation == null) return false;
        bool roadAction = observation.Action is "RoadWorkStarted" or "RoadWorkFinished" or "RoadEncounterResolved" or "RoadRumourHeard";
        if (roadAction != (observation.RoadWitness != null)) return false;
        if (observation.RoadWitness is { } road && (observation.Subject == null || string.IsNullOrWhiteSpace(road.Report) ||
            road.LearnedWaypoints.IsDefault || road.LearnedConnections.IsDefault ||
            road.LearnedWaypoints.Any(string.IsNullOrWhiteSpace) ||
            road.LearnedConnections.Any(id => id == null || id.Split("--") is not [{ Length: > 0 }, { Length: > 0 }]) ||
            observation.Actor != null && !entry.Roster.Contains(observation.Actor))) return false;
        if (observation.WanderingCue is { } cue &&
            (!QuarryWanderingTable.IsCueAction(observation.Action) || string.IsNullOrWhiteSpace(cue))) return false;
        bool dungeonAction = observation.Action is "DungeonCue" or "DungeonRoomMapped" or "DungeonPassageMapped" or
            "DungeonPickupSeen" or "DungeonPickupTaken" or "DungeonPickupPlaced" or "DungeonPickupSpent" or
            "DungeonReport" or "DungeonMissingWitness" or "DungeonDeathIdentified";
        if (observation.DefeatedHitDice is < 0 or > 20 ||
            observation.DefeatedHitDice > 0 && observation.Action != "DungeonReport" ||
            observation.Opening is { } opening && (!opening.Valid ||
                observation.Action != (opening.Ambush ? "DogSurprisedParty" : "MetBayDog")) ||
            dungeonAction != (observation.DungeonText != null) ||
            dungeonAction && (string.IsNullOrWhiteSpace(observation.DungeonText) || string.IsNullOrWhiteSpace(observation.Subject) ||
                observation.Actor != null && !entry.Roster.Contains(observation.Actor))) return false;
        if (observation.Action is "DungeonDeathIdentified" or "DungeonMissingWitness" && observation.Value is null or <= 0)
            return false;
        if (observation.Equipment is not { } equipment) return true;
        return observation.Action == "Died" && observation.Actor != null && entry.Roster.Contains(observation.Actor) &&
            !equipment.CarriedIds.IsDefault && equipment.CarriedIds.All(id => !string.IsNullOrWhiteSpace(id)) &&
            equipment.CarriedIds.Distinct(StringComparer.Ordinal).Count() == equipment.CarriedIds.Length &&
            (!equipment.ShieldReadied || equipment.CarriedIds.Any(id => PlaytestEconomy.SupplyKind(id) == TownFixtures.Shield.Id)) &&
            (equipment.ReadiedSwordId == null || equipment.CarriedIds.Contains(equipment.ReadiedSwordId));
    }

    internal static bool ValidWiesen(DungeonSite? site, AuthoredQuarry quarry, DungeonSite linked) =>
        site is { Id: "wiesen",
            Anchor: { Map: "sterzing-stage-a", X: 941, Y: 685, Width: 1769, Height: 1388 },
            Approach: { Id: "wiesen-approach", To: "wiesen-1-door", OutwardWatches: 1, HomewardWatches: 1, EncountersInSix: 0 },
            Rumours: [{ Id: "wiesen-dairymaid", Subject: "wiesen", Weight: 8, RepeatWeight: 1 }] } &&
        site.IsValid() && site.Rumours[0].Grants.Length == 2 &&
        !quarry.Rumours.Concat(linked.Rumours).Any(r => r.Id == site.Rumours[0].Id) &&
        !site.Pickups.Select(p => p.Id).Intersect(linked.Pickups.Select(p => p.Id).Concat([quarry.Pay.Id, quarry.Stash.Id])).Any() &&
        !site.Rooms.Select(r => r.Id).Intersect(linked.Rooms.Select(r => r.Id)
            .Concat([quarry.Mouth.Id, quarry.Fork.Id, quarry.Recess.Id, quarry.Bay.Id])).Any() &&
        !site.Edges.Select(e => e.Id).Intersect(linked.Edges.Select(e => e.Id).Concat(quarry.Passages.Select(p => p.Id))).Any() &&
        !site.Objectives.Select(o => o.Id).Intersect(linked.Objectives.Select(o => o.Id)).Any();

    internal static bool ValidCastle(DungeonSite? site) =>
        site is { Id: CastleForecast.SiteId,
            Anchor: { Map: "sterzing-stage-b", X: 895, Y: 777, Width: 1769, Height: 1388 },
            Approach: { Id: "rf-approach", To: "rf-01", OutwardWatches: 2, HomewardWatches: 2 } } &&
        site.IsValid() && site.Rooms.Length == 66 && site.Edges.Length == 91 &&
        site.Rumours.Length == 2 && site.Rumours.All(r => r.Subject == CastleForecast.SiteId &&
            r.Id is "rf-baggage-rumour" or "rf-porter-rumour" && r.Grants.Length == 2 &&
            r.Grants.Contains(site.Approach.Id) && r.Grants.Contains(site.Approach.To)) &&
        site.VisitFlags.Contains("rf-authorized") && site.VisitFlags.Contains("rf-first-stop") &&
        site.Flags.Contains("rf-released") && site.AllCues().Any(c => c.Id == "rf-warning") &&
        site.Rooms.All(r => r.Id.StartsWith("rf-", StringComparison.Ordinal)) &&
        site.Edges.All(e => e.Freight != null) &&
        site.Pickups.All(p => p.Id.StartsWith("rf-", StringComparison.Ordinal)) &&
        site.Pickups.Sum(p => (long)p.Silver) == 20000;

    internal static bool ValidBeneath(DungeonSite? site) =>
        site is { Id: MegadungeonEntrances.SiteId, Rooms.Length: 7 } && site.IsValid() &&
        site.Approach.Id == MegadungeonEntrances.All[0].ApproachId && site.Approach.To == MegadungeonEntrances.All[0].RegionId &&
        MegadungeonEntrances.All.All(e => site.Rooms.Any(r => r.Id == e.RegionId)) &&
        (site.Rooms.All(r => r.Depth == 0) || site.Rooms.All(r => r.Depth > 0)) &&
        site.Rooms.All(r => RegionalFind.Rate(r.Id) > 0 && site.Wandering.Any(w => w.Id == r.Wandering)) &&
        site.Edges.All(e => !e.OneWay && e.Access == null) && site.Pickups.All(p => p.Kind is "coins" or "valuable") &&
        site.Wandering.All(w => w.Results.All(r => r is { Once: false, NeedsApproach: false, Contact: null, Fallback: null }
            && r.Cue.DarkText != null)) &&
        site.Triggers.All(t => t is { Activation: "optional", Contact: null } && RegionalRequirement(t.Requires)) &&
        site.Stages.All(s => s.KnockOpens == null && s.Inspections.IsDefaultOrEmpty &&
            s.Options.Any(o => o.Requires == null && o.Spell == null) &&
            s.Options.All(o => o.QuickWith.IsDefault && !o.Emergency && RegionalRequirement(o.Requires) &&
                (o.Spell == null || SpellPreparation.CanStudy(o.Spell)) &&
                o.Check is null or { Kind: "skill" or "climb" or "architecture" or "doors" or "tinkering" or
                    "sleight-of-hand" or "search" or "leadership" or "strength" } &&
                RegionalOutcome(o.Result) && RegionalOutcome(o.Failure) && RegionalOutcome(o.OnNaturalSix)));

    private static bool RegionalRequirement(DungeonRequirement? rule) =>
        rule is null or { CaptiveTask: null, NoCaptive: false, LocalObject: null };

    private static bool RegionalOutcome(DungeonOutcome? outcome) => outcome == null ||
        outcome.Next == null && !outcome.Effects.IsEmpty &&
        outcome.Effects.All(e => e.Kind is "set-flag" or "report" or "damage" or "expose" or "regional-find");

    private static bool ValidAuthoredContent(TownState state, string contentVersion)
    {
        if ((state.Wiesen != null) != (contentVersion is WiesenContent or BeneathContent or CastleContent) ||
            (state.Reifenstein != null) != (contentVersion == CastleContent) ||
            state.Reifenstein != null && !ValidCastle(state.Reifenstein) ||
            (state.Beneath != null) != (contentVersion is BeneathContent or CastleContent) ||
            state.Beneath != null && !ValidBeneath(state.Beneath)) return false;
        if (contentVersion is CampaignContent or WiesenContent or BeneathContent or CastleContent)
        {
            if (state.AuthoredQuarry is not { Id: "thuins-old-quarry", WanderingTable: not null, RoadEncounters: not null } start ||
                state.Dungeon is not { Id: "ktt-old-quarry" } next || !start.IsValid() || !next.IsValid() ||
                state.Wiesen != null && !ValidWiesen(state.Wiesen, start, next) ||
                !state.GeneratedRecruitmentEnabled || state.Market == null) return false;
        }
        else if (contentVersion == PointcrawlContent)
        {
            if (state.Dungeon is not { } graph || state.AuthoredQuarry != null || !graph.IsValid()) return false;
        }
        else
        {
            if (state.Dungeon != null) return false;
            if (contentVersion is not (AuthoredContent or WanderingContent))
                return state.AuthoredQuarry == null && state.RumourHistory.IsDefault;
            if (state.AuthoredQuarry is not { } site || !site.IsValid() ||
                (site.WanderingTable != null) != (contentVersion == WanderingContent)) return false;
        }
        if (!state.FirstPlayable || state.RumourHistory.IsDefault) return false;
        var rumours = state.OpeningRumours;
        var known = new HashSet<string>(StringComparer.Ordinal);
        int lastTick = 0;
        foreach (var hearing in state.RumourHistory)
        {
            if (hearing == null || hearing.Tick < 1 || hearing.Tick < lastTick || hearing.Tick > state.Tick) return false;
            var rumour = rumours.FirstOrDefault(r => r.Id == hearing.Id);
            if (rumour == null || hearing.Repeat != known.Contains(hearing.Id) ||
                hearing.SubjectExhausted != (hearing.Repeat &&
                    rumours.Where(r => r.Subject == rumour.Subject).All(r => known.Contains(r.Id)))) return false;
            known.Add(hearing.Id);
            lastTick = hearing.Tick;
        }
        return true;
    }

    private static bool ValidResearch(TownState state)
    {
        if (state.Research.IsDefault || state.ResearchConditions is { IsValid: false } || state.PendingResearch == null)
            return false;
        var grants = state.Expeditions.SelectMany(e => e.Entry.Reports)
            .SelectMany(r => r.Settlement.Awards.Where(a => a.ResearchSubject != null)
                .Select(a => (a.Id, Subject: a.ResearchSubject!, r.ReturnTick, a.LevelAfter))).ToArray();
        if (grants.Any(g => state.Applicant(g.Id) is not { Class: "Magic-User" } wizard ||
            g.LevelAfter is < 2 or > 6 || WizardResearch.SpellLevel(g.Subject) != (g.LevelAfter + 1) / 2 ||
            wizard.Spellbook.Contains(g.Subject)) || grants.DistinctBy(g => (g.Id, g.Subject)).Count() != grants.Length)
            return false;

        var project = state.ResearchConditions?.PaidProject;
        var paidFees = new System.Collections.Generic.Dictionary<string, long>();
        var learned = new System.Collections.Generic.HashSet<(string, string)>();
        var nextAvailable = new System.Collections.Generic.Dictionary<string, long>();
        foreach (var attempt in state.Research)
        {
            if (attempt?.Period is not { } p || !Enum.IsDefined(p.Status) || p.CommittedDays < 1 ||
                p.StartTick < 0 || p.StartTick > state.Tick || attempt.RequiredDays < 1 ||
                p.CostSilver < 0 || p.WizardId == null ||
                learned.Contains((p.WizardId, p.Subject)) ||
                (nextAvailable.TryGetValue(p.WizardId, out long earliest) && p.StartTick < earliest)) return false;
            bool granted = grants.Any(g => g.Id == p.WizardId && g.Subject == p.Subject && g.ReturnTick <= p.StartTick);
            if (p.CostSilver == 0)
            {
                if (!granted) return false;
            }
            else
            {
                if (granted || project == null || project.Subject != p.Subject || project.CostSilver != p.CostSilver ||
                    !state.IsHired(p.WizardId) ||
                    state.Applicant(p.WizardId) is not { Class: "Magic-User" } wizard ||
                    wizard.Spellbook.Contains(p.Subject)) return false;
                var earlierAwards = state.Expeditions.SelectMany(e => e.Entry.Reports).Where(r => r.ReturnTick <= p.StartTick)
                    .SelectMany(r => r.Settlement.Awards).Where(a => a.Id == p.WizardId).ToArray();
                if (WizardResearch.SpellLevel(p.Subject) > ((earlierAwards.LastOrDefault()?.LevelAfter ?? 1) + 1) / 2) return false;
                paidFees.TryGetValue(p.WizardId, out long spent);
                paidFees[p.WizardId] = spent + p.CostSilver;
                state.WagesPaid.TryGetValue(p.WizardId, out long wages);
                if (paidFees[p.WizardId] - earlierAwards.Sum(a => (long)a.Silver) > wages) return false;
            }
            long due = (long)p.StartTick + 4L * p.CommittedDays;
            if (due > int.MaxValue) return false;
            bool valid = p.Status switch
            {
                ResearchStatus.InProgress => p.EndTick == null && state.Tick < due && state.Status(p.WizardId) == Whereabouts.InTown,
                ResearchStatus.Interrupted => p.EndTick >= p.StartTick && p.EndTick < due && p.EndTick <= state.Tick,
                ResearchStatus.Learned => p.EndTick == due && due <= state.Tick && p.CommittedDays >= attempt.RequiredDays,
                ResearchStatus.TooShort => p.EndTick == due && due <= state.Tick && p.CommittedDays < attempt.RequiredDays,
                _ => false
            };
            if (!valid) return false;
            if (p.Status == ResearchStatus.Learned) learned.Add((p.WizardId, p.Subject));
            nextAvailable[p.WizardId] = p.EndTick ?? due;
        }
        foreach (var (id, plan) in state.PendingResearch)
        {
            if (project == null || plan == null || plan.Subject != project.Subject || plan.CostSilver != project.CostSilver ||
                plan.CommittedDays < 1 || !state.IsHired(id)) return false;
            var person = state.Progress(id).Person;
            if (person.Class != "Magic-User" || person.Spellbook.Contains(plan.Subject) ||
                WizardResearch.SpellLevel(plan.Subject) > (person.Level + 1) / 2 ||
                state.Research.Any(a => a.Period.WizardId == id && a.Period.Subject == plan.Subject &&
                    a.Period.Status == ResearchStatus.InProgress)) return false;
        }
        return true;
    }

    private static bool ValidDungeonDelve(DungeonSite site, DungeonDelveRecord delve, LibraryEntry entry, ulong campaignSeed)
    {
        if (delve.World is not { } world || world.Flags.IsDefault || world.Objects.IsDefault || world.SpentWandering.IsDefault ||
            !site.ValidFurnishings(world.Furnishings, entry.DepartureTick, campaignSeed) ||
            world.Furnishings.Any(f => f.BrokenAt > delve.Tick) ||
            world.Flags.Except(site.Flags).Any() || world.Flags.Distinct().Count() != world.Flags.Length ||
            world.SpentWandering.Except(site.Wandering.SelectMany(w => w.Results).Where(w => w.Once).Select(w => w.Id)).Any() ||
            world.SpentWandering.Distinct().Count() != world.SpentWandering.Length ||
            !world.Objects.Select(o => o?.Id).SequenceEqual(site.Pickups.Select(p => p.Id)) ||
            world.Objects.Any(o => o.Bound && (o.Exposed || o.Room == null || o.Claim != null) ||
                o.Claim is { } claim && (o.Room != null || claim <= 0 || claim > entry.DepartureTick) ||
                o.Room != null && !site.Rooms.Any(r => r.Id == o.Room)) ||
            world.StagedGear.IsDefault || world.StagedGear.Any(s => s == null || !HasText(s.Id) || !HasText(s.OwnerId) ||
                !site.Rooms.Any(r => r.Id == s.Room)) ||
            world.StagedGear.Select(s => (Owner: s.Personal ? s.OwnerId : "", s.Id)).Distinct().Count() != world.StagedGear.Length ||
            world.Decoys.IsDefault || world.Decoys.Any(d => d == null || !HasText(d.Id) || !HasText(d.OwnerId) ||
                d.DepartureTick <= 0 || d.DepartureTick > entry.DepartureTick || !site.Edges.Any(e => e.Id == d.Passage &&
                    (e.From == d.Room || !e.OneWay && e.To == d.Room))) ||
            world.Decoys.Select(d => d.Id).Distinct().Count() != world.Decoys.Length ||
            world.Opponents.IsDefault || world.Opponents.Select(o => o?.Id).Distinct().Count() != world.Opponents.Length ||
            world.Opponents.Any(o => o == null || !site.Opponents.Any(e => e.Id == o.Id && e.Persistent &&
                o.Remaining >= 0 && o.Remaining <= e.Total) || o.Displaced && o.Remaining == 0) ||
            world.ClearedSkeletons.IsDefault || world.ClearedSkeletons.Distinct().Count() != world.ClearedSkeletons.Length ||
            world.BrokenReliefs.IsDefault || world.BrokenReliefs.Distinct().Count() != world.BrokenReliefs.Length ||
            world.BrokenReliefs.Any(id => !site.Stages.SelectMany(s => s.Options).SelectMany(o =>
                o.Result.Effects.Concat(o.Failure?.Effects ?? []).Concat(o.OnNaturalSix?.Effects ?? []))
                .Any(e => e.Kind == "embrace" && e.Id == id)) ||
            world.ClearedSkeletons.Any(id => !HasText(id) || !id.StartsWith("dungeon-remains-", StringComparison.Ordinal)) ||
            !site.Rooms.Any(r => r.Id == delve.EndRoom) || !ValidTurns(delve.Turns) || delve.NoiseChecks < 0 ||
            (delve.StrandedPassage == null ? delve.StrandedPassageFeet != null : !site.Edges.Any(e => e.Id == delve.StrandedPassage &&
                (e.OneWay || e.Access != null || e.Freight != null) && (e.From == delve.EndRoom || !e.OneWay && e.To == delve.EndRoom) &&
                delve.StrandedPassageFeet > 0 && delve.StrandedPassageFeet < e.Feet)) ||
            delve.NoiseTrace.IsDefault || !delve.NoiseTrace.IsEmpty && (delve.NoiseChecks != delve.NoiseTrace.Length ||
                delve.NoiseTrace.Any(n => n == null || n.AfterTurn < 0 ||
                    !site.Rooms.Any(r => r.Id == n.Location) && !site.Edges.Any(e => e.Id == n.Location) ||
                    n.Profile != null && !site.Wandering.Any(w => w.Id == n.Profile))) ||
            delve.Fights.IsDefault || delve.Fights.Any(f => f == null || !HasText(f.Id) || f.Rounds is < 1 or > 15 ||
                f.Opening is { Valid: false } || f.WoundsRemaining < 0 || f.RangedDamage < 0 || f.EnemyAttacks < 0 || f.EnemyAttacks > f.Rounds *
                (world.Furnishings.FirstOrDefault(x => x.Id == f.Id)?.Living?.MaxAttacks ?? site.Opponents.FirstOrDefault(o => o.Id == f.Id)?.Count ?? 1) || f.OpeningFeet is < 1 or > 120 || f.Approach != null && (!f.Wandering || !site.Edges.Any(e => e.Id == f.Approach))) ||
            delve.Embraces.IsDefault || delve.Embraces.Any(e => e == null || !HasText(e.Id) || !entry.Roster.Contains(e.Captive) ||
                e.Helper != null && (!entry.Roster.Contains(e.Helper) || e.Helper == e.Captive) || e.HeldTurns is < 1 or > 3 ||
                (e.SharedDamage != null) != (e.Helper != null) || e.SharedDamage is <= 0 || e.Set && e.HeldTurns != 3) ||
            delve.Transfers.IsDefault || delve.Transfers.Any(t => t == null || !site.Pickups.Any(p => p.Id == t.ItemId) ||
                t.Turn <= 0 || t.Turn > delve.Turns.Length ||
                !site.Edges.Any(e => e.From == t.From && e.To == t.To || !e.OneWay && e.To == t.From && e.From == t.To) ||
                (t.Receiver == null ? t.DeviceRoll != null || t.DeviceTarget != null || t.Damage != null :
                    !entry.Roster.Contains(t.Receiver) || t.DeviceRoll is null or < 1 or > 20 || t.DeviceTarget is null or < 1 or > 20 ||
                    (t.DeviceRoll < t.DeviceTarget ? t.Damage is null or < 1 or > 6 : t.Damage != null))) ||
            delve.Branches.IsDefault || delve.Branches.Any(b => b == null || !entry.Roster.Contains(b.PersonId) ||
                !site.Rooms.Any(r => r.Id == b.EndRoom) || !ValidTurns(b.Turns)))
            return false;
        return true;

        static bool HasText(string? value) => !string.IsNullOrWhiteSpace(value);
        bool ValidTurns(ImmutableArray<DungeonTurn> turns) => !turns.IsDefault &&
            turns.Select((turn, index) => turn != null && turn.Number == index + 1 && HasText(turn.Action) &&
                turn.LightRemaining is >= 0 and <= 24 && turn.Pace is 0 or 30 or 60 or 90 or 120 &&
                (turn.CrossingOrder.IsDefault || turn.Action is "move" or "backtrack" && !turn.CrossingOrder.IsEmpty &&
                    turn.CrossingOrder.All(HasText) && turn.CrossingOrder.Distinct().Count() == turn.CrossingOrder.Length &&
                    site.Edges.Any(e => e.Id == turn.Location && e.Access == "empty-pack")) &&
                (turn.PassageFeet is { } feet
                    ? site.Edges.Any(e => e.Id == turn.Location && feet >= 0 && feet <= e.Feet)
                    : site.Rooms.Any(r => r.Id == turn.Location) || site.Edges.Any(e => e.Id == turn.Location))).All(valid => valid);
    }

    private static bool ValidPointcrawlHistory(DungeonSite site, DungeonDelveRecord delve, DungeonWorld? previous, int departure)
    {
        var world = delve.World;
        previous = previous?.NextVisit(site);
        foreach (var enemy in site.Opponents.Where(o => o.Persistent))
        {
            var expected = previous?.Opponents.FirstOrDefault(o => o.Id == enemy.Id);
            foreach (var fight in delve.Fights.Where(f => f.Id == enemy.Id))
            {
                if (expected is { Displaced: true } or { Remaining: 0 } ||
                    fight.WoundsRemaining > (expected?.Remaining ?? enemy.Total))
                    return false;
                expected = new(enemy.Id, fight.WoundsRemaining, fight.Won && fight.WoundsRemaining > 0);
            }
            if (world.Opponents.FirstOrDefault(o => o.Id == enemy.Id) != expected) return false;
        }

        // A shared post opens both approaches through the victory effect on its inward gate.
        foreach (var trigger in site.Triggers.Where(t => t.Activation == "approach"))
        {
            var gate = site.Edges.First(e => e.Id == trigger.Location).InwardFlag;
            // Castle gates can also be opened with a permit, a tool or a diversion.
            if (gate == null || site.Id == CastleForecast.SiteId) continue;
            foreach (var option in site.Stages.First(s => s.Id == trigger.Stage).Options)
            {
                if (option.Check is not { Kind: "combat", Subject: var guard } ||
                    !site.Opponents.Any(o => o.Persistent && o.Id == guard) ||
                    !option.Result.Effects.Any(e => e.Kind == "set-flag" && e.Id == gate)) continue;
                bool open = world.Flags.Contains(gate);
                var post = world.Opponents.FirstOrDefault(o => o.Id == guard);
                if (open && post is not ({ Displaced: true } or { Remaining: 0 })) return false;
                // A simultaneous incapacitation can leave a dead guard without a published victory.
                if (!open && (post?.Displaced == true || previous?.Flags.Contains(gate) == true ||
                    delve.Fights.Any(f => f.Id == guard && f.Won))) return false;
            }
        }

        // Equipment may be reissued and placed back in a room. Finite prizes keep their first claim.
        for (int i = 0; i < site.Pickups.Length; ++i)
        {
            if (site.Pickups[i].Kind == "equipment") continue;
            int? prior = previous?.Objects[i].Claim;
            if (world.Objects[i].Claim != prior && (prior != null || world.Objects[i].Claim != departure))
                return false;
        }
        return true;
    }

    private static bool ValidJourney(TownState state, Expedition trip, HashSet<string> flags, HashSet<string> claimed)
    {
        var entry = trip.Entry;
        if (MegadungeonEntrances.For(entry.Destination) is not { } mouth) return trip.Beneath == null;
        if (state.Beneath is not { } site || trip.Beneath is not { } visit ||
            !MegadungeonMap.Known(state, mouth, entry.DepartureTick) ||
            entry.ExpectedReturnTick != state.EstimateReturn(entry.Destination, entry.DepartureTick) ||
            trip.SearchTarget != null || trip.Fugitive != null || trip.SecondFugitive != null ||
            visit.LanternWatches is < 0 or > 2 || visit.Exposure is < 0 or > 28 ||
            visit.Trail.IsDefault || visit.Flags.IsDefault || visit.Claimed.IsDefault ||
            visit.Flags.Any(f => !site.Flags.Contains(f) || !flags.Add(f)) ||
            visit.Claimed.Any(id => !site.Pickups.Any(p => p.Id == id) || !claimed.Add(id)) ||
            entry.Reports.Length > 1 || !entry.Reports.IsEmpty && trip.Main != null) return false;

        string here = mouth.RegionId;
        var seen = new HashSet<string> { here };
        foreach (var id in visit.Trail)
        {
            var edge = site.Edges.FirstOrDefault(e => e.Id == id);
            if (edge == null || edge.InwardFlag != null && !flags.Contains(edge.InwardFlag)) return false;
            string? next = edge.From == here ? edge.To : edge.To == here ? edge.From : null;
            if (next == null || !seen.Add(next)) return false;
            here = next;
        }
        if (visit.Region != here || trip.Main is { } group && group.Activity switch
        {
            Activity.OutboundRoad => group.WatchesLeft > mouth.OutwardWatches || visit.Returning || !visit.Trail.IsEmpty,
            Activity.HomewardRoad => group.WatchesLeft > mouth.HomewardWatches || !visit.Returning || !visit.Trail.IsEmpty,
            Activity.Delve => group.WatchesLeft != 1,
            Activity.Stranded => false,
            _ => true
        }) return false;

        var log = trip.Main?.Log ?? entry.Reports.FirstOrDefault()?.Log ?? trip.Journal?.Log;
        if (log == null) return !entry.Disappeared.IsEmpty;
        var notes = log.Value;
        // A pre-oil save may record one lantern watch without a charge. Only
        // the actual lamp and a spent, witnessed flask can power a second one.
        if (visit.ChargedLantern is { } lantern &&
            (visit.LanternWatches != 1 || trip.Main is not { Activity: Activity.Delve } delving ||
             PlaytestEconomy.SupplyKind(lantern) != "lantern" ||
             !delving.Members.Any(m => m.Supplies.Contains(lantern)) ||
             !notes.Any(o => o.Action is "LitLantern" or "RefuelLantern" && o.Subject is { } oil &&
                 PlaytestEconomy.SupplyKind(oil) == "lamp-oil" && trip.UsedSupplies.Contains(oil)))) return false;
        var finds = new Dictionary<string, (int Value, LootKind Kind)>();
        var finite = new List<string>();
        for (int index = 0; index < notes.Length; index++)
        {
            var note = notes[index];
            if (note.Tick < entry.DepartureTick || note.Tick > state.Tick) return false;
            if (note.Action != "DungeonPickupTaken") continue;
            if (note.Subject == null) return false;
            if (!note.Subject.StartsWith("regional:", StringComparison.Ordinal))
            {
                finite.Add(note.Subject);
                continue;
            }
            bool From(string source) => note.Subject == RegionalFind.Id(entry.DepartureTick, note.Tick, index, source);
            bool surface = entry.Briefing?.Goal == ExpeditionGoal.SurveySurface;
            var room = site.Rooms.FirstOrDefault(r => r.Id == note.Location);
            if (room == null || note.Value is not int amount ||
                RegionalFind.KindFor(room, amount, surface) is not { } kind ||
                !finds.TryAdd(note.Subject, (amount, kind))) return false;
            if (surface)
            {
                if (room.Id != mouth.RegionId || room.Depth == 0 || !From(RegionalFind.Surface)) return false;
                continue;
            }
            if (room.Depth > 0 && (From(RegionalFind.Section) || From(RegionalFind.Spoils))) continue;
            if (!site.Stages.SelectMany(s => s.Options).SelectMany(o =>
                    o.Result.Effects.Concat(o.Failure?.Effects ?? []).Concat(o.OnNaturalSix?.Effects ?? []))
                    .Any(e => e.Kind == "regional-find" && From(e.Id))) return false;
        }
        if (!visit.Claimed.SequenceEqual(finite)) return false;
        var mapped = notes.Where(o => o.Action == "DungeonPassageMapped").ToArray();
        if (!visit.Trail.SequenceEqual(mapped.Take(visit.Trail.Length).Select(o => o.Subject!))) return false;
        string last = mouth.RegionId;
        foreach (var o in mapped)
        {
            var edge = site.Edges.FirstOrDefault(e => e.Id == o.Subject);
            if (edge == null || o.Location != edge.Id || !o.Mapped ||
                edge.InwardFlag != null && !flags.Contains(edge.InwardFlag) || last != edge.From && last != edge.To) return false;
            last = last == edge.From ? edge.To : edge.From;
        }
        if (!visit.Returning && entry.Briefing?.TargetId is { } target &&
            (!MegadungeonMap.Reported(state, mouth, entry.DepartureTick).Paths().TryGetValue(target, out var path) ||
                path.Length <= visit.Trail.Length && here != target || !visit.Trail.SequenceEqual(path.Take(visit.Trail.Length))))
            return false;
        return (trip.Main?.Members ?? entry.Reports.FirstOrDefault()?.Returned ?? []).SelectMany(m => m.Loot)
            .All(i => finds.TryGetValue(i.Id, out var find)
                ? i.Kind == find.Kind && find.Value == i.SilverValue && i.QualifiesForXp
                : visit.Claimed.Contains(i.Id) && site.Pickups.Any(p => p.Id == i.Id && p.Silver == i.SilverValue &&
                i.Kind == (p.Kind == "coins" ? LootKind.Coins : LootKind.Valuable)));
    }

    private static bool ValidExpeditions(TownState state, bool legacyCastle)
    {
        var ids = new System.Collections.Generic.HashSet<string>();
        var supplies = new System.Collections.Generic.HashSet<string>();
        var recoveredItems = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
        var journals = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
        var issuedSwords = new System.Collections.Generic.Dictionary<string, int>(StringComparer.Ordinal);
        var issuedProps = new System.Collections.Generic.Dictionary<string, int>(StringComparer.Ordinal);
        var departures = new HashSet<int>();
        var beneathFlags = new HashSet<string>();
        var beneathClaims = new HashSet<string>();
        var active = new List<Expedition>();
        QuarryWorld? priorQuarry = null;
        var latestWorlds = new Dictionary<string, DungeonWorld>(StringComparer.Ordinal);
        int lastDeparture = 0;
        Dictionary<string, Item>? marketStock = null;
        foreach (var trip in state.Expeditions)
        {
            if (trip?.Entry is not { } entry || entry.DepartureTick <= lastDeparture || entry.DepartureTick > state.Tick ||
                !state.KnowsDestination(entry.Destination) || !state.SupportsOrder(entry.Destination, entry.Order) ||
                entry.Roster.IsDefaultOrEmpty || entry.DispatchPacking.IsDefault || !ValidEmployerGroups(state, entry) ||
                entry.ExpectedReturnTick <= entry.DepartureTick || entry.ExpectedReturnTick - entry.DepartureTick > PlaytestEconomy.WeekWatches ||
                entry.Roster.Distinct().Count() != entry.Roster.Length || entry.Roster.Any(id => id == null || !state.IsHired(id)) ||
                entry.Reports.IsDefault || entry.Disappeared.IsDefault || trip.UsedSupplies.IsDefault ||
                (trip.SearchTarget is int target && !departures.Contains(target)))
                return false;
            if (state.AuthoredQuarry is { } site && entry.Destination == site.Id)
            {
                if (entry.ExpectedReturnTick != site.ReturnTick(entry.DepartureTick) ||
                    !state.LinkedQuarries && !state.RumourHistory.Any(h => h.Tick < entry.DepartureTick &&
                        site.Rumours.Any(r => r.Id == h.Id && r.Grants.Contains(site.Mouth.Id)))) return false;
                bool hasDelved = site.RoadEncounters == null
                    ? state.Tick > (long)entry.DepartureTick + site.Approach.OutwardWatches
                    : trip.AwayGroups().SelectMany(group => group.Log)
                        .Concat(entry.Reports.SelectMany(report => report.Log)).Concat(trip.Journal?.Log ?? [])
                        .Any(obs => obs.Action == "ReachedEntrance" && obs.Location == site.Mouth.Id && state.Tick > obs.Tick)
                        || (!trip.Groups().Any() && !entry.Disappeared.IsEmpty && trip.AuthoredDelve != null);
                if (hasDelved != (trip.AuthoredDelve != null)) return false;
                if (trip.AuthoredDelve is { } record)
                {
                    if (!ValidQuarryDelve(site, record, priorQuarry, state.Tick, trip)) return false;
                    priorQuarry = record.World;
                }
            }
            else if (trip.AuthoredDelve != null) return false;
            var graph = state.SiteFor(entry.Destination);
            if (graph != null)
            {
                bool castle = graph.Id == CastleForecast.SiteId;
                long delveTick = (long)entry.DepartureTick + graph.Approach.OutwardWatches + 1;
                long expected = graph.ReturnTick(entry.DepartureTick);
                if (castle)
                {
                    var order = entry.Briefing?.EntryWatch;
                    if (order.HasValue && !Enum.IsDefined(order.Value)) return false;
                    var forecast = CastleForecast.For(entry.DepartureTick, order);
                    expected = forecast.ReturnTick;
                    // The departure estimate stays fixed. The actual road can cost extra watches.
                    var arrival = trip.Main?.Log.FirstOrDefault(o => o.Action == "ReachedEntrance") ??
                        entry.Reports.FirstOrDefault()?.Log.FirstOrDefault(o => o.Action == "ReachedEntrance");
                    if (arrival != null)
                    {
                        if (arrival.Tick < forecast.ArrivalTick || arrival.Tick > state.Tick) return false;
                        delveTick = CastleForecast.For(arrival.Tick - 2, order).EntryTick + 1;
                    }
                    else if (trip.Main?.Activity is Activity.OutboundRoad or Activity.Stranded && trip.DungeonDelve == null)
                        delveTick = long.MaxValue;
                    else if (trip.DungeonDelve is { } lost && lost.Tick >= forecast.EntryTick + 1 &&
                        (order == null || new TownClock(lost.Tick - 1).Watch == order)) delveTick = lost.Tick;
                }
                if (entry.ExpectedReturnTick != expected ||
                    !(castle && legacyCastle) && !graph.IsKnown(state, entry.DepartureTick) ||
                    (state.Tick >= delveTick) != (trip.DungeonDelve != null) ||
                    trip.DungeonDelve is { } delve && (delve.Tick != delveTick ||
                        !ValidDungeonDelve(graph, delve, entry, state.CampaignSeed) || delve.World.StagedGear.Any(s =>
                            state.Applicant(s.OwnerId) is not { } owner || s.Personal && !owner.Equipped.Any(i => i.Id == s.Id)) ||
                        delve.World.Decoys.Any(d => state.Applicant(d.OwnerId) == null))) return false;
                if (trip.DungeonDelve is { } visit)
                {
                    if (castle && visit.World.Flags.Contains("rf-released") &&
                        (entry.Briefing?.AuthorizeRelease != true || visit.Tick != state.Tick ||
                            visit.EndRoom != "rf-47" || !visit.World.Flags.Contains("rf-cap-off") ||
                            !trip.Decisions.Any(d => d.Context == "DungeonStage:rf-pin" &&
                                d.Selection.Action == "rf-draw-pin"))) return false;
                    if (!ValidPointcrawlHistory(graph, visit, latestWorlds.GetValueOrDefault(graph.Id), entry.DepartureTick)) return false;
                    latestWorlds[graph.Id] = visit.World;
                }
                if (trip.DungeonCaptivity is { } dungeonHeld &&
                    (graph.Supper == null || dungeonHeld.Task is not ("cup" or "encore" or "bout") ||
                        dungeonHeld.Room != graph.Supper.Hall || dungeonHeld.CaptureTick != delveTick ||
                        dungeonHeld.Deadline != delveTick + 8 || dungeonHeld.Deadline <= state.Tick ||
                        dungeonHeld.Group is not { Activity: Activity.Stranded } heldGroup ||
                        heldGroup.Members.IsDefaultOrEmpty || heldGroup.Members.Length != 1 ||
                        heldGroup.Log.IsDefaultOrEmpty || heldGroup.Log[^1] is not { Action: "Captured" } capture ||
                        capture.Location != dungeonHeld.Room || capture.Tick != dungeonHeld.CaptureTick ||
                        capture.Actor != heldGroup.Members[0]?.Id || capture.Subject != dungeonHeld.Task)) return false;
                if (!trip.DungeonRemains.IsDefault && trip.DungeonRemains.Any(r => r == null ||
                    r.Kind is not ("relief" or "skeleton") || !entry.Roster.Contains(r.PersonId) ||
                    r.VisibleGear.IsDefault || r.VisibleGear.Any(string.IsNullOrWhiteSpace) ||
                    !graph.Rooms.Any(room => room.Id == r.Room) ||
                    r.Id != "dungeon-remains-" + entry.DepartureTick.ToString(System.Globalization.CultureInfo.InvariantCulture) + "-" + r.PersonId ||
                    r.Journal && trip.Journal?.Log.LastOrDefault()?.Actor != r.PersonId)) return false;
            }
            else if (trip.DungeonDelve != null || trip.DungeonCaptivity != null || !trip.DungeonRemains.IsDefaultOrEmpty) return false;
            if (!entry.DispatchPacking.IsEmpty && (entry.DispatchPacking.Any(p => p == null || p.SupplyIds.IsDefault ||
                p.SupplyIds.Any(string.IsNullOrEmpty)) ||
                !entry.DispatchPacking.Select(p => p.MemberId).SequenceEqual(entry.Roster))) return false;
            if (entry.SupplyPurchases.IsDefault || entry.SupplyPurchases.Any(p => !PlaytestEconomy.ValidReceipt(state, entry.DepartureTick, p)) ||
                entry.SupplyPurchases.Select(p => p.SupplyId).Distinct().Count() != entry.SupplyPurchases.Length ||
                entry.SupplyPurchases.Any(p => !entry.PackedSupplies.Any(q => q.SupplyId == p.SupplyId && q.Quantity >= p.Quantity))) return false;
            departures.Add(entry.DepartureTick);
            bool graphTrip = graph != null;
            if (trip.MissingJournals.IsDefault || trip.MissingJournals.Any(id => !journals.Contains(id) || !recoveredItems.Add(id)) ||
                (!graphTrip && !trip.MissingJournals.IsEmpty && trip.AwayGroups().Any())) return false;
            if (trip.Journal is { } journal &&
                (journal.Log.IsDefaultOrEmpty || journal.Log.Any(o => !ValidObservation(o, entry) || o.Tick < entry.DepartureTick || o.Tick > state.Tick) ||
                 journal.Log[^1] is not { Action: "Died" or "Captured", Actor: { } bearer, Location.Length: > 0 } ||
                 (journal.IsCapture && (graphTrip
                     ? trip.DungeonRemains.IsDefaultOrEmpty || !trip.DungeonRemains.Any(r =>
                         r.PersonId == bearer && r.Journal && r.Room == journal.Log[^1].Location)
                     : state.QuarrySurrender == null || journal.Log[^1].Location != QuarrySurrender.Site)) ||
                 !entry.Roster.Contains(bearer) ||
                 (!graphTrip || !journal.IsCapture) && (entry.Reports.Length != 0 || trip.AwayGroups().Any(g => !g.Members.IsEmpty))))
                return false;
            if (trip.Captivity is { } captive &&
                (state.QuarrySurrender == null || trip.Groups().Any() || trip.Journal != null ||
                 !entry.Reports.IsEmpty || captive.Group is not { Activity: Activity.Stranded } held ||
                 held.Log.IsDefaultOrEmpty || held.Log[^1] is not { Action: "Captured", Location: QuarrySurrender.Site } last ||
                 last.Tick < entry.DepartureTick || last.Tick > state.Tick || captive.Deadline <= state.Tick ||
                 captive.Deadline != (long)last.Tick + QuarrySurrender.RescueWatches || held.Members.IsDefault ||
                 !held.Members.Select(m => m?.Id).SequenceEqual(entry.Roster))) return false;
            if (trip.SwordChoice is { } choice)
            {
                if (choice.Weights is not { BaseWeight: > 0, Caution: >= 0 } weights ||
                    !entry.Roster.Contains(choice.Actor) || !Enum.IsDefined(choice.Readied)) return false;
                long total = 2L * weights.BaseWeight + Math.Abs((long)weights.WeaponAdvantage) + weights.Caution;
                if (total > int.MaxValue || choice.Roll < 1 || choice.Roll > total) return false;
            }
            lastDeparture = entry.DepartureTick;
            marketStock = state.Market?.PackableStock(lastDeparture - 1).ToDictionary(item => item.Id, StringComparer.Ordinal);
            if (trip.Prayers.IsDefault || trip.Prayers.Any(p => p == null || !entry.Roster.Contains(p.Person) ||
                p.Tick < lastDeparture || p.Tick > state.Tick || p.Points is < 0 or > 12 ||
                !p.Granted && p.Points != 0 || p.Locked && state.Applicant(p.Person)?.Class != "Cleric") ||
                trip.Prayers.DistinctBy(p => p.Person).Count() != trip.Prayers.Length) return false;
            if (trip.Decisions.IsDefault || trip.Decisions.Any(d => d == null || d.Tick < lastDeparture ||
                d.Tick > state.Tick || string.IsNullOrWhiteSpace(d.Context) || (d.Actor != null && !entry.Roster.Contains(d.Actor)) ||
                (d.Context == "LightReturn" ? d.Light == null || !d.Light.IsValidReplay() || d.ExplorationTurn is null or < 0
                    : d.Light != null || d.ExplorationTurn != null &&
                        (graph == null || !d.Context.StartsWith("Dungeon", StringComparison.Ordinal) || d.ExplorationTurn < 0)) ||
                (d.DungeonLight is { } forecast && (graph == null || d.Context is not ("DungeonRoute" or "DungeonPassageLight") ||
                    d.ExplorationTurn == null || !graph.Rooms.Any(r => r.Id == forecast.Room) ||
                    (d.Context == "DungeonPassageLight" ? !graph.Edges.Any(e => e.Id == forecast.Passage &&
                        (e.From == forecast.Room || !e.OneWay && e.To == forecast.Room) && forecast.PassageFeet > 0 && forecast.PassageFeet < e.Feet) :
                        forecast.Passage != null || forecast.PassageFeet != null) ||
                    forecast.Available < 0 || !ValidBudget(forecast.ReturnNow) || !ValidBudget(forecast.ReturnLoaded) ||
                    !ValidBudget(forecast.ReturnCasualty) || forecast.Band is < 0 or > 3 || forecast.Advance.IsDefaultOrEmpty ||
                    forecast.Advance.Any(p => p == null || string.IsNullOrWhiteSpace(p.Choice) || !ValidBudget(p.Current) ||
                        !ValidBudget(p.Loaded) || !ValidBudget(p.Casualty)))) ||
                d.Selection == null || !d.Selection.IsValidReplay() ||
                (d.Retreat != null && (d.Context != "WolfRetreat" || !d.Retreat.Matches(d.Selection, entry.Roster, state.Conversations, entry.DepartureTick))) ||
                (d.Context == "SmallSiteDoor" ? entry.Destination != SmallSite.Id || !ValidDoor(d) : d.Door != null))) return false;
            if (trip.Pursuit.IsDefault || (!trip.Pursuit.IsEmpty && state.QuarryWithdrawal == null) ||
                trip.Pursuit.Any(p => p == null || p.Tick < entry.DepartureTick || p.Tick > state.Tick ||
                    p.Round < 1 || !entry.Roster.Contains(p.GroupLeader) || p.Pace is not (30 or 60 or 90 or 120) ||
                    p.PursuerPace != 90 || p.Roll is < 1 or > 20 || p.PursuerRoll is < 1 or > 20 || p.LeadBefore is < 0 or > 29))
                return false;
            if (trip.Main != null) active.Add(trip);
            foreach (string item in trip.UsedSupplies)
                if (!AvailableItem(item)) return false;
            foreach (var group in trip.AwayGroups())
            {
                if (!Enum.IsDefined(group.Activity) || group.Members.IsDefault ||
                    (group.Members.IsEmpty && group.Activity != Activity.Stranded) || group.Log.IsDefault ||
                    group.Victories.IsDefault || group.Victories.Any(v => v == null || string.IsNullOrEmpty(v.FightId) ||
                        v.ParticipantIds.IsDefaultOrEmpty || v.ParticipantIds.Any(id => !entry.Roster.Contains(id)) ||
                        v.EffectiveHitDice.IsDefaultOrEmpty || v.EffectiveHitDice.Any(hd => hd < 0)) ||
                    group.Log.Any(o => !ValidObservation(o, entry)) ||
                    (group.Activity != Activity.Stranded && group.WatchesLeft <= 0 && group.RoadDelay == null) ||
                    (group.Activity is Activity.OutboundRoad or Activity.HomewardRoad &&
                        state.AuthoredQuarry is { RoadEncounters: { } roadPack } roadSite && roadSite.Id == entry.Destination &&
                        group.WatchesLeft > roadPack.MvpOutboundWatches[roadSite.Id].Length) ||
                    (group.RoadDelay is { } delay &&
                        (group.Activity is not (Activity.OutboundRoad or Activity.HomewardRoad) || group.WatchesLeft < 0 ||
                            delay.LeadId != null && !group.Members.Any(member => member?.Id == delay.LeadId) ||
                            state.AuthoredQuarry?.Id != entry.Destination && entry.Destination != CastleForecast.SiteId ||
                            state.AuthoredQuarry?.RoadEncounters?.ValidDelay(delay) != true)) || !ValidMarketGear(group, marketStock))
                    return false;
                foreach (var member in group.Members)
                    if (!ValidMember(member) || !entry.Roster.Contains(member.Id) || !ids.Add(member.Id) ||
                        member.Supplies.Any(s => !AvailableItem(s))) return false;
            }
            foreach (var report in entry.Reports)
            {
                if (report == null || report.JournalDelivery != null || report.Log.IsDefault ||
                    report.Log.Any(o => !ValidObservation(o, entry)) || report.Missing.IsDefault ||
                    report.ReturnTick < entry.DepartureTick || report.ReturnTick > state.Tick || report.Returned.IsDefaultOrEmpty ||
                    report.Returned.Any(m => !ValidMember(m) || !entry.Roster.Contains(m.Id)) ||
                    report.Settlement is not { } settlement || settlement.Awards.IsDefault || settlement.CommonProperty.IsDefault ||
                    settlement.CreditedFights.IsDefault || settlement.TavernSilver < 0 ||
                    settlement.CommonProperty.Any(item => !ValidLoot(item) || item.Divisible) ||
                    settlement.Awards.Any(a => a == null || a.Shares < 0 || a.Silver < 0 || a.CombatXp < 0 ||
                        a.TreasureXp < 0 || a.ExperienceAfter < 0 || !report.Returned.Any(m => m.Id == a.Id) || !ValidSkillIncreases(a))) return false;
                if (graph != null && report.Returned.SelectMany(m => m.Loot).Any(item =>
                    graph.Pickups.Any(p => p.Id == item.Id && p.Kind != "equipment") &&
                    trip.DungeonDelve?.World.Objects.First(o => o.Id == item.Id).Claim != entry.DepartureTick))
                    return false;
                foreach (var sword in settlement.CommonProperty.Where(i => i.Kind == LootKind.MagicSword))
                    if (sword.Id == HolyWaterRitual.FinishedVial.Id || !report.Returned.SelectMany(m => m.Loot).Contains(sword) ||
                        TownFixtures.Supplies.Any(i => i.Id == sword.Id) || !issuedSwords.TryAdd(sword.Id, report.ReturnTick)) return false;
                foreach (var prop in settlement.CommonProperty.Where(i => i.Kind == LootKind.Equipment &&
                    (graph?.Pickups.Any(p => p.Id == i.Id && p.Kind == "equipment") == true || state.RecoveredPersonalGear(i.Id) != null)))
                    if (prop.SilverValue != 0 || !report.Returned.SelectMany(m => m.Loot).Contains(prop) ||
                        !issuedProps.TryAdd(prop.Id, report.ReturnTick)) return false;
            }
            if (!ValidJourney(state, trip, beneathFlags, beneathClaims)) return false;
            if (trip.Journal != null) journals.Add(LostJournal.ItemId(entry.DepartureTick));
        }
        if (state.Dungeon != null)
        {
            foreach (var seen in state.Expeditions.SelectMany(e => e.AwayGroups().SelectMany(g => g.Log)
                .Concat(e.Entry.Reports.SelectMany(r => r.Log))).Where(o => o.Action == "DungeonDeathIdentified"))
            {
                var original = state.Expeditions.FirstOrDefault(e => e.Entry.DepartureTick == seen.Value);
                if (original == null || original.DungeonRemains.IsDefaultOrEmpty ||
                    !original.DungeonRemains.Any(r => r.PersonId == seen.Subject && r.Room == seen.Location && r.Kind == "relief"))
                    return false;
            }
        }
        // Legacy market-only flasks are accounted for on their own receipts.
        long purchasedOil = state.Expeditions.SelectMany(e => e.Entry.SupplyPurchases)
            .Where(p => p.SupplyId == "lamp-oil").Sum(p => (long)p.Quantity);
        purchasedOil += state.Market?.Receipts.Where(r => r.ItemId == "lamp-oil")
            .SelectMany(r => r.InstanceIds).Count(id => !SterzingMarketState.IsMarketInstance(id)) ?? 0;
        return state.PurchasedSupplies.Count(id => PlaytestEconomy.SupplyKind(id) == "lamp-oil") == purchasedOil &&
            (active.Count <= 1 || (active.Count == 2 && active[1].SearchTarget == active[0].Entry.DepartureTick)) &&
            state.Expeditions.All(e => e.Entry.Briefing is not { } briefing || (e.SearchTarget == null &&
                e.Entry.Order == ExpeditionOrder.Explore &&
                BriefingOptions.For(state, e.Entry.Destination, e.Entry.DepartureTick).Supports(briefing)));

        static bool ValidDoor(ExpeditionDecision decision)
        {
            if (decision.Door is not { Turn: 1 or 2 } door || door.NoiseRoll is < 1 or > 6 ||
                door.EncounterTriggered != (door.NoiseRoll == 1)) return false;
            return decision.Selection.Action switch
            {
                "Hinges" => door is { Bash: { ChanceInSix: >= 3 and <= 5, Roll: >= 1 and <= 6 } bash, NoiseRoll: not null } &&
                    (door.Outcome == bash.AgainstOccupants(false) || door.Outcome == bash.AgainstOccupants(true)),
                "Lubricate" => door is { Bash: null, NoiseRoll: not null, Outcome: BashOutcome.Opened },
                "Leave" => door is { Bash: null, NoiseRoll: null, Outcome: null },
                _ => false
            };
        }

        static bool ValidBudget(int turns) => turns is >= 0 and <= 1000;

        static bool ValidMarketGear(TravelGroup group, Dictionary<string, Item>? marketStock)
        {
            var instances = group.Members.SelectMany(member => member?.Supplies ?? [])
                .Where(id => id != null && SterzingMarketState.IsMarketInstance(id));
            if (group.MarketGear.IsDefaultOrEmpty) return !instances.Any();
            return marketStock != null && group.MarketGear.All(item => item is { Id: not null } &&
                    marketStock.TryGetValue(item.Id, out var bought) && bought == item) &&
                group.MarketGear.Select(item => item.Id).Distinct(StringComparer.Ordinal).Count() == group.MarketGear.Length &&
                instances.All(id => group.MarketGear.Any(item => item.Id == id));
        }

        bool AvailableItem(string id) => id != null && (TownFixtures.Supplies.Any(i => i.Id == id) ||
            state.PurchasedSupplies.Contains(id) ||
            marketStock?.ContainsKey(id) == true ||
            (id == HolyWaterRitual.FinishedVial.Id && state.HolyWater?.VialBlessedTick < lastDeparture) ||
            (issuedProps.TryGetValue(id, out int propReturned) && propReturned < lastDeparture) ||
            (issuedSwords.TryGetValue(id, out int returned) && returned < lastDeparture)) && supplies.Add(id);
        bool ValidSkillIncreases(ParticipantAward award)
        {
            if (award.SkillIncreases == null) return false;
            var person = state.Applicant(award.Id);
            if (person == null) return false;
            if (Retainers.IsMercenary(person))
                return award.LevelAfter == 0 && award.Shares == 0.2m && award.SkillIncreases.IsEmpty;
            if (person.Class != "Specialist") return award.SkillIncreases.IsEmpty;
            return award.LevelAfter is >= 1 and <= 6 &&
                award.SkillIncreases.All(p => Enum.IsDefined(p.Key) && p.Value > 0) &&
                award.SkillIncreases.Values.Sum(value => (long)value) == 4 + 2 * (award.LevelAfter - 1);
        }

        bool ValidLoot(RecoveredLoot item) => item != null && !string.IsNullOrEmpty(item.Id) &&
            item.SilverValue >= 0 && Enum.IsDefined(item.Kind) &&
            (item.Kind != LootKind.Journal || (item.SilverValue == 0 && !item.QualifiesForXp && journals.Contains(item.Id)));
        bool ValidMember(Traveller member) => member?.Health is { } h && state.Applicant(member.Id) is { } person &&
            (Retainers.IsMercenary(person) ? h.MaxStamina == 0 && h.MaxWounds == 7 : h.MaxStamina > 0 && h.MaxWounds > 0) &&
            h.ToughnessLost >= 0 && h.ToughnessLost <= state.Tick / 4 && h.Stamina >= 0 && h.Stamina <= h.MaxStamina && h.Wounds <= h.MaxWounds && (!h.Retired || person.AuthoredPersona && !h.Mobile) && !member.Supplies.IsDefault &&
            (member.PersonalKit.IsDefault || member.PersonalKit.Distinct().Count() == member.PersonalKit.Length &&
                member.PersonalKit.All(id => person.Equipped.Any(i => i.Id == id))) &&
            (!member.ShieldReadied || member.Supplies.Any(id => id != null && PlaytestEconomy.SupplyKind(id) == TownFixtures.Shield.Id)) &&
            !member.Loot.IsDefault && member.Loot.All(item => ValidLoot(item) && recoveredItems.Add(item.Id)) &&
            (member.ReadiedSwordId == null ||
                (member.Supplies.Contains(member.ReadiedSwordId) && issuedSwords.ContainsKey(member.ReadiedSwordId)) ||
                member.Loot.Any(i => i.Id == member.ReadiedSwordId && i.Kind == LootKind.MagicSword && i.UsedDuringRecovery));
    }

    private static bool ValidQuarryDelve(AuthoredQuarry site, QuarryDelveRecord record, QuarryWorld? prior, int tick, Expedition trip)
    {
        bool WitnessedSleep() => !trip.Decisions.IsDefault && trip.Decisions.Any(d =>
            d is { Context: "ExpeditionSpell", Selection.Action: SpellPreparation.Sleep, Actor: { } actor } &&
            trip.AwayGroups().SelectMany(g => g.Log).Concat(trip.Entry.Reports.SelectMany(r => r.Log))
                .Concat(trip.Journal?.Log ?? []).Any(o => o is { Action: "BayDogAsleep", Value: >= 1 and <= 4 } &&
                    o.Actor == actor && o.Tick == d.Tick && o.Subject == site.Dog.Id && o.Location == site.Bay.Id));

        if (record.World is not { } world || world.ClaimedPickups.IsDefault ||
            world.ClaimedPickups.Any(id => id != site.Pay.Id && id != site.Stash.Id) ||
            world.ClaimedPickups.Distinct().Count() != world.ClaimedPickups.Length ||
            (world.ClaimedPickups.Contains(site.Stash.Id) && !world.StashExposed) ||
            // The bay may still be guarded after a successful diversion. Only
            // the first claim needs proof. Subsequent trips inherit its custody.
            (world.ClaimedPickups.Contains(site.Pay.Id) && !world.BayCleared &&
                prior?.ClaimedPickups.Contains(site.Pay.Id) != true &&
                !WitnessedSleep() &&
                (trip.Decisions.IsDefault || !trip.Decisions.Any(d => d is
                    { Context: "AuthoredQuarryDogOpening", Selection.Action: "OfferFood" }) ||
                 !trip.UsedSupplies.Any(id => id != null && PlaytestEconomy.SupplyKind(id) is
                    "lard" or "rations" or "rations-iron-day") ||
                 !trip.AwayGroups().SelectMany(g => g.Log).Concat(trip.Entry.Reports.SelectMany(r => r.Log))
                    .Concat(trip.Journal?.Log ?? []).Any(o => o is { Action: "BayDogDistracted" } &&
                        o.Subject == site.Dog.Id && o.Location == site.Bay.Id))) ||
            world.DogStamina < 0 || world.DogStamina > site.Dog.Stamina ||
            world.DogWounds < 0 || world.DogWounds > site.Dog.Wounds ||
            (!world.BayCleared && world.DogWounds == 0) || world.DogLastFightTick is <= 0 || world.DogLastFightTick > tick ||
            (prior != null && ((prior.BayCleared && !world.BayCleared) || (prior.StashExposed && !world.StashExposed) ||
                !world.ClaimedPickups.Take(prior.ClaimedPickups.Length).SequenceEqual(prior.ClaimedPickups))))
            return false;
        return record.Turns >= 0 && record.RemainingLight is >= 0 and <= 24 &&
            (long)record.EncounterChecks - record.Turns is 0 or 1 && !record.MappedPassages.IsDefault &&
            record.MappedPassages.Distinct().Count() == record.MappedPassages.Length &&
            record.MappedPassages.All(id => site.Passages.Any(p => p.Id == id));
    }

    internal static void Write(string path, TownState state, bool creditConfirmed = false, bool replaceExisting = true)
    {
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                var contentVersion = state.Reifenstein != null ? CastleContent : state.Beneath != null ? BeneathContent : state.Wiesen != null ? WiesenContent : state.LinkedQuarries ? CampaignContent : state.Dungeon != null ? PointcrawlContent : state.AuthoredQuarry switch
                {
                    null => Content,
                    { WanderingTable: not null } => WanderingContent,
                    _ => AuthoredContent
                };
                bool december = state.GeneratedRecruitmentEnabled || state.Market != null ||
                    state.AuthoredQuarry?.RoadEncounters != null || state.AuthoredQuarry?.WanderingTable != null;
                // Keep the older rules tag only for a trip that predates discovery by rumour.
                var (version, rules) = state.Reifenstein is { } castle
                    ? state.Expeditions.Any(e => e.Entry.Destination == castle.Id && !castle.IsKnown(state, e.Entry.DepartureTick))
                        ? (31, CastleContent) : (32, CastleRumourRules)
                    : state.Beneath != null ? (30, BeneathContent) : state.Wiesen != null ? (29, WiesenContent) : state.LinkedQuarries ? (28, CampaignContent) : state.Dungeon != null ? (27, PointcrawlContent) :
                    state.HiringNames != null ? (HiringNamesVersion, HiringNamesRules) :
                    december ? (DecemberVersion, DecemberRules) : (24, "rathaus-visits-1");
                var save = new Save(version, rules, contentVersion, state) { CreditConfirmedThisWatch = creditConfirmed };
                JsonSerializer.Serialize(stream, save, Options);
                stream.Flush(flushToDisk: true);
            }
            if (replaceExisting && File.Exists(path)) File.Replace(temporary, path, path + ".bak");
            else File.Move(temporary, path);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
