using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Tavern.Core.Simulation;
using Tavern.Core.Town;

namespace Tavern.Application;

internal static class BoundaryFile
{
    private const int Version = 1;
    private const string Rules = "town-1", Content = "town-fixtures-1";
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
        var save = JsonSerializer.Deserialize<Save>(stream, Options);
        if (save == null || save.SaveVersion != Version || save.RulesVersion != Rules || save.ContentVersion != Content)
            throw new InvalidDataException("Unsupported town save, rules or fixture version.");
        if (save.State == null || save.State.Tick < 0 || save.State.Negotiations == null ||
            save.State.Negotiations.Count > save.State.Tick ||
            save.State.Negotiations.Any(pair => !TownFixtures.Applicants.Any(a => a.Id == pair.Key) ||
                pair.Value == null || pair.Value.AcceptanceRoll is < 3 or > 18 ||
                pair.Value.MoraleRoll is < 3 or > 18 || !Enum.IsDefined(pair.Value.Terms)))
            throw new InvalidDataException("Invalid town state.");
        return save.State with { Negotiations = save.State.Negotiations.WithComparers(StringComparer.Ordinal) };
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
