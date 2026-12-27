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
        var door = DoorPreferences.Options(DoorCondition.Stuck, tags);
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
    public void HingeRequestsCountEachForcePreferenceRegardlessOfClassAndOneToolBonus()
    {
        TaggedSource[] people = [new("Greta", ["fighter", "favors-force"]), new("Ada", ["fighter", "favors-force"]),
            new("Bert", ["fighter"]), new("Cora", ["cleric", "favors-force"])];
        for (int count = 0; count <= 2; count++)
        {
            var bars = Enumerable.Range(1, count).Select(i => new TaggedSource($"bar-{i}", ["crowbar"]));
            var sources = people.Concat(bars).ToImmutableArray();
            var hinges = DoorPreferences.BreakHinges(new(sources));
            Assert.Equal(count == 0 ? 6 : 7, hinges.AdjustedWeight);
            Assert.Equal(new[] { "Ada", "Cora", "Greta" }, hinges.Contributions.Where(c => c.Match!.Request == "FavorsForce")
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
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void EachPickingPreferenceHasOneVoteRegardlessOfClassOrSharedTools(int picks)
    {
        TaggedSource[] people = [new("Ada", ["specialist", "can-pick", "favors-picking"]),
            new("Greta", ["specialist", "favors-picking"]), new("Bert", ["specialist", "can-pick"]),
            new("Cora", ["fighter", "favors-picking"])];
        var tags = new ActionTags([.. people, .. Enumerable.Range(1, picks).Select(i => new TaggedSource($"picks-{i}", ["lockpicks"]))]);
        var stuck = DoorPreferences.Options(DoorCondition.Stuck, tags, pickLockBaseWeight: 3);
        Assert.Equal(new[] { "Hinges", "Lubricate", "Leave" }, stuck.Select(a => a.Id));
        var locked = DoorPreferences.Options(DoorCondition.Locked, tags, pickLockBaseWeight: 3);
        Assert.Equal(new[] { "Hinges", "PickLock", "Leave" }, locked.Select(a => a.Id));
        var pick = locked[1];
        Assert.Equal(6, pick.AdjustedWeight);
        Assert.Equal(new[] { "Ada", "Cora", "Greta" }, pick.Contributions.Select(c => c.Source));
        Assert.All(pick.Contributions, c => Assert.Equal(1, c.Weight));
        Assert.DoesNotContain(DoorPreferences.Options(DoorCondition.Locked, tags), a => a.Id == "PickLock");
    }

    [Theory]
    [InlineData(2, 3, false)]
    [InlineData(14, 1, true)]
    public void LubricationSpendsOneTurnAndMakesOneLocalEncounterCheck(int seed, int roll, bool encounter)
    {
        var dice = new Dice((ulong)seed);
        var approach = DoorPreferences.Choose(DoorCondition.Stuck, new([]), ref dice, encounterChanceInSix: 1);
        Assert.Equal("Lubricate", approach.Decision.Action);
        Assert.Equal(1, approach.ExplorationTurnsSpent);
        Assert.Equal(roll, approach.EncounterRoll);
        Assert.Equal(encounter, approach.EncounterTriggered);
        Assert.Null(approach.Bash);

        var expected = new Dice((ulong)seed);
        Assert.Equal(approach.Decision.Roll, expected.Roll(8));
        Assert.Equal(roll, expected.Roll(6));
        Assert.Equal(expected.State, dice.State);
    }

    [Fact]
    public void LockedBashUsesAHarderCheckAfterTheSamePreferenceDraw()
    {
        var tags = new ActionTags([]);
        var stuckDice = new Dice(1);
        var lockedDice = new Dice(1);
        var stuck = DoorPreferences.Choose(DoorCondition.Stuck, tags, ref stuckDice, encounterChanceInSix: 1);
        var locked = DoorPreferences.Choose(DoorCondition.Locked, tags, ref lockedDice, encounterChanceInSix: 1, pickLockBaseWeight: 4);
        Assert.Equal("Hinges", stuck.Decision.Action);
        Assert.Equal("Hinges", locked.Decision.Action);
        Assert.Equal(stuck.Decision.Roll, locked.Decision.Roll);
        Assert.Equal(new BashCheck(3, 2), stuck.Bash);
        Assert.Equal(new BashCheck(1, 2), locked.Bash);
        Assert.True(stuck.Bash!.CompleteSuccess);
        Assert.False(locked.Bash!.CompleteSuccess);
        Assert.Equal(1, locked.EncounterRoll);
        Assert.Equal(stuck.EncounterRoll, locked.EncounterRoll);
    }

    [Fact]
    public void StatueTraceRetainsBothPreferencesAndTheDiscouragingSourceOnReplay()
    {
        var touch = new WeightedAction("TouchStatue", 1,
            [new("CuriousWizard", 1), new("Thief", 1), new("Warning", -1)]);
        var sources = new HashSet<string>();
        for (ulong seed = 0; seed < 100 && sources.Count < 2; seed++)
        {
            var dice = new Dice(seed);
            var trace = WeightedDecision.Draw([touch, new("Leave", 1, [])], ref dice)!;
            if (trace.Action != touch.Id || trace.Source == "Base") continue;
            var saved = System.Text.Json.JsonSerializer.Serialize(trace);
            var restored = System.Text.Json.JsonSerializer.Deserialize<WeightedDecision>(saved)!;
            Assert.True(restored.IsValidReplay());
            Assert.Equal(2, restored.EligibleActions[0].AdjustedWeight);
            Assert.Equal(touch.Contributions.ToArray(), restored.EligibleActions[0].Contributions.ToArray());
            sources.Add(restored.Source);
        }
        Assert.Equal(2, sources.Count);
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
