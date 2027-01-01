using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json.Serialization;
using Tavern.Core.Content;
using Tavern.Core.Expeditions;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Core.Tests;

public sealed class GameDataTests
{
    // An assembly with a single editable record, without touching shared campaign data.
    private sealed class TestBook(string json) : Assembly
    {
        public override Stream? GetManifestResourceStream(string name) =>
            name == "content/demo/table.json" ? new MemoryStream(Encoding.UTF8.GetBytes(json)) : null;
    }

    private sealed record Example([property: JsonRequired] int BaseAmount);

    [Theory]
    [InlineData("[{\"base_amount\": 1, \"base_amount\": 2}]")]
    [InlineData("[{\"base_amount\": 1, \"extra\": 2}]")]
    [InlineData("[{\"Base_Amount\": 1}]")]
    [InlineData("[{}]")]
    [InlineData("null")]
    [InlineData("{")]
    public void StrictLoadingIdentifiesBadRecord(string json)
    {
        var error = Assert.Throws<InvalidDataException>(() =>
            GameData.Read<Example[]>("demo/table.json", new TestBook(json)));
        Assert.Contains("content/demo/table.json", error.Message);
    }

    [Fact]
    public void ReadsTheRequestedAssemblyAndSortsByContentPath()
    {
        Assert.Equal(17, GameData.Read<Example>("demo/table.json", new TestBook("""{"base_amount":17}""")).BaseAmount);
        Assert.Throws<InvalidDataException>(() => GameData.Read<Example>("demo/table.json"));
        Assert.Equal(new[] { "classes/cleric.json", "classes/fighter.json", "classes/labourer.json",
            "classes/linkboy.json", "classes/magic-user.json", "classes/specialist.json", "classes/warrior.json" },
            GameData.Files("classes"));
    }

    [Fact]
    public void CharacterClassAppliesItsProgressionAndSavingThrowBands()
    {
        var fighter = TownFixtures.Applicants.Single(a => a.Id == "fighter");
        var table = GameData.Read<ClassTable>("classes/fighter.json");
        Assert.Equal(table.BaseWounds, Condition.Initial(fighter, 4, false).MaxWounds);
        Assert.Equal(new SavingThrows(14, 12, 15, 13, 16), fighter.BaseSavingThrows);
        Assert.Equal(new SavingThrows(12, 10, 13, 11, 14), (fighter with { Level = 4 }).BaseSavingThrows);
        for (int level = 1; level < 6; level++)
            Assert.Equal(table.Experience[level - 1], ClassTable.For(fighter.Class).NextThreshold(level));
        Assert.Null(ClassTable.For(fighter.Class).NextThreshold(6));
        var edited = table with { Experience = table.Experience.SetItem(0, 2123) };
        edited.Validate("Fighter");
        Assert.Equal(2123, edited.NextThreshold(1));
        foreach (var bad in new[]
        {
            table with { Experience = [2000, 2000, 8000, 16000, 32000] },
            table with { WoundLevels = [4, 3] },
            table with { Saves = [table.Saves[0] with { Breath = 21 }] },
            table with { Saves = [table.Saves[1]] },
            table with { StaminaDie = 0 }
        })
            Assert.Throws<InvalidDataException>(() => bad.Validate("Fighter"));
    }

    [Fact]
    public void RejectsUnknownAndNumericEnumsAndDuplicateEquipment()
    {
        const string path = "characters/applicants.json";
        var profile = GameData.Read<RecruitmentProfile[]>(path)[0];
        Assert.Equal("fighter", profile.Id);
        foreach (var bad in new[]
        {
            profile with { Role = "melee" }, profile with { Kind = "0" },
            profile with { Equipped = [profile.Equipped[0], profile.Equipped[0]] },
            profile with { Equipped = [profile.Equipped[0] with { Load = "123" }] },
            profile with { Equipped = [profile.Equipped[0] with { MeleeWeapon = "sword" }] },
            profile with { Abilities = profile.Abilities! with { Intelligence = 19 } }
        })
            Assert.Throws<InvalidDataException>(() => bad.ToAdventurer(path));
    }

    [Fact]
    public void RejectsMissingSearchesInfiniteChainsAndUnreachableClasses()
    {
        var rules = GameData.Read<RecruitmentRules>("characters/recruitment.json");
        Assert.Equal(rules.AdvertisedFeeSechser, Hiring.ImprovedSearchFee);
        foreach (var (target, odds) in rules.TargetChances)
            Assert.Equal(odds, GeneratedRecruitment.Chance(target, false));
        Assert.Throws<InvalidDataException>(() => (rules with { PreferredFaces = rules.ClassDrawFaces }).Validate());
        Assert.Throws<InvalidDataException>(() => (rules with { AnyClass = rules.AnyClass with { AdvertisedMore = 6 } }).Validate());
        rules.TargetChances.Remove("Fighter");
        Assert.Throws<InvalidDataException>(() => rules.Validate());

        var classes = GameData.Read<GeneratedRecruitment.ClassWeight[]>("characters/class-weights.json");
        foreach (var row in classes)
            foreach (var key in row.Weights.Keys) row.Weights[key] = 0;
        var error = Assert.Throws<InvalidDataException>(() => GeneratedRecruitment.LoadWeights(classes));
        Assert.Contains("unreachable", error.Message);
        classes[1] = classes[0];
        Assert.Throws<InvalidDataException>(() => GeneratedRecruitment.LoadWeights(classes));
    }
}
