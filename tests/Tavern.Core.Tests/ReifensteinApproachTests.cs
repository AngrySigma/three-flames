using System.IO;
using Tavern.Core.Expeditions;
using Tavern.Core.World;
using Xunit;

namespace Tavern.Core.Tests;

public sealed class ReifensteinApproachTests
{
    [Fact]
    public void ReturnReversesWatchesAndConnectionsButKeepsEachAnchorAndProfile()
    {
        var lower = ReifensteinApproach.ForWatch(true, 1);
        var upper = ReifensteinApproach.ForWatch(true, 0);
        Assert.Equal(("moos-south", "parish--reifenstein-foot"), (lower.Profile, lower.AnchorConnection));
        Assert.Equal(new[] { "sterzing--parish", "parish--reifenstein-foot" }, lower.Connections);
        Assert.Equal(("castle-spurs", "reifenstein-foot--reifenstein"), (upper.Profile, upper.AnchorConnection));
        Assert.Equal(upper.AnchorConnection, Assert.Single(upper.Connections));

        var descent = ReifensteinApproach.ForWatch(false, 1);
        var home = ReifensteinApproach.ForWatch(false, 0);
        Assert.Equal((upper.Profile, upper.AnchorConnection), (descent.Profile, descent.AnchorConnection));
        Assert.Equal(upper.AnchorConnection, Assert.Single(descent.Connections));
        Assert.Equal((lower.Profile, lower.AnchorConnection), (home.Profile, home.AnchorConnection));
        Assert.Equal(new[] { "parish--reifenstein-foot", "sterzing--parish" }, home.Connections);
    }

    [Fact]
    public void EditsMustPreserveTwoConnectedWatchesFromSterzingToTheCastle()
    {
        var first = ReifensteinApproach.ForWatch(true, 1);
        var last = ReifensteinApproach.ForWatch(true, 0);
        var edited = first with { Profile = "safe-road" };
        Assert.Equal("safe-road", ReifensteinApproach.Read([edited, last])[0].Profile);
        Assert.Throws<InvalidDataException>(() => ReifensteinApproach.Read([first]));
        Assert.Throws<InvalidDataException>(() => ReifensteinApproach.Read([first, last, last]));
        Assert.Throws<InvalidDataException>(() => ReifensteinApproach.Read([last, first]));
        Assert.Throws<InvalidDataException>(() => ReifensteinApproach.Read([first with { Connections = [] }, last]));
        Assert.Throws<InvalidDataException>(() => ReifensteinApproach.Read([first with { Profile = "" }, last]));
        Assert.Throws<InvalidDataException>(() => ReifensteinApproach.Read([first with { AnchorConnection = "unknown" }, last]));
        foreach (var edge in new[] { "bad", "parish--reifenstein", "reifenstein-foot--parish", "reifenstein-foot--trens" })
        {
            var broken = new RoadStretch(edge, [edge], last.Profile);
            Assert.Throws<InvalidDataException>(() => ReifensteinApproach.Read([first, broken]));
        }
    }
}
