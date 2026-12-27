using System;
using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Simulation;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Core.Tests;

public sealed class PersonalityTests
{
    [Fact]
    public void OnlyPresentVotersInfluenceEligibleActionsAndTracePreservesOpposition()
    {
        var town = new TownState(0, 4, 17, ImmutableSortedDictionary<string, Negotiation>.Empty)
        {
            Personalities = ImmutableSortedDictionary<string, Personality>.Empty
                .Add("a", Personality.Loyal | Personality.Timid).Add("b", Personality.Resolute)
                .Add("c", Personality.Greedy)
        };
        ImmutableArray<WeightedAction> options = [new("Retreat", 2, []), new("Hold", 3, []),
            new("rescue-blow", 0, []), new("Take", 1, [])];
        var result = PersonalChoices.Weigh(options, ["a", "b", "a"], town);
        Assert.Equal(3, result[0].AdjustedWeight);
        Assert.Equal(4, result[1].AdjustedWeight);
        Assert.Equal("Trait:a:Timid", Assert.Single(result[0].Contributions).Source);
        Assert.Equal("Trait:b:Resolute", Assert.Single(result[1].Contributions).Source);
        Assert.Equal(options[2], result[2]);
        Assert.Equal(options[3], result[3]);
        var actor = PersonalChoices.Weigh(options, ["b"], town);
        Assert.Equal(options[0], actor[0]);
        Assert.Equal(4, actor[1].AdjustedWeight);
    }

    [Fact]
    public void TheFullPoolIsReachableWithoutSpendingATownDieOrUsingClass()
    {
        var pool = Enum.GetValues<Personality>().Where(p => p != Personality.None).ToArray();
        Assert.True(pool.Length >= 20);
        var draws = Enumerable.Range(0, 1000).Select(n => PersonalChoices.For(TownState.New((ulong)n), "fighter"));
        Assert.Equal(pool, draws.Distinct().Order());
        var opening = TownState.New(72) with { GeneratedRecruitmentEnabled = true, FirstPlayable = true };
        var call = opening.OpenRecruitment();
        Assert.NotEmpty(call.ApplicantProfiles);
        Assert.Equal(opening.TownRandom, call.TownRandom);
        Assert.Equal(call.ApplicantProfiles.Keys, call.Personalities.Keys);
        Assert.All(call.Personalities, pair =>
        {
            Assert.Contains(pair.Value, pool);
            Assert.Equal(PersonalChoices.For(opening, pair.Key), pair.Value);
        });
        var visitor = Introductions.Answer(opening with { Introductions = new() { Current = "specialist" } }, true);
        Assert.Equal(PersonalChoices.For(opening, "specialist"), Assert.Single(visitor.Personalities).Value);
        Assert.Contains(visitor.Personalities["specialist"], pool);
        Assert.Equal(opening.TownRandom, visitor.TownRandom);
    }

    [Fact]
    public void ContextLightAndWatchAreIndependentAndEachDistinctQuirkGetsOneTicket()
    {
        const Personality four = Personality.Zoophobia | Personality.NightOwl | Personality.Photomania | Personality.Timid;
        var town = TownState.New(71) with { Tick = 3, Personalities = ImmutableSortedDictionary<string, Personality>.Empty.Add("a", four) };
        ImmutableArray<WeightedAction> options = [new("Retreat", 2, [new("Wounds", 2)]), new("Hold", 3, [new("Bold", 4)])];
        var night = PersonalChoices.Weigh(options, ["a", "a"], town, "DungeonFight:ktt-fox", lit: true);
        Assert.Equal(new[] { "Wounds", "Trait:a:Timid", "Trait:a:Zoophobia" }, night[0].Contributions.Select(c => c.Source));
        Assert.Equal(new[] { "Bold", "Trait:a:NightOwl", "Trait:a:Photomania" }, night[1].Contributions.Select(c => c.Source));
        var day = PersonalChoices.Weigh(options, ["a"], town with { Tick = 4 }, "DungeonFight:ktt-skeleton", lit: false);
        Assert.Equal(5, day[0].AdjustedWeight);
        Assert.Equal(options[1], day[1]);
        var dice = new Dice(55);
        Assert.True(WeightedDecision.Draw(night, ref dice)!.IsValidReplay());
    }

    [Fact]
    public void OnlyTheActorCanFavourSpendingAPreparedSpellAndNoQuirkGrantsAnAction()
    {
        var town = TownState.New(1) with { Personalities = ImmutableSortedDictionary<string, Personality>.Empty
            .Add("caster", Personality.Hasty | Personality.LightTouch).Add("other", Personality.Thrifty) };
        ImmutableArray<WeightedAction> spell = [new("Cast", 1, []), new("Save", 1, [])];
        var decision = PersonalChoices.Weigh(spell, ["caster"], town, "ExpeditionSpell");
        Assert.Equal(2, decision[0].AdjustedWeight);
        Assert.Equal(spell[1], decision[1]);
        var named = PersonalChoices.Weigh([new("Magic Missile", 1, []), new("Sleep", 1, []), spell[1]],
            ["caster"], town, "ExpeditionSpell");
        Assert.Equal(new[] { "Magic Missile", "Sleep", "Save" }, named.Select(a => a.Id));
        Assert.Equal(new long[] { 2, 2, 1 }, named.Select(a => a.AdjustedWeight));
        var single = PersonalChoices.Weigh([spell[0]], ["caster"], town);
        Assert.Equal(spell[0], Assert.Single(single));
        var unavailable = PersonalChoices.Weigh([new("Hinges", 3, []), new("Leave", 1, [])], ["caster"], town);
        Assert.DoesNotContain(unavailable, a => a.Id == "PickLock");
    }
}
