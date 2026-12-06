using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Expeditions;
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
        var tags = new ActionTags([new("fighter", ["fighter", "favors-force"]), new("iron-bar", ["crowbar"]),
            new("keeper", quiet ? ["quiet-order"] : [])]);
        ImmutableArray<WeightedAction> door =
            [DoorPreferences.BreakHinges(tags), new("Lubricate", 4, []), new("Leave", 1, [])];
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
            string source = d.Action != "Hinges" || ticket <= 3 ? "Base" : ticket == 4 ? "fighter" : "Crowbar";
            Assert.Equal(source, d.Source);
            observed.Add((d.Roll, d.SourceRoll));
        }
        Assert.Equal(possible, observed.Count);
    }

    [Fact]
    public void HingeRequestsCountEachFavorableFighterAndOneToolBonus()
    {
        TaggedSource[] people = [new("Greta", ["fighter", "favors-force"]), new("Ada", ["fighter", "favors-force"]),
            new("Bert", ["fighter"]), new("Cora", ["favors-force"])];
        for (int count = 0; count <= 2; count++)
        {
            var bars = Enumerable.Range(1, count).Select(i => new TaggedSource($"bar-{i}", ["crowbar"]));
            var sources = people.Concat(bars).ToImmutableArray();
            var hinges = DoorPreferences.BreakHinges(new(sources));
            Assert.Equal(count == 0 ? 5 : 6, hinges.AdjustedWeight);
            Assert.Equal(new[] { "Ada", "Greta" }, hinges.Contributions.Where(c => c.Match!.Request == "FavorableFighter")
                .Select(c => c.Source));
            if (count > 0)
            {
                var tool = Assert.Single(hinges.Contributions, c => c.Source == "Crowbar");
                Assert.Equal(1, tool.Weight);
                Assert.Equal(bars.Select(b => b.Id), tool.Match!.Sources);
            }
            Assert.Equal(System.Text.Json.JsonSerializer.Serialize(hinges), System.Text.Json.JsonSerializer.Serialize(
                DoorPreferences.BreakHinges(new(sources.Reverse().ToImmutableArray()))));
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void SharedPicksMatchOnceIndependentlyOfEachSpecialistsPreference(bool able, bool picks)
    {
        ImmutableArray<string> skills = able ? ["specialist", "can-pick", "favors-picking"] : ["specialist", "favors-picking"];
        var tags = new ActionTags([new("Ada", skills), new("Greta", skills), new("tools", picks ? ["lockpicks"] : []),
            new("outsider", ["can-pick"])]);
        var action = DoorPreferences.PickLock(tags, baseWeight: 3, toolsBonus: 4);
        Assert.Equal(able && picks ? 9 : 5, action.AdjustedWeight);
        Assert.Equal(new[] { "Ada", "Greta" }, action.Contributions.Where(c => c.Match!.Request == "FavorableSpecialist")
            .Select(c => c.Source));
        if (able && picks)
        {
            var match = Assert.Single(action.Contributions, c => c.Source == "EquippedLockpicker");
            Assert.Equal(new[] { "Ada", "Greta", "tools" }, match.Match!.Sources);
        }
    }

    [Fact]
    public void AlternativeConditionsKeepOnlyEvidenceFromSatisfiedBranches()
    {
        for (int mask = 0; mask < 8; mask++)
        {
            var ids = new[] { "a", "b", "c" };
            var tags = new ActionTags(ids.Select((id, i) => new TaggedSource(id, (mask & (1 << i)) != 0 ? [id] : []))
                .ToImmutableArray());
            var contributions = tags.With("a").And(tags.With("b")).Or(tags.With("c")).Once("Alternative", -2);
            bool ab = (mask & 3) == 3, c = (mask & 4) != 0;
            Assert.Equal(ab || c ? 1 : 0, contributions.Length);
            if (ab || c)
            {
                Assert.Equal(ids.Where(id => id == "c" ? c : ab), contributions.Single().Match!.Sources);
                Assert.Equal(-2, contributions.Single().Weight);
            }
        }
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
