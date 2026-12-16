using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Tavern.Core.Town;

public sealed record LocalGivenNames(ImmutableArray<string> Male, ImmutableArray<string> Female);
public sealed record TravelerName(string Given, string FamilyOrPatronymic, string OriginId, string PortraitVariant)
{
    internal string FullName => Given + " " + FamilyOrPatronymic;
}

public sealed record HiringNamePack(int SchemaVersion, string LocalOriginId, LocalGivenNames LocalGivenNames,
    ImmutableArray<string> LocalFamilyNames, ImmutableArray<TravelerName> Travelers, ImmutableArray<string> ReservedIdentities)
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    internal static readonly Lazy<HiringNamePack> Default = new(() =>
    {
        using var stream = typeof(HiringNamePack).Assembly.GetManifestResourceStream("sterzing_hiring_names.json") ??
            throw new InvalidOperationException("The built-in Sterzing hiring name pack is missing.");
        return Read(stream);
    });

    public static HiringNamePack Read(Stream stream)
    {
        try
        {
            var pack = JsonSerializer.Deserialize<HiringNamePack>(stream, Options);
            return pack is { IsValid: true } ? pack : throw new InvalidDataException("Invalid hiring name pack.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("Invalid hiring name file.", exception);
        }
    }

    [JsonIgnore]
    public bool IsValid =>
        SchemaVersion == 1 && !string.IsNullOrWhiteSpace(LocalOriginId) &&
        LocalGivenNames is { } given && ValidNames(given.Male) && ValidNames(given.Female) &&
        ValidNames(LocalFamilyNames) && LocalFamilyNames.Length >= 6 &&
        !ReservedIdentities.IsDefault && ReservedIdentities.All(name => !string.IsNullOrWhiteSpace(name)) &&
        !Travelers.IsDefaultOrEmpty &&
        Travelers.All(row => row != null && !string.IsNullOrWhiteSpace(row.Given) &&
            !string.IsNullOrWhiteSpace(row.FamilyOrPatronymic) && !string.IsNullOrWhiteSpace(row.OriginId) &&
            row.PortraitVariant is "male" or "female" && !ReservedIdentities.Contains(row.FullName)) &&
        Travelers.Any(row => row.PortraitVariant == "male") && Travelers.Any(row => row.PortraitVariant == "female") &&
        Travelers.DistinctBy(row => row.FullName, StringComparer.Ordinal).Count() == Travelers.Length &&
        LocalFamilyNames.All(family => HasUnreservedName(given.Male, family) && HasUnreservedName(given.Female, family));

    private bool HasUnreservedName(ImmutableArray<string> given, string family) =>
        given.Any(name => !ReservedIdentities.Contains(name + " " + family));

    private static bool ValidNames(ImmutableArray<string> names) =>
        !names.IsDefaultOrEmpty && names.All(name => !string.IsNullOrWhiteSpace(name)) &&
        names.Distinct(StringComparer.Ordinal).Count() == names.Length;

    // Keep at least six different surnames in a cohort, including in shorter author-supplied lists.
    internal int FamilyStride => LocalFamilyNames.Length % 7 == 0 && LocalFamilyNames.Length / 7 < 6 ? 1 : 7;
}
