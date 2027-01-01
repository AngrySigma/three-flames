using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json.Serialization;
using Tavern.Core.Simulation;
using Tavern.Core.Town;

namespace Tavern.Core.Expeditions;

public sealed record DungeonObject(string Id, string? Room, bool Exposed, int? Claim)
{
    public bool Bound { get; init; }
}
public sealed record DungeonStagedGear(string OwnerId, string Id, string Room, bool Personal);
public sealed record DungeonTransfer(string ItemId, string From, string To, int Turn, string? Receiver, int? DeviceRoll,
    int? DeviceTarget, int? Damage);
public sealed record DungeonDecoy(string Id, string OwnerId, string Passage, string Room, int DepartureTick, bool Crossed);
public sealed record DungeonOpponentState(string Id, int Remaining, bool Displaced);
public sealed record DungeonWorld(ImmutableArray<string> Flags, ImmutableArray<DungeonObject> Objects,
    ImmutableArray<string> SpentWandering)
{
    public ImmutableArray<string> ClearedSkeletons { get; init; } = [];
    public ImmutableArray<string> BrokenReliefs { get; init; } = [];
    public ImmutableArray<DungeonStagedGear> StagedGear { get; init; } = [];
    public ImmutableArray<DungeonDecoy> Decoys { get; init; } = [];
    public ImmutableArray<DungeonOpponentState> Opponents { get; init; } = [];
    public ImmutableArray<DungeonFurnishing> Furnishings { get; init; } = [];

    // A castle visit occupies one watch. Apply the intervening change of watch
    // to the physical world independently of whether a witness came back.
    public DungeonWorld NextVisit(DungeonSite site)
    {
        if (site.Id != CastleForecast.SiteId) return this;
        var next = Flags;
        if (site.Flags.Contains("rf-joint-complete") && Flags.Contains("rf-joint-arranged") &&
            !Flags.Contains("rf-diverted") && !Flags.Contains("rf-joint-complete"))
            next = next.Add("rf-joint-complete");
        // Only this intact fed opponent rises. The lantern watchman is mortal,
        // and a scattered brother needs physical recovery. Gear stays where it fell.
        return this with { Flags = next,
            Opponents = Flags.Contains("rf-handover") ? Opponents :
                Opponents.RemoveAll(o => o is { Id: "rf-guard", Remaining: 0 }) };
    }
}
public sealed record DungeonTurn(int Number, string Action, string Location, int LightRemaining,
    string? LightSource, int Pace, bool EncounterCheck)
{
    public int? PassageFeet { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<string> CrossingOrder { get; init; }
}
public sealed record DungeonDelveRecord(int Tick, DungeonWorld World, ImmutableArray<DungeonTurn> Turns, string EndRoom)
{
    public int NoiseChecks { get; init; }
    public ImmutableArray<DungeonNoiseCheck> NoiseTrace { get; init; } = [];
    public ImmutableArray<DungeonFight> Fights { get; init; } = [];
    public ImmutableArray<DungeonEmbrace> Embraces { get; init; } = [];
    public ImmutableArray<DungeonBranchDelve> Branches { get; init; } = [];
    public ImmutableArray<DungeonTransfer> Transfers { get; init; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? StrandedPassage { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? StrandedPassageFeet { get; init; }
}

internal sealed partial class DungeonDelve
{
    private readonly DungeonSite site;
    private readonly TownState town;
    private readonly int tick;
    private readonly TryRecoverItem tryRecover;
    private readonly ReleaseDungeonCaptive releaseCaptive;
    private readonly Dictionary<string, DungeonObject> objects;
    private readonly HashSet<string> flags;
    private readonly HashSet<string> priorCues;
    private readonly List<DungeonStagedGear> stagedGear;
    private readonly List<DungeonDecoy> decoys;
    private readonly Dictionary<string, DungeonOpponentState> opponents;
    private readonly HashSet<string> delveWandering = new(StringComparer.Ordinal);
    private readonly HashSet<string> localClaims = new(StringComparer.Ordinal);
    private HashSet<string> blocked = new(StringComparer.Ordinal);
    private HashSet<string> mapped;
    private HashSet<string> traversed = new(StringComparer.Ordinal);
    private readonly HashSet<string> traversedDirections = new(StringComparer.Ordinal);
    private HashSet<string> witnessed = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> attempts = new(StringComparer.Ordinal);
    private HashSet<string> reportedRooms = new(StringComparer.Ordinal);
    private readonly ImmutableArray<DungeonTurn>.Builder turns = ImmutableArray.CreateBuilder<DungeonTurn>();
    private readonly ImmutableArray<DungeonTransfer>.Builder transfers = ImmutableArray.CreateBuilder<DungeonTransfer>();
    private Expedition trip;
    private TravelGroup group;
    private Dice dice;
    private Dice contactDice;
    private Dice openingDice;
    private string room;
    private int remainingLight;
    private int light
    {
        get => ExpeditionLight.Retained(group, lightSource) ? remainingLight : 0;
        set => remainingLight = value;
    }
    private int activeTurns;
    private string? lightSource;
    private bool goingHome;
    private bool homeWasSelected;
    private readonly HashSet<string> consideredHomeStops = new(StringComparer.Ordinal);
    private int priorLightBand;
    private int highestHaulWeight;
    private int priorWoundsMissing;
    private int priorExhausted;
    private string? walking;
    private DungeonEdge? approaching;
    private DungeonEdge? arrivalEdge;
    private int walkingFeet;
    private string? walkingProfile;
    private bool walkingInterrupted;
    private string? strandedPassage;
    private int? strandedPassageFeet;

    private DungeonDelve(DungeonSite site, TravelGroup group, TownState town, int tick, TryRecoverItem tryRecover,
        ReleaseDungeonCaptive releaseCaptive, Expedition trip, Dice dice)
    {
        this.site = site;
        this.group = group;
        this.town = town;
        this.tick = tick;
        this.tryRecover = tryRecover;
        this.releaseCaptive = releaseCaptive;
        this.trip = trip;
        this.dice = dice;
        contactDice = DungeonContact.Stream(dice);
        openingDice = CombatOpening.Stream(town.CampaignSeed, trip.Entry.DepartureTick);
        room = site.Approach.To;
        var previousWorld = town.Expeditions.Where(e => e.Entry.Destination == site.Id)
            .Select(e => e.DungeonDelve).OfType<DungeonDelveRecord>().OrderBy(e => e.Tick).LastOrDefault()?.World.NextVisit(site);
        objects = (previousWorld?.Objects ?? site.Pickups.Select(p => new DungeonObject(p.Id, p.Room, !p.Hidden, null) { Bound = p.InitiallyBound })
            .ToImmutableArray()).ToDictionary(p => p.Id, StringComparer.Ordinal);
        foreach (string id in group.Members.SelectMany(m => m.Supplies).Where(id => objects.ContainsKey(id) && town.DungeonProp(id) != null))
            objects[id] = objects[id] with { Claim = trip.Entry.DepartureTick, Room = null, Bound = false, Exposed = false };
        flags = new(previousWorld?.Flags ?? [], StringComparer.Ordinal);
        if (site.Id == CastleForecast.SiteId && trip.Entry.Briefing?.AuthorizeRelease == true &&
            BriefingOptions.For(town, site.Id, trip.Entry.DepartureTick).Supports(trip.Entry.Briefing))
            flags.Add("rf-authorized");
        stagedGear = [.. previousWorld?.StagedGear ?? []];
        decoys = [.. previousWorld?.Decoys ?? []];
        furnishings = [.. previousWorld?.Furnishings ?? []];
        opponents = (previousWorld?.Opponents ?? []).ToDictionary(o => o.Id, StringComparer.Ordinal);
        clearedSkeletons = new(previousWorld?.ClearedSkeletons ?? [], StringComparer.Ordinal);
        brokenReliefs = new(previousWorld?.BrokenReliefs ?? [], StringComparer.Ordinal);
        var published = town.Expeditions.Where(e => e.Entry.Destination == site.Id).Select(town.ReportedEntry)
            .SelectMany(e => e.Reports).SelectMany(r => r.Log);
        priorCues = published.Where(o => o.Action == "DungeonCue").Select(o => o.Subject!)
            .ToHashSet(StringComparer.Ordinal);
        mapped = published.Where(o => o.Action == "DungeonPassageMapped").Select(o => o.Subject!)
            .ToHashSet(StringComparer.Ordinal);
    }

    internal static TravelGroup? Resolve(DungeonSite site, TravelGroup group, TownState town, int tick,
        TryRecoverItem tryRecover, ReleaseDungeonCaptive releaseCaptive, ref Expedition trip, ref Dice dice)
    {
        var delve = new DungeonDelve(site, group, town, tick, tryRecover, releaseCaptive, trip, dice);
        var returned = delve.Run();
        trip = delve.trip;
        dice = delve.dice;
        return returned;
    }

    private ExpeditionBriefing? Briefing => trip.Entry.Briefing;
    private TravelGroup MovingGroup => released is { } guest
        ? group with { Members = group.Members.Add(guest.Captivity.Group.Members[0]) } : group;
    private int Pace => PaceOf(MovingGroup);
    private int PaceOf(TravelGroup travellers) =>
        QuarryDelve.CarryPace(WithoutDiscCargo(travellers), town, out _, includeCoinPurses: true, carryDungeonLoot: true);
    private int LightRemaining => light + SpellPreparation.ReserveLight(town, group, tick, trip, includeGlow: true) +
        LightReserve.Turns(group.Members.SelectMany(m => m.Supplies));

    private TravelGroup? Run()
    {
        EnsureLight();
        group = group.Observe(tick, "Entered", room);
        Arrive();
        while (Pace > 0 && strandedPassage == null && turns.Count < 150 && !flags.Contains("rf-released"))
        {
            if (site.FurnishingSlots.Contains(room))
            {
                EnsureLight();
                SeeFurnishing();
            }
            if (!group.Members.Any(m => m.Health.Mobile)) goingHome = true;
            if (goingHome)
            {
                if (room == site.Approach.To) break;
                if (FindRoute(site.Approach.To) is { } home)
                {
                    if (TryHomeDetour()) continue;
                    if (!TryMoveHome(home)) break;
                }
                else if (!LeaveBlockedFreight() && !Reconnect()) break;
                continue;
            }

            EnsureLight();
            var choices = Choices(out var fork);
            if (choices.IsEmpty) break;
            string selected = Decide("DungeonRoute", choices);
            if (selected == "home")
            {
                if (fork != null)
                    Observe("DungeonReport", "branch-home", "At the end of the passage we decided to head home.");
                goingHome = true;
                homeWasSelected = true;
                consideredHomeStops.Add(room);
            }
            else if (fork != null) RetraceTo(fork);
            else if (selected.StartsWith("journal:", StringComparison.Ordinal)) RecoverEvidenceJournal(selected[8..]);
            else if (selected.StartsWith("identify:", StringComparison.Ordinal)) IdentifyRelief(selected[9..]);
            else if (selected.StartsWith("take:", StringComparison.Ordinal)) Take(selected[5..], spendTurn: true);
            else if (selected.StartsWith("action:", StringComparison.Ordinal))
                Trigger(site.Triggers.First(t => t.Id == selected[7..]));
            else if (selected.StartsWith("furnishing:", StringComparison.Ordinal)) PerformFurnishing(selected);
            else Move(site.Edges.First(e => e.Id == selected));
        }

        if (strandedPassage == null && room != site.Approach.To && Pace > 0 && !flags.Contains("rf-released"))
        {
            goingHome = true;
            while (strandedPassage == null && turns.Count < 240 && room != site.Approach.To && Pace > 0 &&
                FindRoute(site.Approach.To) is { } home && TryMoveHome(home)) { }
        }
        LandDiscs(exiting: true);
        bool reachedSurface = strandedPassage == null && room == site.Approach.To && Pace > 0;
        bool restAtEntrance = reachedSurface && MovingGroup.Members.Any(m => !m.Health.Mobile && m.Health.Wounds is -1 or -2) &&
            Decide("DungeonEntranceRest", [new("home", 4, []), new("rest", 1, [])]) == "rest";
        DeliverCaptive(reachedSurface, restAtEntrance);
        EvacuateObserver();
        var world = new DungeonWorld(site.Flags.Where(flags.Contains).ToImmutableArray(),
            site.Pickups.Select(p => objects[p.Id]).ToImmutableArray(),
            site.Wandering.SelectMany(w => w.Results).Where(w => delveWandering.Contains(w.Id))
                .Select(w => w.Id).ToImmutableArray())
            {
                ClearedSkeletons = clearedSkeletons.Order(StringComparer.Ordinal).ToImmutableArray(),
                BrokenReliefs = brokenReliefs.Order(StringComparer.Ordinal).ToImmutableArray(),
                StagedGear = stagedGear.ToImmutableArray(), Decoys = decoys.ToImmutableArray(), Furnishings = furnishings.ToImmutableArray(),
                Opponents = site.Opponents.Where(o => opponents.ContainsKey(o.Id)).Select(o => opponents[o.Id]).ToImmutableArray()
            };
        trip = trip with
        {
            DungeonDelve = new(tick, world, turns.ToImmutable(), room)
                {
                    NoiseChecks = noiseTrace.Count, NoiseTrace = noiseTrace.ToImmutable(),
                    Embraces = embraces.ToImmutable(), Fights = fights.ToImmutable(), Branches = branches.ToImmutable(),
                    Transfers = transfers.ToImmutable(),
                    StrandedPassage = strandedPassage, StrandedPassageFeet = strandedPassageFeet
                }
        };
        if (group.Members.IsEmpty && trip.DungeonCaptivity != null) return null;
        if (strandedPassage != null || room != site.Approach.To || Pace == 0)
            return group with { Activity = Activity.Stranded, SurfaceExit = strandedPassage ?? room };
        return group.Observe(tick, "ReturnedToEntrance", room, value: turns.Count) with
            { Activity = restAtEntrance ? Activity.EntranceRest : Activity.HomewardRoad,
                WatchesLeft = restAtEntrance ? 1 : site.Approach.HomewardWatches, SurfaceExit = room };
    }

    private ImmutableArray<WeightedAction> Choices(out DungeonRoom? fork)
    {
        var choices = ImmutableArray.CreateBuilder<WeightedAction>();
        bool gold = Briefing?.Goal == ExpeditionGoal.GetTheGold;
        bool maximum = Briefing?.Variation == GoalVariation.MaximumHaul;
        bool safe = trip.Entry.Order == ExpeditionOrder.BringEveryoneBack || Briefing?.Variation == GoalVariation.ReturnSafely;
        bool escaping = group.Members.Any(m => !m.Health.Mobile);
        bool conditionalReturn = Briefing?.ReturnWhenSeenId is { } stop &&
            site.Objectives.Any(o => o.Id == stop && witnessed.Contains(o.Cue));
        int woundsMissing = group.Members.Sum(m => Math.Max(0, m.Health.MaxWounds - m.Health.Wounds));
        int exhausted = group.Members.Count(m => m.Health.MaxStamina > 0 && m.Health.Stamina == 0);
        bool newWounds = woundsMissing > priorWoundsMissing;
        bool newExhaustion = exhausted > priorExhausted;
        priorWoundsMissing = woundsMissing;
        priorExhausted = exhausted;
        var objective = site.Objectives.FirstOrDefault(o => o.Id == Briefing?.TargetId);
        // A dedicated order follows mapped passages only. Leave unfamiliar stretches to exploration.
        string? goalRoom = flags.Contains("rf-authorized") && !attempts.ContainsKey("rf-act-stop")
            ? "rf-47" : objective?.Room;
        var target = goalRoom == null ? null : FindRoute(goalRoom);
        var rescueRoute = RescueRoute();
        var options = site.Triggers.Where(t => t.Location == room && t.Activation == "optional" && CanTrigger(t)).ToArray();
        var pickups = site.Pickups.Where(p => Available(p.Id, room))
            .Select(item => (item, carrier: PickupCarrier(item))).Where(p => p.carrier != null).ToArray();
        bool visibleTreasure = pickups.Length > 0 || LocalFurnishing is { } furnishing && ConsideringFurnishingFind(furnishing);

        bool openEnded = trip.SearchTarget == null && !maximum && !safe && Briefing?.Goal != ExpeditionGoal.RecoverKnownTarget;
        int haulWeight = openEnded ? NewHaulWeight() : 0;
        if (light > 0)
            foreach (var (item, carrier) in pickups)
                choices.Add(TakeChoice("take:" + item.Id, item, carrier!));
        foreach (var evidence in EvidenceChoices()) choices.Add(evidence);
        foreach (var option in options)
            choices.Add(new("action:" + option.Id, option.Weight, Preference(option.Purpose)));
        choices.AddRange(FurnishingChoices());
        int localChoices = choices.Count;
        foreach (var edge in site.Edges)
        {
            if (edge.FromRoom(room) == null || !CanApproach(edge) ||
                (!mapped.Contains(edge.Id) && !traversed.Contains(edge.Id) && !witnessed.Contains(edge.Cue.Id)) ||
                (traversedDirections.Contains(Direction(edge)) && edge != target && edge != rescueRoute))
                continue;
            if (traversed.Contains(edge.Id) && edge != target && edge != rescueRoute) continue;
            int weight = 3;
            if (edge == target) weight += 20;
            var preferences = edge == rescueRoute ? [new ActionContribution("SearchExpedition", 20)] :
                Preference(edge.From == room ? edge.Purpose : null);
            var choice = new WeightedAction(edge.Id, weight, preferences);
            if (visibleTreasure && gold) choice = Discourage(choice, "VisibleTreasure", (int)choice.AdjustedWeight - 1);
            choices.Add(choice);
        }
        bool hasPassage = choices.Count > localChoices;
        if (escaping)
            for (int i = 0; i < choices.Count; i++)
                choices[i] = Discourage(choices[i], "Casualty", (int)choices[i].AdjustedWeight - 1);
        // An exhausted branch is a fresh goal decision. Keep Home in the draw even
        // when there is no immediate reason to abandon exploration.
        fork = choices.Count == 0 && room != site.Approach.To && trip.SearchTarget == null &&
            (Briefing?.Goal == ExpeditionGoal.Explore || (gold && !safe && site.RouteWeights?.RetraceForGold == true)) ? NextFork() : null;
        if (fork != null) choices.Add(new("retrace:" + fork.Id, 3, []));
        int band = LightBand(choices, goalRoom, fork);
        bool crossedBand = band > priorLightBand;
        priorLightBand = band;
        if (lightForecast is { } forecast && band < 3)
        {
            for (int i = 0; i < choices.Count; i++)
            {
                var plan = forecast.Advance.First(p => p.Choice == choices[i].Id);
                int penalty = plan.Current > forecast.Available ? 4 : plan.Loaded > forecast.Available ? 2 :
                    plan.Casualty > forecast.Available ? 1 : 0;
                choices[i] = Discourage(choices[i], "OnwardLightMargin", penalty);
            }
        }
        if (choices.Count == 0 || room != site.Approach.To || haulWeight > 0)
        {
            var contributions = ImmutableArray.CreateBuilder<ActionContribution>();
            if (escaping) contributions.Add(new("Casualty", 24));
            if (newWounds) contributions.Add(new("Wounds", Math.Min(8, woundsMissing)));
            if (newExhaustion) contributions.Add(new("Exhaustion", 3 * exhausted));
            if (conditionalReturn) contributions.Add(new("ConditionalReturn", 24));
            // On an open-ended search, caution responds to a fresh danger. An
            // unchanged purse or another clear doorway is not a new warning.
            bool freshRisk = newWounds || newExhaustion || crossedBand || escaping || conditionalReturn;
            bool cautionApplies = site.RouteWeights != null
                ? !openEnded || freshRisk
                : !openEnded || Briefing?.Goal != ExpeditionGoal.Explore || woundsMissing != 0 ||
                    exhausted != 0 || band != 0 || escaping || conditionalReturn;
            if (safe || (Briefing?.Caution == ExpeditionCaution.Cautious && cautionApplies))
                contributions.Add(new("SafeReturn", 2));
            if (crossedBand && band is 1 or 2) contributions.Add(new("ProjectedLightMargin", 4 * band));
            // A fit party with a passage ahead needs a reason to turn back.
            // Keep the ordinary exit option if all that remains is local work.
            bool exploring = openEnded && hasPassage && contributions.Count == 0 &&
                woundsMissing == 0 && exhausted == 0 && band == 0;
            int baseWeight = choices.Count == 0 ? 1 : exploring ? 0 : 2;
            if (haulWeight > 0) contributions.Add(new("CarryingTreasure", haulWeight));
            if (baseWeight > 0 || contributions.Count > 0)
                choices.Add(new("home", baseWeight, contributions.ToImmutable()));
        }
        var route = PartyChoices(choices.ToImmutable(), "DungeonRoute");
        // Include all votes before pricing the final warning. Home retains its four-to-one floor.
        if (crossedBand && band == 3 && !route.IsEmpty && route[^1].Id == "home")
        {
            var home = route[^1];
            int warning = checked((int)Math.Max(20, 4 * route.SkipLast(1).Sum(c => c.AdjustedWeight) - home.AdjustedWeight));
            route = route.SetItem(route.Length - 1, home with
                { Contributions = home.Contributions.Add(new("LightForCurrentReturn", warning)) });
        }
        return route;
    }

    private int NewHaulWeight()
    {
        var loot = group.Members.SelectMany(m => m.Loot);
        decimal shares = group.Members.Sum(m => town.Negotiations[m.Id].Pay.Shares);
        if (Briefing?.Caution == ExpeditionCaution.Cautious && Briefing.Goal != ExpeditionGoal.Explore)
        {
            long silver = loot.Where(i => i.Divisible).Sum(i => (long)i.SilverValue);
            decimal cashShares = shares + ExpeditionSettlement.TavernShares(trip);
            if (cashShares <= 0) return 0;
            int threshold = site.RouteWeights?.CautiousSilverPerShare ?? 25;
            int cashWeight = (int)Math.Min(12m, silver / (threshold * cashShares));
            return site.RouteWeights == null ? cashWeight : NewHaulStep(cashWeight);
        }

        // As in settlement, mercenaries take fractional XP shares and the tavern takes none.
        // Compare with a whole level's cost, independent of XP banked before departure.
        long xp = loot.Sum(i => (long)i.TreasureXp);
        if (xp <= 0 || shares <= 0) return 0;
        decimal levelCost = 0, advancingShares = 0;
        foreach (var member in group.Members)
        {
            var person = town.Progress(member.Id).Person;
            var table = ClassTable.For(person.Class);
            if (table.NextThreshold(person.Level) is not int next) continue;
            decimal share = town.Negotiations[member.Id].Pay.Shares;
            advancingShares += share;
            levelCost += share * (next - (table.NextThreshold(person.Level - 1) ?? 0));
        }
        if (advancingShares == 0) return 0;
        int stepsPerLevel = Briefing?.Caution switch
        {
            ExpeditionCaution.Cautious => 6,
            ExpeditionCaution.Bold => 2,
            _ => 4
        };
        int weight = (int)Math.Min(12m, xp * advancingShares * stepsPerLevel / (shares * levelCost));
        return NewHaulStep(weight);
    }

    private int NewHaulStep(int weight)
    {
        // Rechecking the same haul at every junction compounds even small odds of leaving.
        if (weight <= highestHaulWeight) return 0;
        highestHaulWeight = weight;
        return weight;
    }

    private WeightedAction TakeChoice(string id, DungeonPickup item, Traveller carrier)
    {
        var bonuses = ImmutableArray.CreateBuilder<ActionContribution>();
        if (Briefing?.Goal == ExpeditionGoal.GetTheGold) bonuses.Add(new("GetTheGold", 5));
        if (site.RouteWeights != null && Briefing?.Variation is GoalVariation.CollectTreasure or GoalVariation.MaximumHaul && item.Silver > 0)
            bonuses.Add(new(Briefing.Variation.ToString(), 2));
        var instruction = Briefing?.IndividualInstructions.FirstOrDefault(i => i.SubjectId == item.Id);
        if (site.RouteWeights != null && instruction?.Choice == BriefingInstructionChoice.RecoverIfUseful) bonuses.Add(new("RecoverIfUseful", 6));

        var choice = new WeightedAction(id, 8, bonuses.ToImmutable());
        if (site.RouteWeights is { SlowerPacePenalty: > 0 } weights)
        {
            // Compare the actual best carrier to the current moving group, including any rescued traveller.
            var loaded = carrier with { Loot = carrier.Loot.Add(PickupLoot(item)) };
            var party = MovingGroup;
            int loadedPace = PaceOf(party with { Members = party.Members.Replace(carrier, loaded) });
            if (loadedPace < Pace && !discs.ContainsKey(carrier.Id) &&
                SpellPreparation.Caster(town, group, "Floating Disc", tick, trip) == carrier.Id &&
                Route(site.Approach.To, room, Pace, added: true).Turns <= 5) loadedPace = Pace;
            if (loadedPace < Pace)
                choice = Discourage(choice, "SlowerReturn", weights.SlowerPacePenalty * ((Pace - loadedPace) / 30));
        }
        if (Briefing?.Variation == GoalVariation.AvoidAddedLoads) choice = Discourage(choice, "AvoidAddedLoads", 5);
        if (instruction?.Choice == BriefingInstructionChoice.LeaveInPlace)
            choice = Discourage(choice, "LeaveInPlace", (int)choice.AdjustedWeight - 1);
        return choice;
    }

    private static WeightedAction Discourage(WeightedAction choice, string source, int penalty)
    {
        int applied = Math.Min(penalty, (int)choice.AdjustedWeight - 1);
        return applied > 0 ? choice with { Contributions = choice.Contributions.Add(new(source, -applied)) } : choice;
    }

    private bool TryHomeDetour()
    {
        // A planned return continues after any opportunistic stop. Authored
        // emergency evacuation and tactical withdrawal keep their own rules.
        if (!homeWasSelected || light == 0 || !consideredHomeStops.Add(room)) return false;
        var choices = ImmutableArray.CreateBuilder<WeightedAction>();
        foreach (var item in site.Pickups.Where(p => p.Kind is "coins" or "valuable" && Available(p.Id, room)))
        {
            if (PickupCarrier(item, mustReachHome: true) == null) continue;
            var choice = new WeightedAction("take:" + item.Id, 1, []);
            choices.Add(choice);
        }
        if (LocalFurnishing is { } furnishing && ConsideringFurnishingFind(furnishing) && FurnishingCarrier(furnishing, mustReachHome: true) != null)
            choices.Add(new(FurnishingTakeAction(furnishing), 1, []));
        var home = FindRoute(site.Approach.To);
        foreach (var edge in site.Edges.Where(e => e != home && !e.OneWay && e.FromRoom(room) != null && Passable(e, room) &&
            !traversedDirections.Contains(Direction(e)) && (mapped.Contains(e.Id) || witnessed.Contains(e.Cue.Id))))
        {
            int feet = mapped.Contains(edge.Id) || traversed.Contains(edge.Id) ? edge.Feet : edge.EstimatedFeet ?? Pace;
            int speed = MovementSpeed(edge, Pace, false);
            if (feet > speed || !Passable(edge, edge.FromRoom(room)!)) continue;
            if (!CanAffordHomeDetour()) continue;
            choices.Add(new(edge.Id, 1, []));
        }
        if (choices.Count == 0) return false;
        choices.Add(new("home", 2, [new("AlreadyReturning", 12 * choices.Count)]));
        string selection = Decide("DungeonHomeDetour", choices.ToImmutable());
        if (selection == "home") return false;
        if (selection.StartsWith("take:", StringComparison.Ordinal)) Take(selection[5..], spendTurn: true);
        else if (selection.StartsWith("furnishing:", StringComparison.Ordinal)) PerformFurnishing(selection);
        else Move(site.Edges.First(e => e.Id == selection), homeDetour: true);
        return true;
    }

    private ImmutableArray<ActionContribution> Preference(string? purpose) =>
        Preference(purpose, Briefing, trip.SearchTarget != null);

    internal static ImmutableArray<ActionContribution> Preference(string? purpose, ExpeditionBriefing? briefing, bool search)
    {
        var contributions = ImmutableArray.CreateBuilder<ActionContribution>();
        if (purpose == "treasure" && briefing?.Goal == ExpeditionGoal.GetTheGold) contributions.Add(new("GetTheGold", 8));
        if (purpose == "rescue" && search) contributions.Add(new("SearchExpedition", 8));
        if (purpose is "safe" or "withdraw" && briefing?.Caution == ExpeditionCaution.Cautious) contributions.Add(new("KeeperCaution", 2));
        if (purpose == "risk" && briefing?.Caution == ExpeditionCaution.Bold) contributions.Add(new("KeeperBoldness", 2));
        return contributions.ToImmutable();
    }

    private ImmutableArray<WeightedAction> PartyChoices(ImmutableArray<WeightedAction> choices, string context) =>
        PersonalChoices.Weigh(choices, group.Members.Where(m => m.Health.Mobile && !m.Health.Retired)
            .Select(m => m.Id), town, context, light > 0);

    private string Decide(string context, ImmutableArray<WeightedAction> choices, string? voter = null)
    {
        if (voter != null)
            choices = PersonalChoices.Weigh(choices, [voter], town, context, light > 0);
        else if (context.StartsWith("DungeonFight:", StringComparison.Ordinal) ||
            context.StartsWith("DungeonStage:", StringComparison.Ordinal) || context == "DungeonHomeDetour")
            choices = PartyChoices(choices, context);
        var result = Expedition.Decide(ref trip, tick, context, voter ?? group.Members.FirstOrDefault(m => m.Health.Mobile)?.Id,
            choices, ref dice);
        if (trip.Beneath != null) return result.Action; // Watch encounters have no pointcrawl turn.
        var decision = trip.Decisions[^1] with
        {
            ExplorationTurn = turns.Count,
            DungeonLight = context is "DungeonRoute" or "DungeonPassageLight" ? lightForecast : null
        };
        trip = trip with { Decisions = trip.Decisions.SetItem(trip.Decisions.Length - 1, decision) };
        return result.Action;
    }

    private void See(DungeonPickup pickup) =>
        ObserveOnce("DungeonPickupSeen", pickup.Id, "We found " + pickup.Name + ".", value: pickup.Silver);

    private void Witness(DungeonCue cue, string action = "DungeonCue", string? subject = null, bool mapped = false,
        bool force = false, bool repeat = false)
    {
        string? report = force || light > 0 ? cue.Text : cue.DarkText;
        if (report != null && (witnessed.Add(cue.Id) || repeat))
            Observe(action, subject ?? cue.Id, report, mapped: mapped);
    }

    private void ObserveOnce(string action, string subject, string report, int? value = null)
    {
        if (witnessed.Add(subject)) Observe(action, subject, report, value: value);
    }

    private void Observe(string action, string subject, string report, string? actor = null, bool mapped = false, int? value = null) =>
        group = group with
        {
            Log = group.Log.Add(new(tick, action, walking ?? room, actor, mapped, subject, value) { DungeonText = report })
        };
}
