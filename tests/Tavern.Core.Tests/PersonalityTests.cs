using System.Collections.Immutable;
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
}
