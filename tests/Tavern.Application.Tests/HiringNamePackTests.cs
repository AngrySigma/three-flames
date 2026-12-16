using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Tavern.Application;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class HiringNamePackTests : IDisposable
{
    private static readonly string Site = Path.Combine(AppContext.BaseDirectory, "thuins-old-quarry.json");
    private static readonly string Names = Path.Combine(AppContext.BaseDirectory, "sterzing_hiring_names.json");
    private readonly DirectoryInfo scratch = Directory.CreateTempSubdirectory("sterzing-names-");
    private string PathFor(string name) => Path.Combine(scratch.FullName, name + ".json");

    [Fact]
    public async Task CanonicalPackPreservesGeneratedAndLegacySeedCourses()
    {
        var authored = GameSession.NewWithContent(Site, PathFor("authored"), 107, hiringNamesPath: Names);
        var previous = GameSession.NewWithContent(Site, PathFor("previous"), 107, generatedRecruitment: true);
        var legacy = GameSession.NewWithContent(Site, PathFor("legacy"), 107);
        foreach (var game in new[] { authored, previous, legacy })
            await Commit(game, new StartRecruitment(0));

        var first = authored.GetView().Applicants.Select(a => a.Person).ToArray();
        Assert.Equal(JsonSerializer.Serialize(first),
            JsonSerializer.Serialize(GameSession.Load(PathFor("previous")).GetView().Applicants.Select(a => a.Person).ToArray()));
        Assert.True(first.Where(a => a.OriginId == "wipptal").Select(a => a.Name.Split(' ')[^1]).Distinct().Count() >= 2);
        Assert.All(GameSession.Load(PathFor("legacy")).GetView().Applicants,
            applicant => Assert.EndsWith(" Egger", applicant.Person.Name));

        await Commit(authored, new FinishRecruitment(0));
        await Commit(authored, new StartRecruitment(1));
        Assert.DoesNotContain(authored.GetView().Applicants,
            next => first.Any(person => person.Name == next.Person.Name));

        var travelerCourse = GameSession.NewWithContent(Site, PathFor("traveler"), 8, hiringNamesPath: Names);
        await Commit(travelerCourse, new StartRecruitment(0));
        var traveler = Assert.Single(travelerCourse.GetView().Applicants.Where(a => a.Person.OriginId != "wipptal")).Person;
        Assert.Equal(("recruit-3", "Albert Gudenrath", "lower-elbe", RecruitPortraitVariant.Male, 1),
            (traveler.Id, traveler.Name, traveler.OriginId, traveler.PortraitVariant, traveler.PortraitIndex));
    }

    [Fact]
    public async Task SelectedPackDrivesLaterSearchesAfterItsFileIsRemoved()
    {
        string namesPath = PathFor("changed-names"), save = PathFor("town"), copy = PathFor("copy");
        var pack = JsonNode.Parse(File.ReadAllText(Names))!;
        pack["local_origin_id"] = "sterzing-fixture";
        pack["local_given_names"]!["male"] = new JsonArray("Fixtureman");
        pack["local_given_names"]!["female"] = new JsonArray("Fixturewoman");
        File.WriteAllText(namesPath, pack.ToJsonString());

        var game = GameSession.NewWithContent(Site, save, 107, hiringNamesPath: namesPath);
        await Commit(game, new StartRecruitment(0));
        var first = game.GetView().Applicants;
        Assert.All(first.Where(a => a.Person.OriginId == "sterzing-fixture"),
            a => Assert.StartsWith("Fixture", a.Person.Name));
        Assert.Contains(first, a => a.Person.OriginId == "sterzing-fixture");
        var applicant = first[0].Person;
        Assert.Equal(TownOutcome.Hired, (await Commit(game, new Offer(0, applicant.Id, OfferTerms.Improved))).Outcome);
        await game.SaveCopyAsync(copy);
        File.Delete(namesPath);

        var reopened = GameSession.Load(copy);
        Assert.Equal(JsonSerializer.Serialize(game.GetView().Applicants), JsonSerializer.Serialize(reopened.GetView().Applicants));
        Assert.Equal(JsonSerializer.Serialize(applicant),
            JsonSerializer.Serialize(Assert.Single(reopened.GetView().Roster).Person));

        foreach (var session in new[] { game, reopened })
        {
            await Commit(session, new FinishRecruitment(0));
            await Commit(session, new StartRecruitment(1));
            Assert.Contains(session.GetView().Applicants, a => a.Person.OriginId == "sterzing-fixture" &&
                a.Person.Name.StartsWith("Fixture", StringComparison.Ordinal));
        }
        Assert.Equal(File.ReadAllBytes(save), File.ReadAllBytes(copy));
    }

    [Fact]
    public void InvalidNamePackDoesNotCreateAnOpeningSave()
    {
        string namesPath = PathFor("bad-names"), save = PathFor("town");
        var pack = JsonNode.Parse(File.ReadAllText(Names))!;
        pack["travelers"]![0]!["portrait_variant"] = "unsupported";
        File.WriteAllText(namesPath, pack.ToJsonString());

        Assert.Throws<InvalidDataException>(() => GameSession.NewWithContent(Site, save, hiringNamesPath: namesPath));
        Assert.False(File.Exists(save));
    }

    private static async Task<CommandResult> Commit(GameSession session, TownCommand command)
    {
        var result = await session.CommitAsync(command);
        Assert.True(result.Committed, result.Error);
        return result;
    }

    public void Dispose() => scratch.Delete(recursive: true);
}
