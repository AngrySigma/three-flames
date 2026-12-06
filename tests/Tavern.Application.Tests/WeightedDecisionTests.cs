using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Simulation;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class WeightedDecisionTests
{
    [Theory]
    [InlineData(false, 5, 10)]
    [InlineData(true, 3, 8)]
    public void DoorActionAndSourceAreExactForEveryDraw(bool quiet, int hinges, int total)
    {
        ImmutableArray<ActionContribution> sources = [new("fighter", 1), new("crowbar", 1)];
        if (quiet) sources = sources.Add(new("keeper", -2));
        ImmutableArray<WeightedAction> door =
            [new("Hinges", 3, sources), new("Lubricate", 4, []), new("Leave", 1, [])];
        Assert.Equal(hinges, door[0].AdjustedWeight);
        Assert.Equal(total, door.Sum(a => a.AdjustedWeight));

        var observed = new HashSet<(long, long?)>();
        int possible = quiet ? 3 * 5 + 4 + 1 : 10;
        for (ulong seed = 0; seed < 1000 && observed.Count < possible; seed++)
        {
            var dice = new Dice(seed);
            var d = Assert.IsType<WeightedDecision>(WeightedDecision.Draw(door, ref dice));
            Assert.True(d.IsValidReplay());
            Assert.Equal(door, d.EligibleActions);
            Assert.InRange(d.Roll, 1, total);
            Assert.Equal(d.Roll <= hinges ? "Hinges" : d.Roll <= hinges + 4 ? "Lubricate" : "Leave", d.Action);
            Assert.Equal(quiet && d.Action == "Hinges", d.SourceRoll.HasValue);
            long ticket = d.SourceRoll ?? d.Roll;
            string source = d.Action != "Hinges" || ticket <= 3 ? "Base" : ticket == 4 ? "fighter" : "crowbar";
            Assert.Equal(source, d.Source);
            observed.Add((d.Roll, d.SourceRoll));
        }
        Assert.Equal(possible, observed.Count);
    }

    [Fact]
    public void NonpositiveOptionsHaveNoTicketsAndFallbackConsumesNoRandomness()
    {
        var dice = new Dice(8);
        ImmutableArray<WeightedAction> blocked = [new("Blocked", 2, [new("warning", -3)]), new("Wait", 0, [])];
        Assert.Null(WeightedDecision.Draw(blocked, ref dice));
        Assert.Equal(8UL, dice.State);
        var actions = blocked.Add(new("Proceed", 10, [new("Ada", 1), new("Bert", 1), new("Greta", 1)]))
            .Add(new("Leave", 10, []));
        Assert.Equal(13, actions[2].AdjustedWeight);
        Assert.Equal(23, actions.Sum(a => a.AdjustedWeight));
        Assert.Contains(WeightedDecision.Draw(actions, ref dice)!.Action, new[] { "Proceed", "Leave" });
        var large = new WeightedAction("Objective", int.MaxValue, [new("keeper", 100_000_000)]);
        Assert.Equal(2_247_483_647L, large.AdjustedWeight);
        Assert.True(WeightedDecision.Draw([large], ref dice)!.IsValidReplay());
    }
}
