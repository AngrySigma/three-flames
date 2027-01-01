using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json.Serialization;
using Tavern.Core.Simulation;
using Tavern.Core.Town;
using Tavern.Core.World;

namespace Tavern.Core.Expeditions;

public sealed record DungeonCue(string Id, string Text, string? DarkText = null,
    string Kind = "other", string? Clears = null);
public sealed record DungeonRoom(string Id, string Name, DungeonCue Cue, string? Wandering = null)
{
    // Depth zero with no sections denotes the original 2d6 campaign.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Depth { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<RegionalSection> Sections { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<SurfaceJob> Surface { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int FindRate { get; init; }
}
public sealed record DungeonEdge(string Id, string From, string To, int Feet, DungeonCue Cue,
    bool OneWay = false, string? Access = null, string? InwardFlag = null, string? Purpose = null,
    int? EstimatedFeet = null)
{
    internal string? FromRoom(string room) => room == From ? To : room == To && !OneWay ? From : null;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Freight { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Concealed { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OutwardFlag { get; init; }
    internal string? GateFrom(string room) => room == From ? InwardFlag : OutwardFlag;
    public bool AllowsFreight(IReadOnlySet<string> flags) => Freight switch
    {
        null or "free" => true,
        "lower leaf" => flags.Contains("rf-leaf-down"),
        "repair deck" => flags.Contains("rf-deck-repaired"),
        "repair lift" => flags.Contains("rf-lift-repaired"),
        "prime pump" => flags.Contains("rf-pump-primed"),
        _ => false
    };
}

public sealed record DungeonPickup(string Id, string Name, string Room, int Silver, bool Hidden = false,
    string Kind = "coins", bool InitiallyBound = false)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Load { get; init; }
}
public sealed record DungeonRequirement(ImmutableArray<string> Set, ImmutableArray<string> Clear, string? Item = null,
    string? KnownCue = null, string? CharacterClass = null, string? LocalObject = null, string? CaptiveTask = null,
    bool NoCaptive = false)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<DungeonEquipmentKit> Equipment { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Watch { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AtRoom { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int MinMobile { get; init; }
}
public sealed record DungeonEquipmentKit(ImmutableArray<DungeonEquipmentNeed> AllOf);
public sealed record DungeonEquipmentNeed(ImmutableArray<string> AnyOf, int Count = 1, bool Consume = false)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool PackedOnly { get; init; }
}
public sealed record DungeonTrigger(string Id, string Location, string Activation, DungeonCue Cue, string Stage,
    int Weight = 4, bool RequiresLight = true, bool Repeatable = false, string? Purpose = null,
    DungeonRequirement? Requires = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int DarkContactInSix { get; init; } // Earlier review saves only.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DungeonContact? Contact { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool DarkOnly { get; init; }
}
public sealed record DungeonDamage(int Dice, int Faces, bool DirectWounds = false);
public sealed record DungeonEffect(string Kind, string Id, string? Value = null, DungeonDamage? Damage = null);
public sealed record DungeonOutcome(ImmutableArray<DungeonEffect> Effects, string? Next = null);
public sealed record DungeonCheck(string Kind, int Chance = 0, int Modifier = 0, string? Subject = null,
    bool Noisy = true)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Intercept { get; init; }
}
public sealed record DungeonOption(string Id, int Weight, int Turns, DungeonOutcome Result, DungeonCheck? Check = null,
    DungeonOutcome? Failure = null, DungeonRequirement? Requires = null, string? Purpose = null, bool Emergency = false,
    DungeonOutcome? OnNaturalSix = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool RequiresLight { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Spell { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? WholeTarget { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<DungeonEquipmentKit> QuickWith { get; init; }
}
public sealed record DungeonInspection(string Id, string Name, bool Magic = false, bool Chaos = false);
public sealed record DungeonStage(string Id, ImmutableArray<DungeonOption> Options)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<DungeonInspection> Inspections { get; init; }

    // Reference the existing opening outcome so key, force and spell cannot diverge.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? KnockOpens { get; init; }
}
public sealed record DungeonWander(string Id, int Weight, DungeonCue Cue, string? Stage = null, bool Once = false,
    bool NeedsApproach = false, string? Fallback = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DungeonContact? Contact { get; init; }
}
public sealed record DungeonWandering(string Id, ImmutableArray<DungeonWander> Results);
public sealed record DungeonObjective(string Id, string Name, string Room, string Cue);
public sealed record DungeonSupper(string Hall, string Sill, string Threshold, string? Hatch = null);
public sealed record DungeonOpponent(string Id, string Name, int HitDice, int Stamina, int Wounds,
    int Defence, int Armour, int DamageDie, int Morale)
{
    // Identical members in a single file. Only the leading survivor can be wounded.
    public int Count { get; init; } = 1;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<string> CasualtyFlags { get; init; }
    [JsonIgnore] public int Endurance => Stamina + Wounds;
    [JsonIgnore] public int Total => Endurance * Count;
    public int Standing(int pool) => (Math.Max(0, pool) + Endurance - 1) / Endurance;
    public int AfterHit(int pool, int damage) => pool - Math.Min(damage, (pool - 1) % Endurance + 1);
    // Older campaign saves embed their original opponents without the immunity field.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool SleepImmune { get; init; } = Id is "ktt-skeleton" or "ktt-bearers" or "ktt-bale-carrier" or "ktt-diners" or "ktt-thirsty";
    public bool Persistent { get; init; }
    public int? OpeningFeet { get; init; }
    public bool StaysAtEncounter { get; init; }
}

// Omitted in earlier packs and saved campaigns, which retain their original route policy.
public sealed record DungeonRouteWeights(int CautiousSilverPerShare, bool RetraceForGold, int SlowerPacePenalty);

public sealed record DungeonSite(string Kind, int SchemaVersion, string Id, string Name, MapAnchor Anchor,
    AuthoredApproach Approach, ImmutableArray<DungeonRoom> Rooms, ImmutableArray<DungeonEdge> Edges,
    ImmutableArray<OpeningRumour> Rumours)
{
    public const string Format = "pointcrawl";
    public ImmutableArray<DungeonPickup> Pickups { get; init; } = [];
    public ImmutableArray<DungeonCue> Cues { get; init; } = [];
    public ImmutableArray<string> Flags { get; init; } = [];
    public ImmutableArray<string> VisitFlags { get; init; } = [];
    public ImmutableArray<DungeonOpponent> Opponents { get; init; } = [];
    public ImmutableArray<DungeonTrigger> Triggers { get; init; } = [];
    public ImmutableArray<DungeonStage> Stages { get; init; } = [];
    public ImmutableArray<DungeonWandering> Wandering { get; init; } = [];
    public ImmutableArray<DungeonObjective> Objectives { get; init; } = [];
    // Packs embedded in older saves keep their original furnishings and dice streams.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool LivingStatues { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool RoomSpecials { get; init; }
    public ImmutableArray<string> FurnishingSlots { get; init; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DungeonRouteWeights? RouteWeights { get; init; }
    public DungeonSupper? Supper { get; init; }

    public bool IsValid()
    {
        if (RouteWeights is { CautiousSilverPerShare: < 1 or > 10000 } or { SlowerPacePenalty: < 0 or > 20 } ||
            Kind != Format || SchemaVersion != 1 || !ValidId(Id) || Id is Expedition.Quarry or SmallSite.Id or "thuins-old-quarry" ||
            string.IsNullOrWhiteSpace(Name) ||
            Anchor is not { Width: > 0, Height: > 0, X: >= 0, Y: >= 0 } || Anchor.X >= Anchor.Width || Anchor.Y >= Anchor.Height ||
            !ValidId(Anchor.Map) || Approach is not { From: "sterzing", OutwardWatches: > 0, HomewardWatches: > 0, EncountersInSix: 0 } ||
            (long)Approach.OutwardWatches + Approach.HomewardWatches >= PlaytestEconomy.WeekWatches ||
            Rooms.IsDefaultOrEmpty || Rooms.Length > 100 || Edges.IsDefaultOrEmpty || Edges.Length > 300 ||
            Rumours.IsDefaultOrEmpty || Pickups.IsDefault || Flags.IsDefault || Triggers.IsDefault || Stages.IsDefault ||
            Wandering.IsDefault || Objectives.IsDefault || VisitFlags.IsDefault || Opponents.IsDefault || Cues.IsDefault || FurnishingSlots.IsDefault)
            return false;

        if (Rooms.Any(r => r == null || string.IsNullOrWhiteSpace(r.Name) || !PrimaryCue(r.Id, r.Cue) ||
                !RegionalFind.ValidRoom(Id, r)) ||
            Edges.Any(e => e == null || e.Feet is < 1 or > 1000 || e.From == e.To || !PrimaryCue(e.Id, e.Cue) ||
                e.EstimatedFeet is < 1 or > 1000 ||
                e.Freight is not (null or "free" or "no" or "lower leaf" or "repair deck" or "repair lift" or "prime pump") ||
                e.OutwardFlag != null && !HasFlag(e.OutwardFlag) ||
                e.Concealed && (e.InwardFlag == null || e.OutwardFlag == null) ||
                e.Access is not (null or "no-casualty" or "empty-pack" or "small-load") ||
                !ValidPurpose(e.Purpose) || e.InwardFlag != null && !HasFlag(e.InwardFlag)) ||
            Cues.Any(cue => !ValidCue(cue)) ||
            Wandering.Any(w => w == null || w.Results.IsDefaultOrEmpty ||
                w.Results.Any(r => r == null || !ValidWeight(r.Weight) || !ValidCue(r.Cue))) ||
            Pickups.Any(p => p == null || string.IsNullOrWhiteSpace(p.Name) || p.Silver is < 0 or > 100000 ||
                p.Load is not (null or "pocket" or "bundle" or "rigid") ||
                p.Kind is not ("coins" or "valuable" or "equipment") ||
                (p.Kind == "equipment" && p.Silver != 0) || p.InitiallyBound && !p.Hidden || !ValidPickupId(p.Id)) ||
            Triggers.Any(t => t == null || !ValidCue(t.Cue) || t.Activation is not ("entry" or "approach" or "optional") ||
                t.DarkContactInSix is < 0 or > 6 ||
                (t.DarkOnly || t.DarkContactInSix > 0) && (t.RequiresLight || t.Activation == "optional") ||
                !ValidWeight(t.Weight) || !ValidPurpose(t.Purpose) || !ValidRequirement(t.Requires, allowConsumption: false)) ||
            Stages.Length > (Id is MegadungeonEntrances.SiteId or CastleForecast.SiteId ? 800 : 100) || Stages.Any(s => s == null || s.Options.IsDefaultOrEmpty ||
                !s.Inspections.IsDefault && (s.Inspections.Length > 30 ||
                    s.Inspections.Any(i => i == null || !ValidId(i.Id) || string.IsNullOrWhiteSpace(i.Name)) ||
                    s.Inspections.DistinctBy(i => i.Id).Count() != s.Inspections.Length) ||
                s.Options.Any(o => o == null ||
                    o.Spell is not (null or "Comprehend Languages" or "Spider Climb" or "Enlarge" or "Web" or
                        "Invisibility" or "Dispel Magic" or "Fly" or "Water Breathing") &&
                        !(Id == MegadungeonEntrances.SiteId && o.Spell is "Knock" or "Feather Fall" or "Shield") ||
                    (o.Spell == "Enlarge" ? o.WholeTarget is not ("object" or "creature") : o.WholeTarget != null) ||
                    !ValidWeight(o.Weight) || !ValidId(o.Id) ||
                    o.Turns is < 0 or > 6 || !ValidPurpose(o.Purpose) || !ValidRequirement(o.Requires, allowConsumption: true) ||
                    !ValidOutcome(o.Result) ||
                    !o.QuickWith.IsDefault && (o.Turns != 1 || !ValidEquipment(o.QuickWith, false) ||
                        o.Result.Effects.Any(e => e?.Kind is "stage-decoy" or "deliver-load")) ||
                    o.Check is { Intercept: true } && (o.Check.Kind != "combat" ||
                        o.Requires == null || o.Requires.Equipment.IsDefault) ||
                    (o.Check == null) != (o.Failure == null) ||
                    o.OnNaturalSix != null && (o.Check?.Kind is not ("skill" or "tinkering" or "climb" or "architecture" or "doors" or "sleight-of-hand") || !ValidOutcome(o.OnNaturalSix)) ||
                    o.Check != null && (!ValidCheck(o.Check) || !ValidOutcome(o.Failure)) ||
                    HasEquipmentConsumption(o.Requires) && o.Result.Effects.Concat(o.Failure?.Effects ?? []).Concat(o.OnNaturalSix?.Effects ?? [])
                        .Any(e => e.Kind is "consume-supply" or "stage-decoy") ||
                    o.Turns != 1 && o.Result.Effects.Concat(o.Failure?.Effects ?? []).Concat(o.OnNaturalSix?.Effects ?? [])
                        .Any(e => e.Kind is "deliver-load" or "stage-decoy")) ||
                s.Options.DistinctBy(o => o.Id).Count() != s.Options.Length) ||
            Stages.Where(s => !s.Inspections.IsDefaultOrEmpty).SelectMany(s => s.Inspections)
                .GroupBy(i => i.Id).Any(g => g.Distinct().Count() > 1) ||
            Stages.Any(s => s.KnockOpens != null && (OpeningOption(s, s.KnockOpens) is not { } opening ||
                opening.Result.Next != null || !opening.Result.Effects.Any(e => e.Kind == "set-flag") ||
                opening.Result.Effects.Any(e => e.Kind is not ("set-flag" or "expose" or "witness" or "report")))) ||
            Rumours.Any(r => r == null || !ValidId(r.Subject) || string.IsNullOrWhiteSpace(r.Text) ||
                r.Weight is < 2 or > 10000 || r.RepeatWeight < 1 || r.RepeatWeight >= r.Weight || r.Grants.IsDefault ||
                !(r.Grants.IsEmpty || r.Grants.Length == 2 && r.Grants.Contains(Approach.To) && r.Grants.Contains(Approach.Id))) ||
            !Rumours.Any(r => !r.Grants.IsEmpty) ||
            Objectives.Any(o => o == null || string.IsNullOrWhiteSpace(o.Name)) ||
            Opponents.Any(o => o == null || string.IsNullOrWhiteSpace(o.Name) || o.HitDice is < 1 or > 20 ||
                !o.CasualtyFlags.IsDefault && (!o.Persistent || o.CasualtyFlags.Length != o.Count ||
                    o.CasualtyFlags.Distinct().Count() != o.Count || !o.CasualtyFlags.All(Flags.Contains)) ||
                o.Count is < 1 or > 8 || o.Stamina is < 0 or > 80 || o.Wounds is < 1 or > 80 || o.Defence is < 0 or > 10 ||
                o.Armour is < 0 or > 6 || o.DamageDie is not (4 or 6 or 8 or 10 or 12) || o.Morale is < 2 or > 12 ||
                o.OpeningFeet is < 1 or > 120 || o.StaysAtEncounter && !o.Persistent))
            return false;

        var roomIds = Rooms.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        var edgeIds = Edges.Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
        var stageIds = Stages.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        var cueIds = AllCues().Select(c => c.Id).ToArray();
        var ids = roomIds.Concat(edgeIds).Concat(stageIds).Concat(cueIds).Concat(Flags).Concat(VisitFlags).Concat(Opponents.Select(o => o.Id))
            .Concat(Pickups.Select(p => p.Id)).Concat(Triggers.Select(t => t.Id)).Concat(Objectives.Select(o => o.Id))
            .Concat(Wandering.Select(w => w.Id)).Concat(Wandering.SelectMany(w => w.Results).Select(r => r.Id))
            .Concat(Rumours.Select(r => r.Id)).Concat([Id, Approach.Id]).ToArray();
        if (roomIds.Count != Rooms.Length || edgeIds.Count != Edges.Length || stageIds.Count != Stages.Length ||
            !ids.All(ValidId) || ids.Distinct(StringComparer.Ordinal).Count() != ids.Length ||
            AllCues().Any(c => c.Clears != null && (c.Clears == c.Id || !cueIds.Contains(c.Clears))) ||
            !roomIds.Contains(Approach.To) || Edges.Any(e => !roomIds.Contains(e.From) || !roomIds.Contains(e.To)) ||
            Pickups.Any(p => !roomIds.Contains(p.Room)) ||
            RoomSpecials && !LivingStatues || FurnishingSlots.Distinct().Count() != FurnishingSlots.Length || FurnishingSlots.Any(r =>
                Id != "ktt-old-quarry" || !roomIds.Contains(r) || !DungeonFurnishing.IsFirstPassRoom(r)) ||
            ids.Any(id => FurnishingSlots.Any(r => id.StartsWith(DungeonFurnishing.SlotId(r), StringComparison.Ordinal)) ||
                !FurnishingSlots.IsEmpty && id.StartsWith("ktt-special-", StringComparison.Ordinal)) ||
            Rooms.Any(r => r.Wandering != null && !Wandering.Any(w => w.Id == r.Wandering)) ||
            Wandering.Any(w => w.Results.Any(r => r.Stage != null && !stageIds.Contains(r.Stage) ||
                r.Contact != null && (r.Contact.Group != null || !r.Contact.IsValid(stageIds, r.Stage)) ||
                r.NeedsApproach && r.Stage == null ||
                r.Fallback != null && !w.Results.Any(f => f.Id == r.Fallback && f.Stage == null && !f.Once && f.Fallback == null))) ||
            Triggers.Any(t => !stageIds.Contains(t.Stage) ||
                t.Contact != null && (!t.Contact.IsValid(stageIds, t.Stage) || t.DarkContactInSix != 0 ||
                    t.Activation == "approach" && (t.Contact.Group != null || t.RequiresLight) ||
                    (t.Activation == "optional" || t.RequiresLight) &&
                        (t.Contact.Kind == "hazard" || t.Contact.Reactions != null)) ||
                !(t.Activation == "approach" ? edgeIds.Contains(t.Location) : roomIds.Contains(t.Location))) ||
            Objectives.Any(o => !roomIds.Contains(o.Room) || !cueIds.Contains(o.Cue)) ||
            Supper is { } supper && (!roomIds.Contains(supper.Hall) || !roomIds.Contains(supper.Sill) ||
                supper.Hatch != null && !roomIds.Contains(supper.Hatch) ||
                !Edges.Any(e => e.Id == supper.Threshold && e.From == supper.Sill && e.To == supper.Hall && !e.OneWay)))
            return false;

        return Connected(Approach.To, backwards: false).Count == Rooms.Length &&
            Connected(Approach.To, backwards: true).Count == Rooms.Length && Acyclic();
    }

    // Both sides of a door can refer to the same success by stage/option.
    internal DungeonOption? OpeningOption(DungeonStage stage, string reference)
    {
        int separator = reference.IndexOf('/');
        if (separator < 0) return stage.Options.FirstOrDefault(o => o.Id == reference);
        string target = reference[..separator], option = reference[(separator + 1)..];
        return Stages.FirstOrDefault(s => s.Id == target)?.Options.FirstOrDefault(o => o.Id == option);
    }

    public IEnumerable<DungeonCue> AllCues() => Rooms.OfType<DungeonRoom>().Select(r => r.Cue)
        .Concat(Edges.OfType<DungeonEdge>().Select(e => e.Cue))
        .Concat(Triggers.OfType<DungeonTrigger>().Select(t => t.Cue))
        .Concat(Wandering.OfType<DungeonWandering>().Where(w => !w.Results.IsDefault)
            .SelectMany(w => w.Results.OfType<DungeonWander>()).Select(r => r.Cue)).Concat(Cues).OfType<DungeonCue>();

    public bool ValidFurnishings(ImmutableArray<DungeonFurnishing> furnishings, int departureTick, ulong campaignSeed)
    {
        if (furnishings.IsDefault || furnishings.Select(f => f?.Room).Distinct().Count() != furnishings.Length) return false;
        var reserved = new HashSet<int>();
        foreach (var furnishing in furnishings)
        {
            if (furnishing == null || !FurnishingSlots.Contains(furnishing.Room) ||
                !furnishing.IsValid(reserved, departureTick, LivingStatues, campaignSeed, RoomSpecials)) return false;
            if (furnishing.Special is > 0 and < 6) reserved.Add(furnishing.Special);
        }
        return true;
    }

    public DungeonPickup? ReportedFurnishingFind(Observation observation) => FurnishingSlots.Contains(observation.Location)
        ? DungeonFurnishing.ReportedFind(observation) : null;

    // A binding or a requested object still has a use before the party cashes it in.
    public bool IsTaskItem(DungeonPickup pickup) => pickup.InitiallyBound ||
        Triggers.Any(t => Requests(t.Requires, pickup.Id)) || Stages.Any(s => s.Options.Any(o => Requests(o.Requires, pickup.Id)));

    private static bool Requests(DungeonRequirement? requirement, string id) =>
        requirement?.Item == id || requirement?.LocalObject == id;

    private bool HasFlag(string id) => Flags.Contains(id) || VisitFlags.Contains(id);

    private bool ValidOutcome(DungeonOutcome? outcome) =>
        outcome != null && !outcome.Effects.IsDefault &&
        outcome.Effects.All(e => e != null && (e.Kind == "damage") == (e.Damage != null) && e.Kind switch
        {
            "set-flag" or "clear-flag" => e.Value == null && HasFlag(e.Id) && e.Id != "rf-authorized",
            "expose" or "take" or "restore" or "bind" or "remove" or "consume" or "place-loose" => e.Value == null && Pickups.Any(p => p.Id == e.Id),
            "move-item" or "deliver-load" => Pickups.Any(p => p.Id == e.Id) && Rooms.Any(r => r.Id == e.Value),
            "witness" => e.Value == null && AllCues().Any(c => c.Id == e.Id),
            "regional-find" when Id == MegadungeonEntrances.SiteId => ValidId(e.Id) && !string.IsNullOrWhiteSpace(e.Value),
            "report" => ValidId(e.Id) && !string.IsNullOrWhiteSpace(e.Value),
            "avoid-passage" => e.Value == null && Edges.Any(edge => edge.Id == e.Id),
            "withdraw" or "local-withdraw" or "noise-check" or "consume-supply" => e.Value == null && ValidId(e.Id),
            "stage-decoy" => e.Id is "sack" or "stuffed-coat" or "soft-decoy" && Edges.Any(edge => edge.Id == e.Value),
            "damage" => ValidId(e.Id) && !string.IsNullOrWhiteSpace(e.Value) &&
                e.Damage is { Dice: >= 1 and <= 6, Faces: 4 or 6 or 8 or 10 or 12 },
            "embrace" => e.Value is null or "journal-hidden" && ValidId(e.Id),
            "leave-observer" => Supper != null && e.Value is null or "station-in-view" &&
                (e.Id == Supper.Hatch || e.Id == Supper.Sill || e.Id == Supper.Hall),
            "see-remains" or "see-relief-gear" => e.Value == null && e.Id == "relief",
            "take-found-journal" => e.Value == null && e.Id == "relief",
            "capture" or "capture-and-stay" => Supper != null && e.Id is "cup" or "encore" or "bout" && (e.Value == null || AllCues().Any(c => c.Id == e.Value)),
            "release-captive" => Supper != null && e.Id is "cup" or "encore" or "bout" && (e.Value == null || Supper.Threshold == e.Value),
            "release-and-stay" => Supper != null && e.Id is "cup" or "encore" or "bout" && e.Value == null,
            _ => false
        });

    private bool ValidRequirement(DungeonRequirement? requires, bool allowConsumption) =>
        requires == null || !requires.Set.IsDefault && !requires.Clear.IsDefault &&
        requires.Set.Concat(requires.Clear).All(HasFlag) &&
        requires.Watch is (null or "morning" or "afternoon" or "evening" or "night") &&
        requires.MinMobile is >= 0 and <= 12 &&
        (requires.AtRoom == null || Rooms.Any(r => r.Id == requires.AtRoom)) &&
        !requires.Set.Intersect(requires.Clear).Any() &&
        (requires.Item == null || ValidId(requires.Item) && requires.Equipment.IsDefault) &&
        ValidEquipment(requires.Equipment, allowConsumption) &&
        (requires.KnownCue == null || AllCues().Any(c => c.Id == requires.KnownCue)) &&
        (requires.LocalObject == null || Pickups.Any(p => p.Id == requires.LocalObject)) &&
        (requires.CaptiveTask == null || !requires.NoCaptive && requires.CaptiveTask is "cup" or "encore" or "bout") &&
        requires.CharacterClass is null or "Fighter" or "Cleric" or "Magic-User" or "Specialist";

    private static bool ValidEquipment(ImmutableArray<DungeonEquipmentKit> kits, bool allowConsumption) =>
        kits.IsDefault || kits.Length is > 0 and <= 16 && kits.All(kit =>
            kit != null && !kit.AllOf.IsDefault && kit.AllOf.Length is > 0 and <= 32 && kit.AllOf.All(need =>
                need != null && need.Count is > 0 and <= 32 && (!need.Consume || allowConsumption) &&
                !need.AnyOf.IsDefaultOrEmpty && need.AnyOf.Length <= 32 &&
                need.AnyOf.All(ValidId) && need.AnyOf.Distinct().Count() == need.AnyOf.Length) &&
            kit.AllOf.Sum(need => need.Count) <= 32);

    private static bool HasEquipmentConsumption(DungeonRequirement? requirement) =>
        requirement != null && !requirement.Equipment.IsDefault &&
        requirement.Equipment.Any(kit => kit.AllOf.Any(need => need.Consume));

    private bool Acyclic()
    {
        var stages = Stages.ToDictionary(s => s.Id, StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var active = new HashSet<string>(StringComparer.Ordinal);
        bool Visit(string id)
        {
            if (visited.Contains(id)) return true;
            if (!stages.TryGetValue(id, out var stage) || !active.Add(id)) return false;
            var next = stage.Options.SelectMany(o => new[] { o.Result.Next, o.Failure?.Next, o.OnNaturalSix?.Next }).OfType<string>();
            if (!next.All(Visit)) return false;
            active.Remove(id);
            visited.Add(id);
            return true;
        }
        return Stages.All(s => Visit(s.Id));
    }

    private HashSet<string> Connected(string start, bool backwards)
    {
        var known = new HashSet<string>(StringComparer.Ordinal) { start };
        var pending = new Queue<string>();
        pending.Enqueue(start);
        while (pending.TryDequeue(out var room))
        {
            foreach (var e in Edges)
            {
                string? next = room == e.From && (!backwards || !e.OneWay) ? e.To :
                    room == e.To && (backwards || !e.OneWay) ? e.From : null;
                if (next != null && known.Add(next)) pending.Enqueue(next);
            }
        }
        return known;
    }

    internal static bool ValidId(string? id) => !string.IsNullOrEmpty(id) && id.Length <= 80 &&
        id[0] is >= 'a' and <= 'z' && id.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');

    private static bool ValidPickupId(string? id) => ValidId(id) &&
        id is not ("quarry-coin-hoard" or "quarry-magic-sword" or "small-site-coins" or "small-site-cup" or "small-site-book") &&
        !id!.StartsWith("expedition-journal-", StringComparison.Ordinal);

    private static bool ValidWeight(int weight) => weight is > 0 and <= 10000;
    private static bool ValidPurpose(string? purpose) => purpose is null or "treasure" or "safe" or "risk" or "rescue" or "withdraw";
    private static bool ValidCue(DungeonCue? cue) => cue != null && ValidId(cue.Id) && !string.IsNullOrWhiteSpace(cue.Text) &&
        (cue.DarkText == null || !string.IsNullOrWhiteSpace(cue.DarkText)) &&
        cue.Kind is "other" or "obstacle" or "treasure";
    private static bool PrimaryCue(string id, DungeonCue? cue) => ValidCue(cue) && cue!.Id == id + "-cue";
    private bool ValidCheck(DungeonCheck check) => check.Kind switch
    {
        "search" => check.Chance == 0 && check.Modifier == 0 && check.Subject == null,
        "chance" => check.Chance is >= 1 and <= 6 && check.Modifier == 0 && check.Subject == null,
        "tinkering" or "climb" or "architecture" or "doors" or "sleight-of-hand" =>
            check.Chance == 0 && check.Modifier is >= -6 and <= 6 && check.Subject == null,
        "device" or "magic" => check.Chance == 0 && check.Modifier is >= -10 and <= 10 && check.Subject == null,
        "skill" or "strength" or "leadership" => check.Chance is >= 0 and <= 6 &&
            check.Modifier is >= -6 and <= 6 && check.Subject == null,
        "combat" => check.Chance == 0 && check.Modifier == 0 && Opponents.Any(o => o?.Id == check.Subject),
        _ => false
    };

    public bool IsKnown(TownState town, int? beforeTick = null)
    {
        if (town.LinkedQuarries && town.Dungeon!.Id == Id) return town.HasSplitBlockReport(beforeTick);
        // A pre-rumour campaign can have a castle company away or a visit on file.
        // Never let a departure serve as its own evidence when validating history.
        if (Id == CastleForecast.SiteId && beforeTick == null &&
            town.Expeditions.Any(e => e?.Entry?.Destination == Id)) return true;
        return Rumours.Any(r => r.Grants.Contains(Approach.To) && town.RumourHistory.Any(h =>
            h.Id == r.Id && (beforeTick == null || h.Tick < beforeTick)));
    }
    public long ReturnTick(long departure) => departure + Approach.OutwardWatches + 1 + Approach.HomewardWatches;
}
