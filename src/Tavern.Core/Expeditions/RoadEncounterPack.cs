using System;
using System.Collections.Immutable;
using System.Linq;

namespace Tavern.Core.Expeditions;

public sealed record RoadProfile(string Biome, int CheckPercent, int LocalPercent = 0);
public sealed record RoadStretch(string AnchorConnection, ImmutableArray<string> Connections, string Profile);
public sealed record RoadConditions(bool? Daylight, bool? DryGround, bool? LowWater)
{
    public ImmutableArray<string> Connections { get; init; } = [];
    internal bool Matches(RoadStretch stretch, bool daylight, bool dryGround, bool lowWater) =>
        (Daylight == null || Daylight == daylight) && (DryGround == null || DryGround == dryGround) &&
        (LowWater == null || LowWater == lowWater) && (Connections.IsEmpty || Connections.Contains(stretch.AnchorConnection));
}

public sealed record RoadEffect(string Kind, string? Target, int? Amount, string? Waypoint, string? Connection);
public sealed record RoadOutcome(string Report)
{
    public ImmutableArray<RoadEffect> Effects { get; init; } = [];
}

public sealed record RoadCheck(int Die, int SuccessOnOrAbove);
public sealed record RoadChoice(string Id, int Weight, bool RequiresLead, RoadOutcome? Result,
    RoadCheck? Check, RoadOutcome? Success, RoadOutcome? Failure, string? RumourTable, int DelayWatches,
    string? StartReport);
public sealed record RoadEncounter(string Id, int Weight, string Kind, string Cue, RoadConditions? When,
    bool OncePerExpedition, ImmutableArray<RoadChoice> Choices);
public sealed record RoadRumour(string Id, int Weight, string? Report)
{
    public ImmutableArray<RoadEffect> Effects { get; init; } = [];
}

public sealed record RoadEncounterPack(int AuthoringVersion, string GameBaseline, string Map,
    ImmutableSortedDictionary<string, string> ConnectionProfiles,
    ImmutableSortedDictionary<string, ImmutableArray<RoadStretch>> MvpOutboundWatches,
    ImmutableSortedDictionary<string, RoadProfile> Profiles,
    ImmutableSortedDictionary<string, ImmutableArray<RoadEncounter>> Tables,
    ImmutableSortedDictionary<string, ImmutableArray<RoadRumour>> RumourTables)
{
    public bool IsValid()
    {
        if (AuthoringVersion != 1 || string.IsNullOrWhiteSpace(GameBaseline) || Map != "sterzing-basin" ||
            ConnectionProfiles == null || ConnectionProfiles.Count == 0 || MvpOutboundWatches == null ||
            Profiles == null || Tables == null || RumourTables == null ||
            !Tables.ContainsKey("shared") || !MvpOutboundWatches.ContainsKey("thuins-old-quarry"))
            return false;

        if (Profiles.Values.Any(profile => profile is not { CheckPercent: >= 0 and <= 100, LocalPercent: >= 0 and <= 100 } ||
                profile.Biome == null || profile.Biome == "shared" || !Tables.ContainsKey(profile.Biome)) ||
            ConnectionProfiles.Any(pair => !ValidConnection(pair.Key) || pair.Value == null || !Profiles.ContainsKey(pair.Value)) ||
            MvpOutboundWatches.Values.Any(stretches => stretches.IsDefaultOrEmpty || stretches.Any(stretch =>
                stretch == null || stretch.Profile == null || !Profiles.ContainsKey(stretch.Profile) ||
                stretch.Connections.IsDefaultOrEmpty || !stretch.Connections.Contains(stretch.AnchorConnection) ||
                stretch.Connections.Any(id => id == null || !ConnectionProfiles.ContainsKey(id)))))
            return false;

        return Tables.Values.All(table => !table.IsDefaultOrEmpty && table.All(ValidEncounter)) &&
            Tables.Values.SelectMany(table => table).Select(entry => entry.Id).Distinct(StringComparer.Ordinal).Count() ==
                Tables.Values.Sum(table => table.Length) &&
            RumourTables.Values.All(table => !table.IsDefaultOrEmpty &&
                table.All(rumour => rumour != null && !string.IsNullOrWhiteSpace(rumour.Id) && ValidWeight(rumour.Weight) &&
                    (rumour.Report == null ? rumour.Effects.IsEmpty : !string.IsNullOrWhiteSpace(rumour.Report) &&
                        ValidEffects(rumour.Effects))) && table.DistinctBy(rumour => rumour.Id).Count() == table.Length);
    }

    public bool SupportsProfile(string destinationId, string? overrideId)
    {
        if (!MvpOutboundWatches.TryGetValue(destinationId, out var stretches)) return false;
        return overrideId == null || (Profiles.TryGetValue(overrideId, out var alternative) &&
            stretches.All(stretch => Profiles[stretch.Profile].Biome == alternative.Biome));
    }

    public bool ValidDelay(RoadDelay delay) => delay.EncounterId != null && delay.ChoiceId != null &&
        delay.ConnectionId != null && ConnectionProfiles.ContainsKey(delay.ConnectionId) &&
        Tables.Values.SelectMany(table => table).SingleOrDefault(entry => entry.Id == delay.EncounterId)?
            .Choices.Any(choice => choice.Id == delay.ChoiceId && delay.WatchesLeft > 0 &&
                delay.WatchesLeft <= choice.DelayWatches) == true;

    private bool ValidEncounter(RoadEncounter entry) =>
        entry != null && !string.IsNullOrWhiteSpace(entry.Id) && ValidWeight(entry.Weight) &&
        entry.Kind is "peaceful" or "discovery" or "hazard" && !string.IsNullOrWhiteSpace(entry.Cue) &&
        (entry.When == null || (!entry.When.Connections.IsDefault &&
            entry.When.Connections.All(id => id != null && ConnectionProfiles.ContainsKey(id)))) &&
        !entry.Choices.IsDefaultOrEmpty && entry.Choices.All(ValidChoice) &&
        entry.Choices.DistinctBy(choice => choice.Id).Count() == entry.Choices.Length;

    private bool ValidChoice(RoadChoice choice) =>
        choice != null && !string.IsNullOrWhiteSpace(choice.Id) && ValidWeight(choice.Weight) &&
        (choice.RumourTable == null || RumourTables.ContainsKey(choice.RumourTable)) &&
        (choice.DelayWatches == 0 ? choice.StartReport == null : choice.DelayWatches is > 0 and <= 7 &&
            !string.IsNullOrWhiteSpace(choice.StartReport) && choice.Check == null && choice.RumourTable == null) &&
        (choice.Check is { } check
            ? check.Die is >= 2 and <= 100 && check.SuccessOnOrAbove >= 1 && check.SuccessOnOrAbove <= check.Die &&
                choice.Result == null && ValidOutcome(choice.Success, choice.RequiresLead) &&
                ValidOutcome(choice.Failure, choice.RequiresLead)
            : choice.Success == null && choice.Failure == null && ValidOutcome(choice.Result, choice.RequiresLead));

    private bool ValidOutcome(RoadOutcome? outcome, bool requiresLead) =>
        outcome != null && !string.IsNullOrWhiteSpace(outcome.Report) && ValidEffects(outcome.Effects) &&
        (requiresLead || outcome.Effects.All(effect => effect.Target == null));

    private bool ValidEffects(ImmutableArray<RoadEffect> effects) =>
        !effects.IsDefault && effects.All(effect => effect switch
        {
            { Kind: "ordinary_damage" or "recover_stamina", Target: "lead", Amount: 1, Waypoint: null, Connection: null } => true,
            { Kind: "learn_waypoint", Target: null, Amount: null, Waypoint: { } id, Connection: null } =>
                ConnectionProfiles.Keys.Any(edge => edge.Split("--").Contains(id)),
            { Kind: "learn_connection", Target: null, Amount: null, Waypoint: null, Connection: { } id } =>
                ConnectionProfiles.ContainsKey(id),
            _ => false
        });

    private static bool ValidWeight(int weight) => weight is > 0 and <= 10000;
    private static bool ValidConnection(string id) =>
        id.Split("--") is [string from, string to] && from.Length > 0 && to.Length > 0 && from != to;
}
