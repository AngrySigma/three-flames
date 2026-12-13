using System;

namespace Tavern.Core.Town;

internal static class ApplicantNames
{
    private static readonly string[] GivenNames =
    [
        "Agnes", "Andreas", "Barbara", "Benedikt", "Christina", "Dorothea", "Elsbeth", "Eva",
        "Georg", "Greta", "Hanns", "Jakob", "Klara", "Konrad", "Leonhard", "Magdalena",
        "Margarethe", "Marx", "Matthias", "Oswald", "Peter", "Sabina", "Ursula", "Wolfgang"
    ];

    private static readonly string[] FamilyNames =
    [
        "Auer", "Bachler", "Bader", "Eberl", "Egger", "Fink", "Fischer", "Gasser",
        "Gruber", "Haller", "Hofer", "Keller", "Kessler", "Kofler", "Mair", "Moser",
        "Pichler", "Rainer", "Sailer", "Schmid", "Schuster", "Steiner", "Wagner", "Zeller"
    ];

    internal static string For(ulong campaignSeed, int cohort, int slot, int cohortSize)
    {
        // Walk the combinations in a seed-specific rotation. No gameplay stream is consumed.
        ulong ordinal = (ulong)(Math.Max(1, cohort) - 1) * (ulong)cohortSize + (ulong)slot;
        ulong given = (ordinal % (ulong)GivenNames.Length + campaignSeed % (ulong)GivenNames.Length)
            % (ulong)GivenNames.Length;
        ulong family = (ordinal / (ulong)GivenNames.Length + campaignSeed / (ulong)GivenNames.Length)
            % (ulong)FamilyNames.Length;
        return $"{GivenNames[given]} {FamilyNames[family]}";
    }
}
