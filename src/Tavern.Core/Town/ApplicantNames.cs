using System;
using System.Linq;
using Tavern.Core.Simulation;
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

    private const int TravellerChanceIn = 12;

    internal static (string Name, RecruitPortraitVariant PortraitVariant, string OriginId, int PortraitIndex) ForGenerated(
        HiringNamePack pack, ulong campaignSeed, int cohort, int slot, int cohortSize, HireKind kind = HireKind.Adventurer)
    {
        var cohortDice = new Dice(campaignSeed ^ unchecked((ulong)cohort * 0xD6E8FEB86659FD93UL));
        int firstSurname = cohortDice.Roll(pack.LocalFamilyNames.Length) - 1;
        int travellerSlot = cohortDice.Roll(TravellerChanceIn) == 1 ? cohortDice.Roll(cohortSize) - 1 : -1;
        var dice = new Dice(cohortDice.State ^ unchecked((ulong)slot * 0xA0761D6478BD642FUL));
        var portraitDice = new Dice(dice.State ^ 0x8EBC6AF09C88C6E3UL);
        var portrait = kind is HireKind.Linkboy or HireKind.Labourer || dice.Roll(2) == 1 ? Male : Female;
        int portraitIndex = portraitDice.Roll(GeneratedRecruitment.PortraitCount(kind, portrait));
        if (slot == travellerSlot)
        {
            string variant = portrait == Male ? "male" : "female";
            var travellers = pack.Travelers.Where(name => name.PortraitVariant == variant).ToArray();
            var traveller = travellers[dice.Roll(travellers.Length) - 1];
            return (traveller.FullName, portrait, traveller.OriginId, portraitIndex);
        }

        int surname = (int)((firstSurname + (long)pack.FamilyStride * slot) % pack.LocalFamilyNames.Length);
        string family = pack.LocalFamilyNames[surname];
        var givenNames = portrait == Male ? pack.LocalGivenNames.Male : pack.LocalGivenNames.Female;
        string name;
        do name = $"{givenNames[dice.Roll(givenNames.Length) - 1]} {family}";
        while (pack.ReservedIdentities.Contains(name));
        return (name, portrait, pack.LocalOriginId, portraitIndex);
    }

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
