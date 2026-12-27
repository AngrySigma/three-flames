using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class PersonalitySaveTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("quirk-save-");
    private string Save => Path.Combine(directory.FullName, "game.json");
    public void Dispose() => directory.Delete(true);

    [Fact]
    public async Task CampaignRollsOnceAndPreservesLegacyAndFourQuirkProfilesAcrossHiring()
    {
        var game = GameSession.NewBundledCampaign(Save, seed: 4);
        Assert.True((await game.CommitAsync(new StartRecruitment(0))).Committed);
        var applicants = game.GetView().Applicants;
        Assert.All(applicants, a => Assert.True(a.Personality != Personality.None && Enum.IsDefined(a.Personality)));
        var root = JsonNode.Parse(File.ReadAllText(Save))!;
        var saved = root["state"]!["personalities"]!.AsObject();
        Assert.Equal(applicants.Length, saved.Count);
        const Personality four = Personality.Zoophobia | Personality.Photomania | Personality.NightOwl | Personality.Greedy;
        const Personality originalPair = Personality.Curious | Personality.Resolute;
        saved[applicants[0].Person.Id] = (int)four;
        saved[applicants[1].Person.Id] = (int)originalPair;
        saved.Remove(applicants[2].Person.Id);
        saved[applicants[3].Person.Id] = 0;
        File.WriteAllText(Save, root.ToJsonString());
        game = GameSession.Load(Save);
        var expected = new[] { four, originalPair, applicants[2].Personality, applicants[3].Personality };
        Assert.Equal(expected, game.GetView().Applicants.Select(a => a.Personality));
        foreach (var a in applicants)
            Assert.True((await game.CommitAsync(new Offer(0, a.Person.Id, OfferTerms.Improved))).Committed);
        Assert.True((await game.CommitAsync(new FinishRecruitment(0))).Committed);
        var roster = GameSession.Load(Save).GetView().Roster;
        Assert.Contains(roster, a => a.Personality == four);
        var byId = applicants.Zip(expected).ToDictionary(pair => pair.First.Person.Id, pair => pair.Second);
        Assert.All(roster, h => Assert.Equal(byId[h.Person.Id], h.Personality));
    }

    [Theory]
    [InlineData(31)]
    [InlineData(1 << 30)]
    [InlineData(-1)]
    public async Task RejectUnknownBitsAndMoreThanFourDistinctQuirks(int bits)
    {
        var game = GameSession.NewBundledCampaign(Save, seed: 4);
        Assert.True((await game.CommitAsync(new StartRecruitment(0))).Committed);
        var root = JsonNode.Parse(File.ReadAllText(Save))!;
        root["state"]!["personalities"]![game.GetView().Applicants[0].Person.Id] = bits;
        File.WriteAllText(Save, root.ToJsonString());
        Assert.Throws<InvalidDataException>(() => GameSession.Load(Save));
    }
}
