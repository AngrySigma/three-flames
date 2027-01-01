using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;
using Tavern.Core.Town;
using Tavern.Core.World;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class WorldContentTests
{
    [Fact]
    public void CitySitesRetainMenuOrderAndVisitCosts()
    {
        Assert.Equal(new[] { "tavern", "market", "doctor", "smithy", "armory", "rathaus", "builders-yard",
            "book-dealer", "graveyard" }, CitySite.Sterzing.Select(site => site.Id));
        foreach (var site in CitySite.Sterzing)
        {
            Assert.Same(site, CitySite.Find(site.Id));
            Assert.Equal(site.Id is "tavern" or "graveyard" ? 0 : 1, site.WatchCost);
        }
        Assert.Null(CitySite.Find(null));
        Assert.Null(CitySite.Find("Rathaus"));
    }

    [Fact]
    public void EntranceRumoursKeepSeededOrderAndWeights()
    {
        Assert.Equal(new[] { ("trestle-timberman", "trestle-adit", 3, 1), ("reed-bank-fisher", "reed-mouth", 2, 1) },
            MegadungeonEntrances.Rumours.Select(r => (r.Id, r.Subject, r.Weight, r.RepeatWeight)));
    }

    [Fact]
    public void PetitionsBindToSavedSitesAndQuarryRoles()
    {
        var json = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
        var quarry = JsonSerializer.Deserialize<AuthoredQuarry>(File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "thuins-old-quarry.json")), json)!;
        var dungeon = JsonSerializer.Deserialize<DungeonSite>(File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "content/dungeons/keep-them-at-table.json")), json)!;
        var town = TownState.New(3) with
        {
            AuthoredQuarry = quarry with
            {
                Id = "saved-quarry", Fork = quarry.Fork with { Id = "saved-fork" },
                Bay = quarry.Bay with { Id = "saved-bay" }
            },
            Dungeon = dungeon with { Id = "saved-dungeon" }
        };

        var petitions = Rathaus.Catalogue(town);
        Assert.Equal(new[]
        {
            ("carters-fork", "saved-quarry", "saved-fork", 25),
            ("cutters-bay", "saved-quarry", "saved-bay", 40),
            ("old-quarry-stair", "saved-dungeon", "ktt-dare-stair", 45),
            ("old-quarry-baths", "saved-dungeon", "ktt-baths", 70)
        }, petitions.Select(p => (p.Id, p.RequiredDestinationId, p.RequiredLocationId, p.RewardSilver)));
        foreach (var petition in petitions.Where(p => p.RequiredDestinationId == town.Dungeon.Id))
            Assert.Contains(dungeon.Rooms, room => room.Id == petition.RequiredLocationId);

        Assert.Empty(Rathaus.Catalogue(town with { Dungeon = null }));
        Assert.Empty(Rathaus.Catalogue(town with { AuthoredQuarry = null }));
        var fixture = Assert.Single(Rathaus.Catalogue(town with { RathausFixture = true }));
        Assert.Equal(("test-small-site-chamber", 12), (fixture.Id, fixture.RewardSilver));
    }
}
