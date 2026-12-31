using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json.Serialization;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;

namespace Tavern.Core.Town;

public sealed record PlayedScene(int Tick, string Id,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Reply = null);

// The campaign owns its edition of the writing. History stores only what was
// actually heard. Both the keeper level and the pair effects follow from it.
public sealed record PersonaJournal(PersonaBook Book, ImmutableArray<PlayedScene> History)
{
    public const int Maximum = 5;

    public int Level(string member) => Book.Dialogues.Count(d => d.Type == "plot" &&
        d.Members.Contains(member) && History.Any(h => h.Id == d.Id));

    public PersonaDialogue? Next(TownState town, string member, bool spend)
    {
        if (string.IsNullOrEmpty(member) || !town.IsVolunteer(member) || !town.ActiveHire(member) ||
            town.Status(member) != Whereabouts.InTown) return null;
        var health = town.TownCondition(member);
        if (health.Retired ? spend : !health.Mobile) return null;
        var available = Book.Dialogues.Where(d => d.Type != "pair" && d.Members.Contains(member));
        if (spend)
        {
            int level = Level(member);
            return level >= Maximum ? null :
                available.FirstOrDefault(d => d.Type == "plot" && d.Trigger == $"level-{level + 1}");
        }

        // Alternate categories, rotating alternatives separately for each watch.
        var watch = new TownClock(town.Tick).Watch.ToString().ToLowerInvariant();
        var minor = available.Where(d => d.Type == "minor").ToArray();
        var timely = available.Where(d => d.Type == "situational" && d.Trigger == watch).ToArray();
        var last = History.LastOrDefault(h => minor.Any(d => d.Id == h.Id) || timely.Any(d => d.Id == h.Id));
        var slot = timely.Length > 0 && (minor.Length == 0 || last == null || minor.Any(d => d.Id == last.Id))
            ? timely : minor;
        return slot.Length == 0 ? null : slot[History.Count(h => slot.Any(d => d.Id == h.Id)) % slot.Length];
    }

    public static TownState Play(TownState town, string member, bool spend, string? reply = null)
    {
        var journal = town.Conversations!;
        var scene = journal.Next(town, member, spend);
        if (scene == null || !scene.Accepts(reply)) throw new InvalidOperationException("Invalid conversation.");
        return town with { Conversations = journal with {
            History = journal.History.Add(new(town.Tick, scene.Id, reply)) } };
    }

    private static bool Together(Expedition trip, ReturnReport report, PersonaDialogue pair) =>
        report.JournalDelivery == null && report.Log.Any(o => o.Action is "Entered" or "CrossedEntrance" or "DungeonRoomMapped") &&
        pair.Members.All(id => trip.Entry.Roster.Contains(id) && report.Returned.Any(m => m.Id == id));

    // Use the same chronology for the live return and save validation. A
    // group gets one exchange, even when it brings all four adventurers.
    private IEnumerable<PlayedScene> PairScenes(TownState town)
    {
        var pairs = Book.Dialogues.Where(d => d.Type == "pair" && d.Members.All(town.IsVolunteer))
            .OrderBy(d => string.Join("/", d.Members), StringComparer.Ordinal).ToList();
        if (pairs.Count == 0) yield break;
        var arrivals = town.Expeditions.SelectMany(e => e.Entry.Reports.Select(r => (Trip: e, Report: r)))
            .OrderBy(a => a.Report.ReturnTick);
        foreach (var (trip, report) in arrivals)
        {
            var next = pairs.FirstOrDefault(d => Together(trip, report, d));
            if (next == null) continue;
            yield return new(report.ReturnTick, next.Id);
            pairs.Remove(next);
            if (pairs.Count == 0) yield break;
        }
    }

    public static TownState AtBoundary(TownState town)
    {
        if (town.Conversations is not { } journal ||
            !town.Expeditions.Any(e => e.Entry.Reports.Any(r => r.ReturnTick == town.Tick))) return town;
        var additions = journal.PairScenes(town).Where(s => s.Tick == town.Tick && !journal.History.Contains(s));
        return town with { Conversations = journal with { History = journal.History.AddRange(additions) } };
    }

    public IEnumerable<PersonaDialogue> BondsBefore(int departure) => Book.Dialogues.Where(d =>
        d.Type == "pair" && History.Any(h => h.Id == d.Id && h.Tick < departure));

    public bool ValidFor(TownState town)
    {
        if (!town.LinkedQuarries || Book == null || !Book.Valid() || History.IsDefault) return false;
        int previous = 0;
        var levels = new Dictionary<string, int>();
        var pairs = new List<PlayedScene>();
        foreach (var receipt in History)
        {
            if (receipt == null || receipt.Tick < previous || receipt.Tick > town.Tick ||
                Book.Dialogues.FirstOrDefault(d => d.Id == receipt.Id) is not { } scene ||
                !scene.Accepts(receipt.Reply) ||
                !scene.Members.All(id => town.IsVolunteer(id) && town.Negotiations[id].OfferTick <= receipt.Tick))
                return false;
            previous = receipt.Tick;
            if (scene.Type == "plot")
            {
                string member = scene.Members.Single();
                int level = levels.GetValueOrDefault(member) + 1;
                if (scene.Trigger != $"level-{level}" || receipt.Tick >= town.Tick) return false;
                levels[member] = level;
                previous++;
            }
            if (scene.Type == "situational" &&
                scene.Trigger != new TownClock(receipt.Tick).Watch.ToString().ToLowerInvariant()) return false;
            if (scene.Type == "pair") pairs.Add(receipt);
        }
        return pairs.SequenceEqual(PairScenes(town));
    }
}
