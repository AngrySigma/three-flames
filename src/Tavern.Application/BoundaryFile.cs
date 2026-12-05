using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;
using Tavern.Core.Town;

namespace Tavern.Application;

internal static class BoundaryFile
{
    private const int Version = 2;
    private const string Rules = "expedition-1", Content = "quarry-fixtures-1";
    private sealed record Save(int SaveVersion, string RulesVersion, string ContentVersion, TownState State);

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        WriteIndented = true
    };

    internal static TownState Read(string path)
    {
        using var stream = File.OpenRead(path);
        using var document = JsonDocument.Parse(stream);
        var save = document.RootElement.Deserialize<Save>(Options);
        bool legacy = save is { SaveVersion: 1, RulesVersion: "town-1", ContentVersion: "town-fixtures-1" };
        if (save == null || (!legacy && (save.SaveVersion != Version || save.RulesVersion != Rules || save.ContentVersion != Content)))
            throw new InvalidDataException("Unsupported town save, rules or fixture version.");
        if (save.State == null || save.State.Tick < 0 || save.State.Negotiations == null ||
            save.State.Negotiations.Any(pair => TownFixtures.FindApplicant(pair.Key) == null ||
                pair.Value == null || pair.Value.AcceptanceRoll is < 3 or > 18 ||
                pair.Value.MoraleRoll is < 3 or > 18 || !Enum.IsDefined(pair.Value.Terms)))
            throw new InvalidDataException("Invalid town state.");
        if (legacy)
        {
            // Existing hires, private rolls and the already-spent watches survive.
            // The first new search uses the old fixture identities.
            return save.State with { Expeditions = [], Search = RecruitmentPhase.Unsearched, SearchNumber = 0,
                Negotiations = save.State.Negotiations.WithComparers(StringComparer.Ordinal) };
        }
        var stateJson = document.RootElement.GetProperty("state");
        if (!stateJson.TryGetProperty("expeditions", out _) || !stateJson.TryGetProperty("search", out _) ||
            !stateJson.TryGetProperty("search_number", out _) || !Enum.IsDefined(save.State.Search) ||
            save.State.SearchNumber < 0 || (save.State.SearchNumber == 0) != (save.State.Search == RecruitmentPhase.Unsearched) ||
            save.State.Expeditions.IsDefault || !ValidExpeditions(save.State))
            throw new InvalidDataException("Invalid recruitment or expedition boundary.");
        return save.State with { Negotiations = save.State.Negotiations.WithComparers(StringComparer.Ordinal) };
    }

    private static bool ValidExpeditions(TownState state)
    {
        var ids = new System.Collections.Generic.HashSet<string>();
        var supplies = new System.Collections.Generic.HashSet<string>();
        int lastDeparture = 0, activeParties = 0;
        foreach (var trip in state.Expeditions)
        {
            if (trip?.Entry is not { } entry || entry.DepartureTick <= lastDeparture || entry.DepartureTick > state.Tick ||
                entry.Destination != Expedition.Quarry || !Enum.IsDefined(entry.Order) || entry.Roster.IsDefaultOrEmpty ||
                entry.Roster.Distinct().Count() != entry.Roster.Length || entry.Roster.Any(id => id == null || !state.IsHired(id)) ||
                entry.Reports.IsDefault || entry.Disappeared.IsDefault || trip.UsedSupplies.IsDefault)
                return false;
            lastDeparture = entry.DepartureTick;
            if (trip.Main != null) activeParties++;
            foreach (string item in trip.UsedSupplies)
                if (!AvailableItem(item)) return false;
            foreach (var group in new[] { trip.Main, trip.Fugitive }.OfType<TravelGroup>())
            {
                if (!Enum.IsDefined(group.Activity) || group.Members.IsDefault ||
                    (group.Members.IsEmpty && group.Activity != Activity.Stranded) || group.Log.IsDefault ||
                    group.Log.Any(o => o == null) || (group.Activity != Activity.Stranded && group.WatchesLeft <= 0))
                    return false;
                foreach (var member in group.Members)
                    if (!ValidMember(member) || !entry.Roster.Contains(member.Id) || !ids.Add(member.Id) ||
                        member.Supplies.Any(s => !AvailableItem(s))) return false;
            }
            foreach (var report in entry.Reports)
                if (report == null || report.Log.IsDefault || report.Log.Any(o => o == null) || report.Missing.IsDefault ||
                    report.ReturnTick < entry.DepartureTick || report.ReturnTick > state.Tick || report.Returned.IsDefaultOrEmpty ||
                    report.Returned.Any(m => !ValidMember(m) || !entry.Roster.Contains(m.Id))) return false;
        }
        return activeParties <= 1;

        bool AvailableItem(string id) => TownFixtures.Supplies.Any(i => i.Id == id) && supplies.Add(id);
        static bool ValidMember(Traveller member) => member?.Health is { } h && h.MaxStamina > 0 && h.MaxWounds > 0 &&
            h.Stamina >= 0 && h.Stamina <= h.MaxStamina && h.Wounds <= h.MaxWounds && !member.Supplies.IsDefault;
    }

    internal static void Write(string path, TownState state)
    {
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, new Save(Version, Rules, Content, state), Options);
                stream.Flush(flushToDisk: true);
            }
            if (File.Exists(path)) File.Replace(temporary, path, path + ".bak");
            else File.Move(temporary, path);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
