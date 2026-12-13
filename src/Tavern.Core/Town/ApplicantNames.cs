using System;
using static Tavern.Core.Town.RecruitPortraitVariant;

namespace Tavern.Core.Town;

internal static class ApplicantNames
{
    private static readonly (string Name, RecruitPortraitVariant PortraitVariant)[] GivenNames =
    [
        ("Agnes", Female), ("Andreas", Male), ("Barbara", Female), ("Benedikt", Male),
        ("Christina", Female), ("Dorothea", Female), ("Elsbeth", Female), ("Eva", Female),
        ("Georg", Male), ("Greta", Female), ("Hanns", Male), ("Jakob", Male),
        ("Klara", Female), ("Konrad", Male), ("Leonhard", Male), ("Magdalena", Female),
        ("Margarethe", Female), ("Marx", Male), ("Matthias", Male), ("Oswald", Male),
        ("Peter", Male), ("Sabina", Female), ("Ursula", Female), ("Wolfgang", Male)
    ];

    private static readonly string[] FamilyNames =
    [
        "Auer", "Bachler", "Bader", "Eberl", "Egger", "Fink", "Fischer", "Gasser",
        "Gruber", "Haller", "Hofer", "Keller", "Kessler", "Kofler", "Mair", "Moser",
        "Pichler", "Rainer", "Sailer", "Schmid", "Schuster", "Steiner", "Wagner", "Zeller"
    ];

    internal static (string Name, RecruitPortraitVariant PortraitVariant) For(ulong campaignSeed, int cohort, int slot, int cohortSize)
    {
        // Walk the combinations in a seed-specific rotation. No gameplay stream is consumed.
        ulong ordinal = (ulong)(Math.Max(1, cohort) - 1) * (ulong)cohortSize + (ulong)slot;
        ulong given = (ordinal % (ulong)GivenNames.Length + campaignSeed % (ulong)GivenNames.Length)
            % (ulong)GivenNames.Length;
        ulong family = (ordinal / (ulong)GivenNames.Length + campaignSeed / (ulong)GivenNames.Length)
            % (ulong)FamilyNames.Length;
        var (name, portrait) = GivenNames[given];
        return ($"{name} {FamilyNames[family]}", portrait);
    }
}
