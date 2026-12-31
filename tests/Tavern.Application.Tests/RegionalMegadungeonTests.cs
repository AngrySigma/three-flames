using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Tavern.Core.Expeditions;
using Tavern.Core.World;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class RegionalMegadungeonTests
{
    private static RoadEncounterPack Roads() => JsonSerializer.Deserialize<RoadEncounterPack>(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "basin-road-encounters.json")),
        new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower })!;

    private static DestinationView Known(string id) =>
        new(id, MegadungeonEntrances.For(id)?.Name ?? id, ExpeditionOrder.Explore, 8, []);

    private static LibraryEntry Delivery(string destination, Observation observation) =>
        new(1, destination, ExpeditionOrder.Explore, ["scout"], [new(7, false, [], [], [observation])], []);

    [Theory]
    [InlineData("trestle-adit", "split-workings", 754, 773, "gasteig-bridge")]
    [InlineData("reed-mouth", "bellwater", 916, 721, "town-bridge,wiesen-bridge")]
    public void SurfaceRumourRevealsOnlyItsContinuousRoundTrip(string id, string region, int x, int y, string crossings)
    {
        var entrance = Assert.Single(MegadungeonEntrances.All, e => e.DestinationId == id);
        Assert.Equal(region, entrance.RegionId);
        Assert.Equal(new MapAnchor("sterzing-stage-a", x, y, 1769, 1388), entrance.Anchor);
        Assert.Equal(id + "-approach", entrance.ApproachId);
        var rumour = Assert.Single(MegadungeonEntrances.Rumours, r => r.Subject == id);
        Assert.Equal(new[] { id, entrance.ApproachId }, rumour.Grants.ToArray());
        Assert.Null(MegadungeonEntrances.For(region));
        Assert.Null(MegadungeonEntrances.For(MegadungeonEntrances.SiteId));

        var map = RegionalMapView.Project([Known(id)], []);
        Assert.Equal(id, Assert.Single(map.Destinations).WaypointId);
        var route = Assert.Single(map.Routes);
        Assert.Equal((entrance.ApproachId, id), (route.Id, route.DestinationId));
        Assert.Equal(crossings.Split(','), map.Connections.Select(c => c.CrossingId).OfType<string>());
        Assert.All(map.Connections, c => Assert.Equal(RegionalConnectionKnowledge.Rumoured, c.Knowledge));
        Assert.DoesNotContain("wiesen-site", map.WaypointIds);
        Assert.DoesNotContain("gravel-site", map.WaypointIds);
        foreach (var other in MegadungeonEntrances.All)
        {
            Assert.DoesNotContain(other.RegionId, map.WaypointIds);
            if (other != entrance) Assert.DoesNotContain(other.DestinationId, map.WaypointIds);
        }

        var pack = Roads();
        Assert.True(pack.IsValid());
        var authored = pack.MvpOutboundWatches[id];
        Assert.Equal((2, 2), (entrance.OutwardWatches, entrance.HomewardWatches));
        Assert.Equal(entrance.OutwardWatches, authored.Length);
        for (int i = 0; i < authored.Length; i++)
        {
            var stretch = entrance.Outbound[i];
            Assert.Equal(authored[i].Connections.ToArray(), stretch.Connections);
            Assert.Equal(authored[i].AnchorConnection, stretch.AnchorConnection);
            Assert.Equal(authored[i].Profile, stretch.Profile);
            Assert.Equal(pack.ConnectionProfiles[stretch.AnchorConnection], stretch.Profile);
            Assert.Equal(stretch.Profile, entrance.Homeward[^(i + 1)].Profile);
        }
        Assert.Equal(authored.SelectMany(s => s.Connections), route.ConnectionIds);
        Assert.Equal(route.ConnectionIds.Reverse(), entrance.Homeward.SelectMany(s => s.Connections));
        string at = "sterzing";
        foreach (var edge in route.ConnectionIds)
        {
            var endpoints = edge.Split("--");
            Assert.Contains(at, endpoints);
            at = endpoints.Single(node => node != at);
        }
        Assert.Equal(id, at);
    }

    [Theory]
    [InlineData("trestle-adit", "reed-mouth", "road-stange-timber-sorters")]
    [InlineData("reed-mouth", "trestle-adit", "road-wiesen-ditch-workers")]
    public void LocalDirectionsNeedOneDeliveredReportAndDoNotCountAsTraversal(string source, string target, string talker)
    {
        var pack = Roads();
        var leg = MegadungeonEntrances.For(source)!.Outbound[^1];
        var profile = pack.Profiles[leg.Profile];
        Assert.True(profile.CheckPercent > 0 && profile.LocalPercent > 0);
        var locals = Assert.Single(pack.Tables[profile.Biome], e => e.Id == talker);
        var talk = Assert.Single(locals.Choices, c => c.Id == "talk");
        var lead = Assert.Single(pack.RumourTables[talk.RumourTable!], r => r.Report != null);
        var witness = new RoadWitness(lead.Report!,
            [.. lead.Effects.Select(e => e.Waypoint).OfType<string>()],
            [.. lead.Effects.Select(e => e.Connection).OfType<string>()]);
        var observation = new Observation(4, "RoadRumourHeard", leg.AnchorConnection, Subject: lead.Id)
            { RoadWitness = witness };
        var returned = Delivery(source, observation);
        var away = returned with { Reports = [] };
        var entrance = MegadungeonEntrances.For(target)!;
        Assert.False(entrance.ReportedBy(away));
        Assert.False(entrance.ReportedBy(Delivery(source, observation with
            { RoadWitness = witness with { LearnedConnections = [] } })));
        Assert.True(entrance.ReportedBy(returned));
        Assert.DoesNotContain(target, RegionalMapView.Project([Known(source)], [away]).WaypointIds);
        var map = RegionalMapView.Project([Known(source), Known(target)], [returned]);
        Assert.Equal(2, map.Routes.Length);
        var spur = Assert.Single(map.Connections, c => c.Id == entrance.Outbound[^1].AnchorConnection);
        Assert.Equal(RegionalConnectionKnowledge.Rumoured, spur.Knowledge);
    }

    [Theory]
    [InlineData("wiesen", "wiesen-1-door")]
    [InlineData("reed-mouth", "bellwater")]
    [InlineData("reed-mouth", "reed-mouth")]
    public void AReturnedWitnessPromotesSharedRoadOnlyUpToTheFork(string destination, string location)
    {
        var wiesen = Known("wiesen") with
        {
            DungeonKnowledge = new(new("sterzing-stage-a", 941, 685, 1769, 1388),
                "wiesen-1-door", "wiesen-approach", [], [], [], [])
        };
        var reached = Delivery(destination, new(3, "ReachedEntrance", location, Mapped: true));
        var map = RegionalMapView.Project([Known("reed-mouth"), wiesen], [reached]);
        Assert.Equal(7, map.Connections.Length);
        Assert.Equal(map.WaypointIds.Length, map.WaypointIds.Distinct().Count());
        var travelled = map.Routes.Single(r => r.DestinationId == destination);
        foreach (var edge in map.Connections)
            Assert.Equal(travelled.ConnectionIds.Contains(edge.Id)
                ? RegionalConnectionKnowledge.Witnessed : RegionalConnectionKnowledge.Rumoured, edge.Knowledge);
        Assert.Single(map.Connections, c => c.CrossingId == "town-bridge");
    }
}
