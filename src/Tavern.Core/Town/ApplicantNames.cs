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

    // Period source lists: design/sterzing_hiring_names.md. Keep the legacy rotation below for old campaigns.
    private static readonly string[] LocalMaleNames =
    [
        "Jeronime", "Jörg", "Kaspar", "Lorenz", "Sigmund", "Gilg",
        "Lienhart", "Thoman", "Urban", "Christian", "Balthasar", "Franz",
        "Klaus", "Lukas", "Nikolaus", "Hans", "Peter", "Heinrich",
        "Paul", "Augustin", "Bartl", "Jakob", "Martin", "Sebastian",
        "Wolfgang", "Andreas", "Christof", "Michael", "Ruprecht", "Georg",
        "Hildebrand", "Philipp", "Gregor", "Stefan", "Ulrich", "Ludwig",
        "Matthäus", "Melchior", "Oswald", "Simon"
    ];

    private static readonly string[] LocalFemaleNames =
    [
        "Magdalena", "Elsbeth", "Dorothea", "Anna", "Katharina", "Leonora",
        "Maria", "Margreth", "Salome", "Ursula", "Juliana", "Klara",
        "Agatha", "Eva", "Helena", "Regina", "Veronika", "Ismeria",
        "Martha", "Agnes", "Apollonia", "Christina", "Felicitas", "Justina",
        "Lucia"
    ];

    private static readonly string[] LocalFamilyNames =
    [
        "Gasteiner", "Gstürner", "Heuerling", "Kessler", "Schernperger", "Türing",
        "Winkler", "Gatt", "Halder", "Hüngerle", "Kastner", "Schontzner",
        "Stöckl", "Weinolt", "Huetter", "Larcher", "Pacher", "Riederer",
        "Steuxner", "Luschn", "Mair", "Pauhofer", "Peckh", "Sinibl",
        "Stämpffl", "Triendl", "Kolb", "Leitner", "Malger", "Stibnitzer",
        "Haindler", "Putzer", "Rach", "Tschukkh", "Freywagen", "Gley",
        "Kalchschmid", "Krälinger", "Peer", "Weber", "Wohlgeschaffen", "Fröhlich",
        "Perckhamer", "Rattgeb", "Zill", "Egger", "Häckhl", "Kammerlander",
        "Schmidt", "Werndl", "Haller", "Knöbelsberger", "Messing", "Murnauer",
        "Pölsterl", "Treibseisen", "Erching", "Moosmüller", "Zetl", "Gänsl",
        "Ginzhaimer", "Graber", "Grasspeintner", "Heller", "Huber", "Moser",
        "Prenner", "Söll", "Straub", "Ecker", "Staudinger", "Streun",
        "Walch", "Wirtl", "Feirabent", "Freitag", "Hinterburger", "Jordan",
        "Kaltenegger", "Märkl", "Oberpollinger", "Penn", "Pfraumbaumer", "Player",
        "Schneider"
    ];

    private static readonly (string Name, RecruitPortraitVariant PortraitVariant, string OriginId)[] TravellerNames =
    [
        ("Giacomo Fasoli", Male, "trentino"),
        ("Sebastiano Dalponte", Male, "trentino"),
        ("Pietro Dorigato", Male, "trentino"),
        ("Nicolò Coret", Male, "trentino"),
        ("Anna Malfer", Female, "trentino"),
        ("Dorotea Scutelli", Female, "trentino"),
        ("Caterina Simoni", Female, "trentino"),
        ("Margherita Bonadiman", Female, "trentino"),
        ("Lutje Blome", Male, "lower-elbe"),
        ("Barthold Hennyge", Male, "lower-elbe"),
        ("Claus Lutze", Male, "lower-elbe"),
        ("Albert Gudenrath", Male, "lower-elbe"),
        ("Beke Semmelhake", Female, "lower-elbe"),
        ("Gretke Holser", Female, "lower-elbe"),
        ("Ilsebe Mynrike", Female, "lower-elbe"),
        ("Katryne Visselhovet", Female, "lower-elbe"),
        ("Jens Olsen", Male, "danish-lands"),
        ("Iver Madsen", Male, "danish-lands"),
        ("Torkel Hansen", Male, "danish-lands"),
        ("Adser Terkilsen", Male, "danish-lands"),
        ("Astrid Pedersdatter", Female, "danish-lands"),
        ("Else Hansdatter", Female, "danish-lands"),
        ("Cecilie Nielsdatter", Female, "danish-lands"),
        ("Bodil Jensdatter", Female, "danish-lands"),
        ("Rudolf Blarer", Male, "zurich"),
        ("Ulrich Mörner", Male, "zurich"),
        ("Elsi Schärer", Female, "zurich"),
        ("Agatha Bühlmeier", Female, "zurich")
    ];

    private const int TravellerChanceIn = 12;

    internal static (string Name, RecruitPortraitVariant PortraitVariant, string OriginId, int PortraitIndex) ForGenerated(
        ulong campaignSeed, int cohort, int slot, int cohortSize, bool maleOnly = false)
    {
        var cohortDice = new Dice(campaignSeed ^ unchecked((ulong)cohort * 0xD6E8FEB86659FD93UL));
        int firstSurname = cohortDice.Roll(LocalFamilyNames.Length) - 1;
        int travellerSlot = cohortDice.Roll(TravellerChanceIn) == 1 ? cohortDice.Roll(cohortSize) - 1 : -1;
        var dice = new Dice(cohortDice.State ^ unchecked((ulong)slot * 0xA0761D6478BD642FUL));
        var portraitDice = new Dice(dice.State ^ 0x8EBC6AF09C88C6E3UL);
        int portraitIndex = portraitDice.Roll(2);
        var portrait = maleOnly || dice.Roll(2) == 1 ? Male : Female;
        if (slot == travellerSlot)
        {
            var travellers = TravellerNames.Where(name => name.PortraitVariant == portrait).ToArray();
            var traveller = travellers[dice.Roll(travellers.Length) - 1];
            return (traveller.Name, traveller.PortraitVariant, traveller.OriginId, portraitIndex);
        }

        int surname = (int)((firstSurname + 7L * slot) % LocalFamilyNames.Length);
        var givenNames = portrait == Male ? LocalMaleNames : LocalFemaleNames;
        string given;
        do given = givenNames[dice.Roll(givenNames.Length) - 1];
        while (given == "Elsbeth" && LocalFamilyNames[surname] == "Leitner");
        return ($"{given} {LocalFamilyNames[surname]}", portrait, "wipptal", portraitIndex);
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
