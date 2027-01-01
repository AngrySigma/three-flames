using System;
using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;
using Tavern.Core.Town;

namespace Tavern.Application;

public enum JournalAccountKind { Main, Side, Recovered }

public sealed record JournalWatch(TownClock Time, ImmutableArray<string> Lines);
public sealed record JournalDay(int Number, ImmutableArray<JournalWatch> Watches);
public sealed record JournalRecoveryCredit(string? FinderName, string? LastBearerName, TownClock FinderDeparture);

public sealed record JournalAccount(JournalAccountKind Kind, string Destination, TownClock Arrival,
    ImmutableArray<JournalDay> Days, JournalRecoveryCredit? Recovery)
{
    public string Heading => Kind switch
    {
        JournalAccountKind.Side => "Side account",
        JournalAccountKind.Recovered => "Recovered journal",
        _ => "Main account"
    };
}

public static partial class JournalProse
{
    private sealed record Labels(string? Destination, string? Town, bool Quarry, QuarrySiteKnowledge? Site,
        Func<string?, string?> Person, Func<int?, string?> Departure, Func<Observation, string?> Find);

    /// <summary>Render a published account in its saved witness order. An unknown or unpublished report returns null.</summary>
    /// <param name="view">The public tavern snapshot.</param>
    /// <param name="reference">The departure and zero-based report index in the snapshot's library.</param>
    /// <param name="actorLabel">Optional player-facing label override for a current or former hire.</param>
    public static JournalAccount? Render(TavernView view, ReportReference reference, Func<string, string?>? actorLabel = null)
    {
        var entry = view.Library.FirstOrDefault(e => e.DepartureTick == reference.DepartureTick);
        if (entry == null || reference.ReportIndex < 0 || reference.ReportIndex >= entry.Reports.Length) return null;
        var report = entry.Reports[reference.ReportIndex];
        var destination = view.Destinations.FirstOrDefault(d => d.Id == entry.Destination);
        var site = AccountMap(destination?.SiteKnowledge, report);
        string? Person(string? id)
        {
            if (id == null || view.HireName(id) is not { } name) return null;
            return Nonblank(actorLabel?.Invoke(id)) ?? name;
        }

        string? Departure(int? tick) =>
            tick is int departure && view.Library.Any(e => e.DepartureTick == departure)
                ? Date(new TownClock(departure)) : null;
        string? Find(Observation observation)
        {
            if (observation.Subject == null) return null;
            // Keep the names attached to this account's witnessed finds even if later parties learn more.
            if (observation.Subject == "thuins-haulers-pay" ||
                report.Log.Any(o => o.Subject == observation.Subject && o.Action == "FoundPayPouch"))
                return "the hauler’s pay pouch";
            if (observation.Subject == "thuins-tally-stash" ||
                report.Log.Any(o => o.Subject == observation.Subject && o.Action is "ExposedStash" or "FoundExposedStash"))
                return "the tally stash";
            return observation.Subject switch
            {
                "small-site-coins" => "the coins",
                "small-site-book" => "the book",
                "small-site-cup" => "the cup",
                "quarry-coin-hoard" => "the hoard",
                "quarry-magic-sword" => "the sword",
                _ => null
            };
        }

        string? destinationInSentence = entry.Destination switch
        {
            Expedition.Quarry => "the old quarry",
            SmallSite.Id => "the small site",
            _ => destination?.Name
        };
        var labels = new Labels(destinationInSentence, view.TownName, entry.Destination == Expedition.Quarry || site != null,
            site, Person, Departure, Find);
        var described = new System.Collections.Generic.HashSet<(string Id, string Text)>();
        var days = ImmutableArray.CreateBuilder<JournalDay>();
        for (int ordinal = 0; ordinal < report.Log.Length;)
        {
            int day = new TownClock(report.Log[ordinal].Tick).DayIndex;
            var watches = ImmutableArray.CreateBuilder<JournalWatch>();
            do
            {
                var watch = new TownClock(report.Log[ordinal].Tick);
                var lines = ImmutableArray.CreateBuilder<string>();
                do
                {
                    var observation = report.Log[ordinal];
                    bool lastBearerDeath = ordinal == report.Log.Length - 1 && observation.Action == "Died" &&
                        report.JournalDelivery is { } recovered && recovered.BearerId == observation.Actor;
                    string line = Line(observation, entry.DepartureTick, ordinal, labels, lastBearerDeath);
                    // A primary cue has the passage ID plus "-cue". Only abbreviate
                    // surveys whose precise cue this same account already described.
                    if (observation.Action == "DungeonCue" && observation.Subject is string cue)
                        described.Add((cue, line));
                    if (observation.Action == "DungeonPassageMapped" &&
                        described.Contains((observation.Subject + "-cue", line)))
                        line = "We marked the passage on our map.";
                    if (observation.Opening is { Ambush: false } opening) line += " " + opening.Account;
                    lines.Add(line);
                    ordinal++;
                } while (ordinal < report.Log.Length && report.Log[ordinal].Tick == watch.Tick);
                watches.Add(new(watch, lines.ToImmutable()));
            } while (ordinal < report.Log.Length && new TownClock(report.Log[ordinal].Tick).DayIndex == day);
            days.Add(new(day + 1, watches.ToImmutable()));
        }

        var delivery = report.JournalDelivery;
        var kind = delivery != null ? JournalAccountKind.Recovered : report.SideReport ? JournalAccountKind.Side : JournalAccountKind.Main;
        var recovery = delivery == null ? null : new JournalRecoveryCredit(Person(delivery.FinderId), Person(delivery.BearerId),
            new TownClock(delivery.FinderDepartureTick));
        return new(kind, destination?.Name ?? "Expedition", new TownClock(report.ReturnTick), days.ToImmutable(), recovery);
    }

    public static string Date(TownClock time) => $"Day {time.DayIndex + 1}, {time.Watch}";

    private static string? Nonblank(string? label) => string.IsNullOrWhiteSpace(label) ? null : label;

    private static QuarrySiteKnowledge? AccountMap(QuarrySiteKnowledge? site, ReturnReport report)
    {
        if (site == null) return null;
        var mapped = report.Log.Where(o => o.Mapped).ToArray();
        var passages = site.SurveyedPassages.Where(p => mapped.Any(o => o.Action == "MappedPassage" && o.Subject == p.Id))
            .ToImmutableArray();
        var rooms = mapped.Select(o => o.Location).Concat(passages.SelectMany(p => new[] { p.From, p.To }))
            .ToHashSet(StringComparer.Ordinal);
        // A later expedition's survey does not rewrite a room description in an older account.
        return site with
        {
            SurveyedPassages = passages,
            PublishedTags = site.PublishedTags.Where(t => t.Kind == SiteTagKind.Room && rooms.Contains(t.Id)).ToImmutableArray()
        };
    }

    private static string? Place(string? id, QuarrySiteKnowledge? site)
    {
        var room = site?.PublishedTags.FirstOrDefault(t => t.Kind == SiteTagKind.Room && t.Id == id);
        return room?.Name switch
        {
            "Mouth" => "the quarry mouth",
            "Cart Fork" => "the Cart Fork",
            "Tally Recess" => "the Tally Recess",
            "Loading Bay" => "the loading bay",
            { } name => name,
            _ => id switch
            {
                "town" or "sterzing" => "town",
                "quarry-entrance" => "the quarry entrance",
                "quarry-fork" or SmallSite.Fork => "the fork",
                "old-gallery" => "the gallery",
                "lower-passage" => "the lower passage",
                "spillway" => "the spillway",
                "old-kiln" => "the old kiln",
                SmallSite.Entrance => "the entrance",
                SmallSite.Door => "the door",
                SmallSite.Chamber => "the chamber",
                _ => null
            }
        };
    }

    private static string? Supply(string? id) => id == null ? null : PlaytestEconomy.SupplyKind(id) switch
    {
        "torch" => "a torch",
        "rations" => "a ration",
        "rope" => "a rope",
        "lantern" => "the lantern",
        "lamp-oil" => "a flask of lamp oil",
        "pole" => "a pole",
        "shield" => "a shield",
        _ => null
    };

    private static uint Occurrence(int departure, int ordinal)
    {
        // Original departure and saved ordinal are identical in a shared prefix, even after delivery.
        uint key = unchecked((uint)departure * 0x9E3779B9u + (uint)ordinal);
        key = unchecked((key ^ (key >> 16)) * 0x21F0AAADu);
        return key ^ (key >> 15);
    }
}
