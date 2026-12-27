using System;
using System.Collections.Generic;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;
using Xunit;

namespace Tavern.Core.Tests;

public sealed class HostileDamageTests
{
    [Fact]
    public void LightAndHeavyAttacksChooseOppositeEndsOfEveryPair()
    {
        var pairs = new HashSet<(int, int)>();
        var reference = new Dice(27);
        var light = reference;
        var heavy = reference;
        for (int i = 0; i < 1024 && pairs.Count < 64; i++)
        {
            int first = reference.Roll(8);
            int second = reference.Roll(8);
            pairs.Add((first, second));
            Assert.Equal(Math.Min(first, second), HostileDamage.Roll(6, ref light));
            Assert.Equal(Math.Max(first, second), HostileDamage.Roll(10, ref heavy));
            Assert.Equal(reference.State, light.State);
            Assert.Equal(reference.State, heavy.State);
        }
        Assert.Equal(64, pairs.Count);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(8)]
    [InlineData(12)]
    public void OtherAttacksKeepTheirSingleDie(int faces)
    {
        var dice = new Dice(27);
        var reference = dice;
        for (int i = 0; i < 32; i++)
            Assert.Equal(reference.Roll(faces), HostileDamage.Roll(faces, ref dice));
        Assert.Equal(reference.State, dice.State);
    }
}
