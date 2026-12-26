using System.Collections.Generic;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;
using Xunit;

namespace Tavern.Core.Tests;

public sealed class CombatOpeningTests
{
    [Fact]
    public void RollInitiativeOnlyForAlertPartiesAndKeepTies()
    {
        var dice = new Dice(8);
        var reference = dice;
        var faces = new HashSet<int>();
        var leads = new HashSet<int>();
        for (int i = 0; i < 120; i++)
        {
            var roll = CombatOpening.Roll(ref dice);
            int face = reference.Roll(6);
            faces.Add(face);
            Assert.True(roll.Valid);
            Assert.Equal(face <= 2, roll.Ambush);
            if (face > 2)
            {
                Assert.Equal(reference.Roll(6), roll.Party);
                Assert.Equal(reference.Roll(6), roll.Opponents);
                leads.Add(roll.Party.CompareTo(roll.Opponents));
            }
            Assert.Equal(reference.State, dice.State);
        }
        Assert.Equal(6, faces.Count);
        Assert.Equal(3, leads.Count);
    }
}
