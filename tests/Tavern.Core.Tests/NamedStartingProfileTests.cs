using System.Linq;
using Tavern.Core.Simulation;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Core.Tests;

public sealed class NamedStartingProfileTests
{
    [Theory]
    [InlineData(4)]
    [InlineData(121)]
    [InlineData(1555)]
    public void FreshAcceptanceGivesEachVolunteerTheirOwnScores(int seed)
    {
        Adventurer Accept(string id, AbilityScores scores, int places)
        {
            var opening = TownState.New((ulong)seed) with
            {
                Tick = 4, GeneratedRecruitmentEnabled = true,
                Introductions = new() { Shown = [id], Current = id, LastMorning = 4 }
            };
            Assert.Empty(Introductions.Answer(opening, false).ApplicantProfiles);
            var accepted = Introductions.Answer(opening, true);
            Assert.Equal(opening.TownRandom, accepted.TownRandom);
            var volunteer = accepted.ApplicantProfiles[id];
            Assert.Equal(scores, volunteer.Abilities);
            Assert.Equal(places, Retainers.Allowance(volunteer));
            Assert.Equal(1, volunteer.Level);
            Assert.True(volunteer.AuthoredPersona);
            Assert.Equal(Introductions.Find(id)!.Name, volunteer.Name);
            Assert.Equal(TownFixtures.FindApplicant(id)!.Class, volunteer.Class);
            return volunteer;
        }

        Accept("fighter", new(16, 10, 13, 12, 14, 8), 0);
        var specialist = Accept("specialist", new(10, 14, 8, 16, 12, 13), 2);
        Assert.Equal(4, specialist.SkillIncreases.Values.Sum());
        Assert.Equal(2, specialist.SkillIncreases[SpecialistSkill.Tinkering]);
        Assert.Equal(1, specialist.SkillIncreases[SpecialistSkill.Search]);
        Assert.Equal(1, specialist.SkillIncreases[SpecialistSkill.Stealth]);
        var scholar = Accept("scholar", new(8, 16, 13, 14, 10, 12), 1);
        Assert.Equal(TownFixtures.FindApplicant("scholar", (ulong)seed)!.Spellbook.ToArray(), scholar.Spellbook.ToArray());
        Accept("cleric", new(12, 10, 16, 8, 14, 13), 2);
    }

    [Fact]
    public void VeteranProfileLeavesClassLevelAndAvailabilityToFutureContent()
    {
        var template = TownFixtures.FindApplicant("fighter")! with { Level = 3 };
        var veteran = NamedStartingProfile.Ingrid.ApplyTo(template);
        Assert.Equal(template with { Abilities = new(16, 12, 17, 14, 16, 18) }, veteran);
        Assert.Equal(1, AbilityScores.Modifier(veteran.Abilities.Agility));
        Assert.Equal(4, Retainers.Allowance(veteran));
        Assert.False(veteran.SkillIncreases.ContainsKey(SpecialistSkill.Tinkering));
        Assert.False(veteran.SkillIncreases.ContainsKey(SpecialistSkill.SleightOfHand));
        foreach (var id in new[] { "ingrid", "elsbeth" })
        {
            Assert.Null(Introductions.Find(id));
            Assert.Null(TownFixtures.FindApplicant(id));
        }
    }
}
