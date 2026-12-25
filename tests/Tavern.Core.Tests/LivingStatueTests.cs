using System;
using System.Collections.Generic;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;
using Xunit;

namespace Tavern.Core.Tests;

public sealed class LivingStatueTests
{
    [Theory]
    [InlineData("ktt-cloakroom", "a ruby the size of a hen’s egg")]
    [InlineData("ktt-baths", "the silver chariot of the bath races")]
    [InlineData("ktt-laundry", "a coronation robe sewn with pearls")]
    public void SpecialTreasureBelongsToTheRoomAboveTheSwordBand(string room, string expected)
    {
        var statue = new LivingStatue(9, 0, 7, 0, 20, 28, StatueEnchantment.None, 85, 0);
        var slot = new DungeonFurnishing(room, 4, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0) { Living = statue };
        Assert.Equal(240, slot.Find!.Silver); // 85 + 40 = 125
        var special = slot with { Living = statue with { TreasureRoll = 86 } };
        var find = Assert.IsType<DungeonPickup>(special.Find);
        Assert.Equal((expected, room, 400), (find.Name, find.Room, find.Silver));
    }

    [Fact]
    public void PercentileBonusChangesTheBandWithoutMultiplyingTheReward()
    {
        var statue = new LivingStatue(1, 1, 3, 0, 1, 3, StatueEnchantment.None, 30, 0);
        Assert.Equal(10, statue.Silver); // 30 + 5 = 35
        Assert.Equal(20, (statue with { TreasureRoll = 31 }).Silver);
        Assert.Equal(20, (statue with { SizeRoll = 6 }).Silver); // 30 + 15 = 45
        Assert.Equal(35, (statue with { SizeRoll = 20 }).Silver); // 30 + 40 = 70
        int total = 0;
        for (int size = 1; size <= 20; size++)
            for (int roll = 1; roll <= 100; roll++)
                total += (statue with { SizeRoll = size, TreasureRoll = roll }).Silver;
        Assert.Equal(57.7m, total / 2000m);
    }

    [Fact]
    public void AllShapesAndMaterialsCanRollAndMonumentalResultsCanRepeat()
    {
        var dice = new Dice(405);
        var subjects = new HashSet<(int, int)>();
        var materials = new HashSet<(int, int)>();
        var enchantments = new HashSet<StatueEnchantment>();
        int human = 0, monumental = 0, enchanted = 0;
        bool lastMonumental = false, consecutive = false;
        for (int i = 0; i < 20000; i++)
        {
            var statue = LivingStatue.Roll(ref dice);
            int subject = statue.SubjectRoll switch { <= 8 => 1, 18 => 17, _ => statue.SubjectRoll };
            subjects.Add((subject, statue.DetailRoll));
            materials.Add((statue.MaterialRoll, statue.PreciousRoll));
            enchantments.Add(statue.Enchantment);
            if (statue.Enchantment != StatueEnchantment.None) enchanted++;
            if (statue.HitDice == 3) human++;
            if (statue.HitDice == 8) monumental++;
            consecutive |= lastMonumental && statue.HitDice == 8;
            lastMonumental = statue.HitDice == 8;
            Assert.InRange(statue.Wounds, 1, statue.HitDice == 1 ? 4 : 6 * statue.HitDice);
            Assert.InRange(statue.Silver, 10, 400);
            Assert.InRange(statue.MaxAttacks, 1, 5);
        }
        Assert.Equal(44, subjects.Count);
        Assert.Equal(25, materials.Count); // 19 direct roll values and 6 precious subrolls
        Assert.Equal(Enum.GetValues<StatueEnchantment>().Length, enchantments.Count);
        Assert.InRange(enchanted, 3000, 3700);
        Assert.InRange(human, 10500, 11500);
        Assert.InRange(monumental, 880, 1120);
        Assert.True(consecutive);
    }
}
