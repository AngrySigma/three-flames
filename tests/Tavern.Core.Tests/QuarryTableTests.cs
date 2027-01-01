using System.IO;
using System.Linq;
using System.Text.Json;
using Tavern.Core.Content;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;
using Xunit;

namespace Tavern.Core.Tests;

public sealed class QuarryTableTests
{
    private static readonly DungeonFurnishing Slot = new("ktt-cloakroom", 1, 1, 1, 1, 1, 1, 1, 1, 1, 0, 0);

    [Fact]
    public void Seed405KeepsItsRollSequenceAndNextDrawAcrossTheTableMove()
    {
        var dice = new Dice(405);
        LivingStatue[] expected =
        [
            new(18, 5, 1, 0, 6, 14, StatueEnchantment.None, 24, 0),
            new(14, 0, 1, 0, 1, 1, StatueEnchantment.None, 92, 0),
            new(18, 9, 3, 0, 12, 7, StatueEnchantment.Invulnerability, 44, 0),
            new(6, 12, 9, 0, 15, 10, StatueEnchantment.None, 44, 0)
        ];
        foreach (var statue in expected)
            Assert.Equal(statue, LivingStatue.Roll(ref dice));
        Assert.Equal(242678309088164959UL, dice.State);
    }

    [Theory]
    [InlineData(4, 7, "a copper-edged silver payment jeton")]
    [InlineData(5, 14, "a silver crescent clasp beside a blue collar strip")]
    [InlineData(6, 21, "three silver workshop pay pieces in a waxed wrapper")]
    public void SavedPocketFaceKeepsItsClaimAndText(int face, int price, string name)
    {
        var slot = Slot with { F = face };
        Assert.Equal(new DungeonPickup("ktt-table-cloakroom-find", name, Slot.Room, price,
            Hidden: true, Kind: "valuable"), slot.Find);
        Assert.Null(Slot.Find);
    }

    [Fact]
    public void SpecialDepositAndOrdinaryPaymentHaveSeparateIdsDespiteEqualPrices()
    {
        var special = new DungeonFurnishing(Slot.Room, 6, 0, 0, 0, 0, 0, 0, 0, 0, 3, 3);
        var payment = (Slot with { F = 4 }).Find!;
        Assert.Equal(new DungeonPickup("ktt-special-spare-number-find",
            "a silver deposit jeton with the superseded number", Slot.Room, payment.Silver,
            Hidden: true, Kind: "valuable"), special.Find);
        Assert.NotEqual(payment.Id, special.Find!.Id);
    }

    [Fact]
    public void AllPercentileBandsReadTheMatchingOfferingAndOnlyTheSwordGrantsEquipment()
    {
        var table = GameData.Read<JsonElement[]>("monsters/statue-offerings.json");
        var figure = new LivingStatue(9, 0, 7, 0, 1, 2, StatueEnchantment.None, 1, 0);
        foreach (int size in Enumerable.Range(1, 20))
        foreach (int roll in Enumerable.Range(1, 100))
        {
            var statue = figure with { SizeRoll = size, TreasureRoll = roll };
            var row = table.First(t => roll + 5 * statue.HitDice <= t.GetProperty("max").GetInt32());
            var item = (Slot with { CategoryRoll = 3, Living = statue }).Find!;
            Assert.Equal(row.GetProperty("silver").GetInt32(), item.Silver);
            Assert.Equal(row.GetProperty("name").GetString(), item.Name);
            Assert.Equal(row.TryGetProperty("magic_sword", out var flag) && flag.GetBoolean(), LivingStatue.IsSwordOffering(item));
            Assert.False(LivingStatue.IsSwordOffering(item with { Id = "other" }));
        }
    }

    [Fact]
    public void RestoredRollsLookUpTheSameSizeAndMultipleBlowsWithoutSavingTheTables()
    {
        const string saved = """
            {"SubjectRoll":19,"DetailRoll":3,"MaterialRoll":20,"PreciousRoll":4,"SizeRoll":19,
             "Wounds":22,"Enchantment":3,"TreasureRoll":86,"SpellRoll":0}
            """;
        var statue = JsonSerializer.Deserialize<LivingStatue>(saved)!;
        Assert.Equal((6, 4, 240), (statue.HitDice, statue.MaxAttacks, statue.Silver));
        Assert.Equal(JsonSerializer.Deserialize<JsonElement>(saved).EnumerateObject().Select(p => p.Name),
            JsonSerializer.SerializeToElement(statue).EnumerateObject().Select(p => p.Name));
        Assert.Equal(3, (statue with { Enchantment = StatueEnchantment.None }).MaxAttacks);
        Assert.Equal(5, (statue with { SubjectRoll = 20, DetailRoll = 1 }).MaxAttacks);
    }

    [Fact]
    public void SubjectDetailAndEnchantmentUseSeparateSavedFaces()
    {
        var statue = new LivingStatue(15, 0, 20, 4, 17, 15, StatueEnchantment.Mirror, 35, 2);
        Assert.Equal("We found an oversized rock crystal statue of an astrologer. " +
            "The stars on the staff formed a second, smaller sky.", statue.Description);
        Assert.Equal("The letters of a spell ran around the figure’s base.", statue.Inspection);
        Assert.Equal("Our reflections drew their bows against us.", statue.Sign);
        var opponent = statue.Opponent("id");
        Assert.Equal((4, 2, 1, 6), (opponent.HitDice, opponent.Defence, opponent.Armour, opponent.DamageDie));
        Assert.True((statue with { MaterialRoll = 17, PreciousRoll = 0 }).Material.Splinters);
    }

    [Fact]
    public void OccupiedLoopChangesTheTickAndRetainsTheWorkingHandOnReturn()
    {
        var held = new DungeonFurnishing("ktt-laundry", 4, 4, 6, 5, 5, 1, 1, 2, 1, 0, 0);
        var open = held with { Open = true };
        Assert.StartsWith("A stone worker pushes a block the length of one fold. Fine limestone", held.ArrivalText(true));
        Assert.EndsWith("The closed loop ticks under strain.", held.ArrivalText(true));
        Assert.EndsWith("The closed loop still holds the stroke.", held.ArrivalText(false));
        Assert.EndsWith("The workpiece ticks against its stop.", open.ArrivalText(true));
        Assert.EndsWith("The workpiece rests at its stop between strokes.", open.ArrivalText(false));
        Assert.Equal("A label identifies the household job: laundry worker.", open.LabelText());
    }

    [Fact]
    public void BrokenEditorInputsFailBeforeAnInvalidFaceCanBeUsed()
    {
        const string path = "encounters/quarry-furnishings.json";
        var shortList = Assert.Throws<InvalidDataException>(() =>
            QuarryTable.Rows<string>(path, "jobs", ["one"], 6, QuarryTable.Word));
        Assert.Contains(path, shortList.Message);
        Assert.Throws<InvalidDataException>(() => QuarryTable.Lines(path, " "));
        Assert.Throws<InvalidDataException>(() => QuarryTable.Template(path, "The {subject}.", "{job}"));
        Assert.Throws<InvalidDataException>(() => QuarryTable.Template(path, "{job} {typo}", "{job}"));
        Assert.Throws<JsonException>(() => new StatueSubject("guard", "spear", 8, "guard"));
        Assert.Throws<JsonException>(() => new StatueSubject("guard", "spear", 8, "1"));
    }
}
