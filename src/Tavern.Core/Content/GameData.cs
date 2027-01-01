using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Tavern.Core.Content;

// Paths are relative to content/ in the assembly that owns the book.
public static class GameData
{
    private const string Root = "content/";
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static string[] Files(string directory, Assembly? assembly = null)
    {
        string prefix = Root + directory + "/";
        return (assembly ?? typeof(GameData).Assembly).GetManifestResourceNames()
            .Where(name => name.StartsWith(prefix, StringComparison.Ordinal) &&
                name.EndsWith(".json", StringComparison.Ordinal) && name.IndexOf('/', prefix.Length) < 0)
            .Select(name => name[Root.Length..]).Order(StringComparer.Ordinal).ToArray();
    }

    public static T Read<T>(string path, Assembly? assembly = null)
    {
        using var stream = (assembly ?? typeof(GameData).Assembly).GetManifestResourceStream(Root + path)
            ?? throw new InvalidDataException($"Missing {Root}{path}.");
        try
        {
            using var document = JsonDocument.Parse(stream);
            CheckKeys(document.RootElement);
            if (document.RootElement.ValueKind != JsonValueKind.Null &&
                document.RootElement.Deserialize<T>(Options) is { } result) return result;
            throw new JsonException("Expected a non-null value.");
        }
        catch (JsonException error)
        {
            throw new InvalidDataException($"{Root}{path} {error.Message}", error);
        }
    }

    // System.Text.Json on .NET 8 otherwise accepts the last value silently.
    private static void CheckKeys(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Array)
            foreach (var item in element.EnumerateArray()) CheckKeys(item);
        if (element.ValueKind != JsonValueKind.Object) return;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (!seen.Add(property.Name)) throw new JsonException($"Duplicate key '{property.Name}'.");
            CheckKeys(property.Value);
        }
    }
}
