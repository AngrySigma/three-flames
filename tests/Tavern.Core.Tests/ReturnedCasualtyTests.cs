using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;
using Xunit;

namespace Tavern.Core.Tests;

public sealed class ReturnedCasualtyTests
{
    [Theory]
    [InlineData(-3, 5, false, false)]
    [InlineData(-3, 16, false, false)]
    [InlineData(-3, 20, false, true)]
    [InlineData(-3, 32, true, false)]
    [InlineData(-4, 40, true, false)]
    [InlineData(-2, 4, false, false)]
    [InlineData(-2, 5, false, true)]
    public void ReturnToDutyUsesHealingAfterRescue(int wounds, int tick, bool retired, bool mobile)
    {
        var casualty = new Traveller("scholar", new(wounds, 6, 2, 2, false) { Retired = retired }, []);
        var report = new ReturnReport(4, false, [casualty], [], []);
        var entry = new LibraryEntry(0, "reed-mouth", ExpeditionOrder.Explore, ["scholar"], [report], []);
        var town = TownState.New(3) with { Tick = tick, Expeditions = [new(entry, null, null, 2, [])] };
        var current = town.TownCondition("scholar");
        Assert.Equal(mobile, current.Mobile);
        Assert.Equal(retired, current.Retired);
        Assert.Equal(wounds, report.Returned[0].Health.Wounds);
    }
}
