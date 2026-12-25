using System;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json.Serialization;
using Tavern.Core.Simulation;

namespace Tavern.Core.Expeditions;

public sealed record MapAnchor(string Map, int X, int Y, int Width, int Height);
public sealed record AuthoredApproach(string Id, string From, string To, int OutwardWatches, int HomewardWatches,
    int EncountersInSix);
public sealed record QuarryRoom(string Id, string Name);
public sealed record QuarryPassage(string Id, string From, string To, int UnmappedFeet, int MappedFeet)
{
    internal bool Links(string from, string to) => (From == from && To == to) || (From == to && To == from);
}
public sealed record QuarryDog(string Id, string WarningId, string PursuitEndsAt, int HitDice, int Stamina,
    int Wounds, int BiteDie, int Morale, int WarnedDistance);
public sealed record QuarryPickup(string Id, int Silver);
public sealed record QuarryWandering(string Id, int Faces, int Trigger);
public sealed record OpeningRumour(string Id, string Text, string Subject, int Weight, int RepeatWeight,
    ImmutableArray<string> Grants);
public sealed record RumourHearing(int Tick, string Id, bool Repeat, bool SubjectExhausted);
public enum SiteTagKind { Creature, Room, Feature }
public sealed record PublishedSiteTag(string Id, string Name, SiteTagKind Kind, string LocationId);
public sealed record SurveyedPassage(string Id, string From, string To);
public sealed record QuarrySiteKnowledge(MapAnchor Mouth, AuthoredApproach Approach, ImmutableArray<string> MappedPassages,
    bool ReportedClearBay, bool ReportedExposedStash, ImmutableArray<string> ReportedCoinPickups)
{
    public bool ReportedStashDepleted { get; init; }
    public ImmutableArray<PublishedSiteTag> PublishedTags { get; init; } = [];
    public ImmutableArray<SurveyedPassage> SurveyedPassages { get; init; } = [];
}

/// <summary>Version 1 binds authored references to the four-room quarry course.</summary>
public sealed record AuthoredQuarry(int SchemaVersion, string Id, string Name, MapAnchor Anchor,
    AuthoredApproach Approach, QuarryRoom Mouth, QuarryRoom Fork, QuarryRoom Recess, QuarryRoom Bay,
    ImmutableArray<QuarryPassage> Passages, QuarryDog Dog, QuarryPickup Pay, QuarryPickup Stash,
    QuarryWandering Wandering, ImmutableArray<OpeningRumour> Rumours)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public QuarryWanderingTable? WanderingTable { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RoadEncounterPack? RoadEncounters { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RoadProfileOverride { get; init; }

    public bool ValidRoadEncounters() => RoadEncounters == null ? RoadProfileOverride == null :
        RoadEncounters.IsValid() && Id == "thuins-old-quarry" && Approach.Id == "thuins-quarry-approach" &&
        RoadEncounters.SupportsProfile(Id, RoadProfileOverride) &&
        RoadEncounters.MvpOutboundWatches[Id].Length == Approach.OutwardWatches &&
        RoadEncounters.MvpOutboundWatches[Id].Length == Approach.HomewardWatches;

    public bool IsValid()
    {
        if (SchemaVersion != 1 || !ValidId(Id) || Id is Expedition.Quarry or SmallSite.Id || string.IsNullOrWhiteSpace(Name) ||
            Anchor is not { Width: > 0, Height: > 0, X: >= 0, Y: >= 0 } || Anchor.X >= Anchor.Width || Anchor.Y >= Anchor.Height ||
            !ValidId(Anchor.Map) || Approach is not { From: "sterzing", OutwardWatches: > 0, HomewardWatches: > 0, EncountersInSix: 0 } ||
            (long)Approach.OutwardWatches + Approach.HomewardWatches >= Town.PlaytestEconomy.WeekWatches ||
            Dog is not { HitDice: >= 1 and <= 10, Stamina: >= 0 and <= 30, Wounds: >= 1 and <= 30,
                BiteDie: >= 1 and <= 20, Morale: >= 2 and <= 12, WarnedDistance: > 0 } ||
            !ValidPickup(Pay) || !ValidPickup(Stash) ||
            Wandering is not { Faces: >= 1 and <= 20, Trigger: >= 1 } || Wandering.Trigger > Wandering.Faces ||
            Passages.IsDefault || Passages.Length != 3 || Rumours.IsDefaultOrEmpty)
            return false;

        if (new[] { Mouth, Fork, Recess, Bay }.Any(room => room == null || string.IsNullOrWhiteSpace(room.Name)) ||
            Approach.To != Mouth.Id || Dog.PursuitEndsAt != Fork.Id ||
            Passages.Any(p => p is not { UnmappedFeet: >= 1 and <= 240, MappedFeet: >= 1 } || p.MappedFeet > p.UnmappedFeet) ||
            !Passages.Any(p => p.Links(Mouth.Id, Fork.Id)) || !Passages.Any(p => p.Links(Fork.Id, Recess.Id)) ||
            !Passages.Any(p => p.Links(Fork.Id, Bay.Id)) ||
            Rumours.Any(r => r == null || !ValidId(r.Subject) || string.IsNullOrWhiteSpace(r.Text) ||
                r.Weight is < 2 or > 10000 || r.RepeatWeight < 1 || r.RepeatWeight >= r.Weight || r.Grants.IsDefault ||
                !(r.Grants.IsEmpty || (r.Grants.Length == 2 && r.Grants.Contains(Mouth.Id) && r.Grants.Contains(Approach.Id)))) ||
            !Rumours.Any(r => !r.Grants.IsEmpty) ||
            (WanderingTable != null && !WanderingTable.IsValidFor(this))) return false;

        var ids = Passages.Select(p => p.Id).Concat(Rumours.Select(r => r.Id))
            .Concat([Id, Approach.Id, Mouth.Id, Fork.Id, Recess.Id, Bay.Id, Dog.Id, Dog.WarningId, Pay.Id, Stash.Id, Wandering.Id]);
        return ids.All(ValidId) && ids.Distinct(StringComparer.Ordinal).Count() == ids.Count() && ValidRoadEncounters();
    }

    private static bool ValidId(string? id) => !string.IsNullOrEmpty(id) && id.Length <= 80 &&
        id[0] is >= 'a' and <= 'z' && id.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');

    private static bool ValidPickup(QuarryPickup? pickup) => pickup is { Silver: > 0 and <= 10000, Id: { } id } &&
        id is not ("quarry-coin-hoard" or "quarry-magic-sword" or "small-site-coins" or "small-site-cup" or "small-site-book") &&
        !id.StartsWith("expedition-journal-", StringComparison.Ordinal);

    public bool IsKnown(TownState town) => town.LinkedQuarries ? town.AuthoredQuarry!.Id == Id :
        Rumours.Any(r => r.Grants.Contains(Mouth.Id) && town.RumourHistory.Any(h => h.Id == r.Id));

    public QuarrySiteKnowledge Knowledge(TownState town)
    {
        var observations = town.Expeditions.Where(e => e.Entry.Destination == Id)
            .Select(town.ReportedEntry).SelectMany(e => e.Reports).SelectMany(r => r.Log).ToArray();
        var mapped = observations.Where(o => o is { Action: "MappedPassage", Mapped: true })
            .Select(o => o.Subject!).Distinct(StringComparer.Ordinal).ToImmutableArray();
        var surveyed = mapped.Join(Passages, id => id, passage => passage.Id,
            (id, passage) => new SurveyedPassage(id, passage.From, passage.To)).ToImmutableArray();
        return new(Anchor, Approach, mapped,
            observations.Any(o => (o.Action is "DogSlain" or "DogBroke" or "FoundBayClear") && o.Subject == Dog.Id),
            observations.Any(o => (o.Action is "ExposedStash" or "FoundExposedStash") && o.Subject == Stash.Id),
            observations.Where(o => o is { Action: "PackedCoins", Subject: { } id } && (id == Pay.Id || id == Stash.Id))
                .Select(o => o.Subject!).Distinct(StringComparer.Ordinal).ToImmutableArray())
        {
            ReportedStashDepleted = observations.Any(ReportsStashDepleted),
            PublishedTags = PublishedTags(observations, surveyed),
            SurveyedPassages = surveyed
        };
    }

    internal bool ReportsStashDepleted(Observation observation) => observation.Subject == Stash.Id &&
        observation.Action is "PackedCoins" or "FoundStashEmpty" or "ExpeditionGoalCompleted";

    private ImmutableArray<PublishedSiteTag> PublishedTags(Observation[] observations, ImmutableArray<SurveyedPassage> surveyed)
    {
        var rooms = surveyed.SelectMany(p => new[] { p.From, p.To }).ToHashSet(StringComparer.Ordinal);
        if (observations.Any(o => o is { Action: "ReachedEntrance", Mapped: true } && o.Location == Mouth.Id))
            rooms.Add(Mouth.Id);
        var tags = ImmutableArray.CreateBuilder<PublishedSiteTag>();
        foreach (var room in new[] { Mouth, Fork, Recess, Bay }.Where(r => rooms.Contains(r.Id)))
            tags.Add(new(room.Id, room.Name, SiteTagKind.Room, room.Id));

        if (observations.Any(o => o.Subject == Dog.Id && o.Action is "MetBayDog" or "DogSurprisedParty"))
            tags.Add(new(Dog.Id, "Feral dog", SiteTagKind.Creature, Bay.Id));
        var mouse = observations.FirstOrDefault(o => o.Subject == Wandering.Id && o.Action is "SawQuarryMouse" or "HeardQuarryMouse");
        if (mouse != null) tags.Add(new(Wandering.Id, "Quarry mouse", SiteTagKind.Creature, mouse.Location));
        if (observations.Any(o => o.Subject == Pay.Id && o.Action is "FoundPayPouch" or "FoundTrayEmpty"))
            tags.Add(new(Pay.Id, "Loading tray", SiteTagKind.Feature, Bay.Id));
        if (observations.Any(o => o.Subject == Stash.Id && o.Action is "ExposedStash" or "FoundExposedStash"))
            tags.Add(new(Stash.Id, "Tally stash", SiteTagKind.Feature, Recess.Id));
        return tags.ToImmutable();
    }

    public long ReturnTick(long departure) => departure + Approach.OutwardWatches + 1 + Approach.HomewardWatches;

    public static TownState GatherRumours(TownState town)
    {
        var rumours = town.OpeningRumours;
        var dice = new Dice(town.CampaignSeed ^ unchecked((ulong)(town.Tick + 1) * 0xA0761D6478BD642FUL));
        var heard = town.RumourHistory.ToBuilder();
        int roll;
        do
        {
            roll = dice.Roll(6);
            if (roll > 4) break;
            long Weight(OpeningRumour entry) => heard.Any(h => h.Id == entry.Id) ? entry.RepeatWeight : entry.Weight;
            long ticket = dice.Roll(rumours.Sum(Weight));
            var selected = rumours.First(r => (ticket -= Weight(r)) <= 0);
            bool repeat = heard.Any(h => h.Id == selected.Id);
            bool exhausted = repeat && rumours.Where(r => r.Subject == selected.Subject).All(r => heard.Any(h => h.Id == r.Id));
            heard.Add(new(town.Tick + 1, selected.Id, repeat, exhausted));
        } while (roll == 1);
        return town with { RumourHistory = heard.ToImmutable() };
    }
}

public sealed record QuarryWorld(bool BayCleared, int DogStamina, int DogWounds, int? DogLastFightTick, bool StashExposed,
    ImmutableArray<string> ClaimedPickups)
{
    internal static QuarryWorld Initial(AuthoredQuarry site) => new(false, site.Dog.Stamina, site.Dog.Wounds, null, false, []);
}

public sealed record QuarryDelveRecord(QuarryWorld World, int Turns, int RemainingLight, int EncounterChecks,
    ImmutableArray<string> MappedPassages);
