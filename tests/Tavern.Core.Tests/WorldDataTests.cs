using System.IO;
using Tavern.Core.Content;
using Tavern.Core.Town;
using Tavern.Core.World;
using Xunit;

namespace Tavern.Core.Tests;

public sealed class WorldDataTests
{
    [Fact]
    public void CityEditsRequireDistinctSitesAndValidVisits()
    {
        var sites = CitySite.Sterzing;
        Assert.Throws<InvalidDataException>(() => CitySite.ReadSites(sites.Add(sites[0])));
        Assert.Throws<InvalidDataException>(() => CitySite.ReadSites(sites.SetItem(1, sites[1] with { WatchCost = 2 })));
        Assert.Throws<InvalidDataException>(() => CitySite.ReadSites(sites.Remove(CitySite.Find(Rathaus.SiteId)!)));
    }

    [Fact]
    public void PetitionsKeepQuarryRolesSeparateFromLiteralRoomIds()
    {
        var petition = Rathaus.Petition.Campaign[0];
        Assert.Throws<InvalidDataException>(() => Rathaus.Petition.ReadPetitions([petition, petition]));
        Assert.Throws<InvalidDataException>(() => Rathaus.Petition.ReadPetitions([petition with { RewardSilver = 0 }]));
        Assert.Throws<InvalidDataException>(() => Rathaus.Petition.ReadPetitions([petition with { Location = "mouth" }]));
        Assert.Throws<InvalidDataException>(() => Rathaus.Petition.ReadPetitions([petition with { Site = "unknown" }]));
    }

    [Fact]
    public void EntranceEditsChangeRumourCopyButMustKeepBoundsWeightsAndUniqueIds()
    {
        var map = GameData.Read<MegadungeonEntrances.EntranceMap>("world/megadungeon-entrances.json");
        var first = map.Entrances[0];
        var edited = first with { Rumour = first.Rumour with { Text = "Follow the timber." } };
        Assert.Equal("Follow the timber.", MegadungeonEntrances.ReadEntrances(
            map with { Entrances = map.Entrances.SetItem(0, edited) })[0].Rumour.Text);
        foreach (var invalid in new[]
        {
            first with { X = map.Width },
            first with { Y = -1 },
            first with { Rumour = first.Rumour with { RepeatWeight = first.Rumour.Weight } },
            first with { Rumour = map.Entrances[1].Rumour }
        })
            Assert.Throws<InvalidDataException>(() =>
                MegadungeonEntrances.ReadEntrances(map with { Entrances = map.Entrances.SetItem(0, invalid) }));
    }
}
