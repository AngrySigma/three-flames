using System.Collections.Generic;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;
using Xunit;

namespace Tavern.Core.Tests;

public sealed class CombatOpeningTests
{
    [Fact]
    public void OneHitCannotRunThroughAnEntireRankAndCasualtiesStopContributing()
    {
        var file = new DungeonOpponent("file", "four bearers", 2, 0, 7, 0, 1, 8, 12) { Count = 4 };
        Assert.Equal(8, file.Standing(file.Total) * file.HitDice);
        int hurt = file.AfterHit(file.Total, 5);
        Assert.Equal(4, file.Standing(hurt));
        int after = file.AfterHit(hurt, 12);
        Assert.Equal(21, after);
        Assert.Equal(6, file.Standing(after) * file.HitDice);
        Assert.Equal(0, file.AfterHit(1, 8));
    }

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
