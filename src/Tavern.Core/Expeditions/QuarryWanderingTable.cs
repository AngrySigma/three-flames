using System.Collections.Immutable;
using System.Linq;
using System.Text.Json.Serialization;

namespace Tavern.Core.Expeditions;

public sealed record QuarryWanderingGate(int Faces, int Trigger);
public sealed record QuarryWanderingResponse(string Id, int Weight, bool RequiresLight = false,
    string? SightSuffix = null, string? SoundSuffix = null);
public sealed record QuarryWanderingResult(string Id, int Weight, string Selector, string Outcome,
    int? LimitPerDelve = null, string? Sight = null, string? Sound = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    ImmutableArray<QuarryWanderingResponse> Responses = default);

public sealed record QuarryWanderingTable(int SchemaVersion, string SiteId, QuarryWanderingGate Gate,
    ImmutableArray<QuarryWanderingResult> Results)
{
    private static readonly (string Id, string Selector, string Outcome)[] Rows =
    [
        ("thuins-quiet", "always", "silence"),
        ("thuins-quarry-mouse", "any-position", "mouse"),
        ("thuins-roost-bats", "fork-or-recess", "bats"),
        ("thuins-falling-grit", "interior-or-passage", "grit"),
        ("thuins-spoil-picker", "final-arrival-mouth", "picker"),
        ("thuins-bay-marten", "bay-cleared-at-start", "marten")
    ];

    internal bool IsValidFor(AuthoredQuarry quarry) => SchemaVersion == 1 && SiteId == "thuins-old-quarry" &&
        quarry.Id == SiteId && quarry.Wandering.Id == "thuins-quarry-mouse" &&
        Gate is { Faces: >= 1 and <= 20, Trigger: >= 1 } && Gate.Trigger <= Gate.Faces &&
        !Results.IsDefault && Results.Length == Rows.Length && Results.Zip(Rows).All(pair =>
            pair.First is { } result && (result.Id, result.Selector, result.Outcome) == pair.Second &&
            ValidResult(result));

    private static bool ValidWeight(int weight) => weight is > 0 and <= 10000;

    private static bool ValidResult(QuarryWanderingResult result)
    {
        if (!ValidWeight(result.Weight)) return false;
        if (result.Outcome == "silence") return result.LimitPerDelve == null && result.Sight == null &&
            result.Sound == null && result.Responses.IsDefaultOrEmpty;
        if (result.LimitPerDelve != 1 || string.IsNullOrWhiteSpace(result.Sound) ||
            (result.Outcome == "picker" ? result.Sight != null : string.IsNullOrWhiteSpace(result.Sight)))
            return false;
        var responses = result.Responses;
        if (!responses.IsDefaultOrEmpty && responses.Any(r => r == null || !ValidWeight(r.Weight))) return false;
        return result.Outcome switch
        {
            "bats" => !responses.IsDefault && responses.Length == 2 &&
                responses[0] is { Id: "LetPass", RequiresLight: false, SightSuffix: null, SoundSuffix: null } &&
                responses[1] is { Id: "WatchFlight", RequiresLight: true, SoundSuffix: null } watch &&
                !string.IsNullOrWhiteSpace(watch.SightSuffix),
            "picker" => !responses.IsDefault && responses.Length == 2 &&
                responses[0] is { Id: "Pass", RequiresLight: false, SightSuffix: null, SoundSuffix: null } &&
                responses[1] is { Id: "ExchangeWords", RequiresLight: false, SightSuffix: null } exchange &&
                !string.IsNullOrWhiteSpace(exchange.SoundSuffix),
            _ => responses.IsDefaultOrEmpty
        };
    }

    public static bool IsCueAction(string action) => action is "SawQuarryMouse" or "HeardQuarryMouse" or
        "SawQuarryBats" or "HeardQuarryBats" or "WatchedQuarryBats" or "SawFallingGrit" or "HeardFallingGrit" or
        "PassedSpoilPicker" or "SpokeToSpoilPicker" or "SawBayMarten" or "HeardBayMarten";
}
