using System;
using System.IO;
using System.Linq;
using Tavern.Core.Content;
using Tavern.Core.Simulation;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Core.Tests;

public sealed class SpellCatalogueTests
{
    private static SpellEntry[][] Books() => [.. Enumerable.Range(1, 3)
        .Select(tier => GameData.Read<SpellEntry[]>($"spells/wizard-{tier}.json"))];
    private static SpellEntry[] Prayers() => GameData.Read<SpellEntry[]>("spells/cleric-1.json");

    [Fact]
    public void CatalogueFeedsResearchMiraclesAndContextWithoutChangingPreparationEligibility()
    {
        var books = Books();
        Assert.Equal(new[] { 13, 3, 3 }, books.Select(tier => tier.Length));
        for (int i = 0; i < books.Length; i++)
            foreach (var row in books[i])
            {
                Assert.Equal(i + 1, WizardResearch.SpellLevel(row.Name));
                Assert.Equal(row.Context, SpellPreparation.Context(row.Name));
                Assert.True(SpellPreparation.Supported(row.Name));
                Assert.Equal(row.Name is not ("Water Breathing" or "Dispel Magic"), SpellPreparation.CanStudy(row.Name));
            }
        Assert.Equal(Prayers().Select(row => row.Name), SpellPreparation.Miracles);
        foreach (var row in Prayers())
        {
            Assert.Equal(0, WizardResearch.SpellLevel(row.Name));
            Assert.Equal(row.Context, SpellPreparation.Context(row.Name));
        }
        Assert.False(SpellPreparation.Supported("light"));
        Assert.False(SpellPreparation.CanStudy("Fireball"));
        Assert.Equal("Exploration", SpellPreparation.Context("Unknown"));
    }

    [Fact]
    public void StartingDrawKeepsTheOriginalFirstTierOrderAndUsesTwoRolls()
    {
        var actual = new Dice(55);
        var expected = new Dice(55);
        var pool = Books()[0].Select(row => row.Name).ToList();
        string first = pool[expected.Roll(pool.Count) - 1];
        pool.Remove(first);
        string second = pool[expected.Roll(pool.Count) - 1];
        Assert.Equal(new[] { first, second }, WizardResearch.StartingBook(ref actual));
        Assert.Equal(expected.State, actual.State);
    }

    [Fact]
    public void AcceptsRevisedCopyAndWizardTiersButRejectsUnsupportedIdsOrBrokenBooks()
    {
        var books = Books();
        var prayers = Prayers();
        books[1][0] = books[1][0] with { Context = "Under cover" };
        (books[1][0], books[2][1]) = (books[2][1], books[1][0]);
        var edited = new SpellCatalogue(books, prayers);
        Assert.Equal(3, edited.WizardLevel("Invisibility"));
        Assert.Equal("Under cover", edited.Context("Invisibility"));
        Assert.Equal(2, WizardResearch.SpellLevel("Invisibility"));
        Assert.Throws<InvalidDataException>(() => new SpellCatalogue(books, prayers[1..]));
        Assert.Throws<InvalidDataException>(() => new SpellCatalogue(books, [.. prayers, prayers[0]]));
        Assert.Throws<InvalidDataException>(() => new SpellCatalogue(books, [prayers[0] with { Context = " " }, .. prayers[1..]]));
        books[1][0] = books[1][0] with { Name = "Fireball" };
        Assert.Throws<InvalidDataException>(() => new SpellCatalogue(books, prayers));
        books[0] = [books[0][0]];
        Assert.Throws<InvalidDataException>(() => new SpellCatalogue(books, prayers));
    }
}
