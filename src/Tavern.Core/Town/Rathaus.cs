using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using Tavern.Core.Content;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;

namespace Tavern.Core.Town;

public sealed record RathausPetition(string Id, string Title, string Requirement, string RequiredDestinationId,
    string RequiredLocationId, int RewardSilver);

public sealed record RathausRewardReceipt(int Tick, int Silver);
public sealed record RathausPetitionProgress(string PetitionId, int LearnedTick, RathausRewardReceipt? Reward = null);

public static class Rathaus
{
    public const string SiteId = "rathaus";

    private static readonly RathausPetition ChamberPetition = new("test-small-site-chamber",
        "Report on the Small Site chamber", "Bring back a journal that records the discovery of the Small Site chamber.",
        SmallSite.Id, SmallSite.Chamber, 12);

    public static ImmutableArray<RathausPetition> Catalogue(TownState town) =>
        town.RathausFixture ? [ChamberPetition] : !town.LinkedQuarries ? [] :
        [.. Petition.Campaign.Select(petition => petition.Resolve(town))];

    internal sealed record Petition(string Id, string Title, string Requirement, string Site, string Location,
        int RewardSilver)
    {
        private const string Path = "world/rathaus-petitions.json";
        public static ImmutableArray<Petition> Campaign { get; } =
            ReadPetitions(GameData.Read<ImmutableArray<Petition>>(Path));

        // The quarry roles refer to the rooms in this save. The dungeon uses literal room IDs.
        public RathausPetition Resolve(TownState town)
        {
            if (Site == "dungeon")
                return new(Id, Title, Requirement, town.Dungeon!.Id, Location, RewardSilver);
            var quarry = town.AuthoredQuarry!;
            return new(Id, Title, Requirement, quarry.Id, Location == "fork" ? quarry.Fork.Id : quarry.Bay.Id,
                RewardSilver);
        }

        internal static ImmutableArray<Petition> ReadPetitions(ImmutableArray<Petition> petitions)
        {
            foreach (var p in petitions)
            {
                if (p == null || !DungeonSite.ValidId(p.Id) || p.Id == ChamberPetition.Id ||
                    string.IsNullOrWhiteSpace(p.Title) || string.IsNullOrWhiteSpace(p.Requirement) || p.RewardSilver <= 0)
                    throw new InvalidDataException($"{Path} '{p?.Id}' needs a campaign ID, text and a positive reward.");
                if (p.Site == "quarry" ? p.Location is not ("fork" or "bay") :
                    p.Site != "dungeon" || !DungeonSite.ValidId(p.Location))
                    throw new InvalidDataException($"{Path} '{p.Id}' needs a quarry role or a dungeon room ID.");
            }
            if (petitions.IsEmpty || petitions.Select(p => p.Id).Distinct().Count() != petitions.Length)
                throw new InvalidDataException($"{Path} requires a nonempty list of distinct petitions.");
            return petitions;
        }
    }

    public static IEnumerable<RathausPetition> UnseenAvailable(TownState town) =>
        Catalogue(town).Where(petition => (town.RathausFixture || town.KnowsDestination(petition.RequiredDestinationId)) &&
            town.RathausPetitions.All(progress => progress.PetitionId != petition.Id));

    public static bool RequirementMet(TownState town, RathausPetition petition, int? beforeTick = null) =>
        town.Expeditions.Where(trip => trip.Entry.Destination == petition.RequiredDestinationId).Select(town.ReportedEntry)
            .SelectMany(entry => entry.Reports)
            .Any(report => (beforeTick == null || report.ReturnTick < beforeTick) &&
                report.Log.Any(o => o.Mapped && o.Location == petition.RequiredLocationId));

    public static TownState Inquire(TownState town)
    {
        int closingTick = checked(town.Tick + 1);
        var learned = UnseenAvailable(town)
            .Select(petition => new RathausPetitionProgress(petition.Id, closingTick));
        return town with { RathausPetitions = town.RathausPetitions.AddRange(learned) };
    }

    public static string? CheckClaim(TownState town, string petitionId)
    {
        var petition = Catalogue(town).FirstOrDefault(p => p.Id == petitionId);
        var progress = town.RathausPetitions.FirstOrDefault(p => p.PetitionId == petitionId);
        if (petition == null || progress == null) return "Learn about that petition on an inquiry visit first.";
        if (progress.Reward != null) return "This petition's reward has already been claimed.";
        return RequirementMet(town, petition) ? null : "This petition's requirement has not been met.";
    }

    public static TownState Claim(TownState town, string petitionId)
    {
        var progress = town.RathausPetitions.First(p => p.PetitionId == petitionId);
        var petition = Catalogue(town).First(p => p.Id == petitionId);
        var reward = new RathausRewardReceipt(checked(town.Tick + 1), petition.RewardSilver);
        return town with { RathausPetitions = town.RathausPetitions.Replace(progress,
            progress with { Reward = reward }) };
    }

    public static long RewardSilver(TownState town) => town.RathausPetitions.Sum(p => (long)(p.Reward?.Silver ?? 0));

    public static bool ValidProgress(TownState town)
    {
        var catalogue = Catalogue(town);
        return !town.RathausPetitions.IsDefault && town.RathausPetitions.All(p => p != null) &&
            town.RathausPetitions.Select(p => p.PetitionId).Distinct().Count() == town.RathausPetitions.Length &&
            town.RathausPetitions.All(progress => catalogue.FirstOrDefault(p => p.Id == progress.PetitionId) is { } petition &&
                progress.LearnedTick > 0 && progress.LearnedTick <= town.Tick &&
                (!town.LinkedQuarries || petition.RequiredDestinationId != town.Dungeon!.Id ||
                    town.HasSplitBlockReport(beforeTick: progress.LearnedTick)) &&
                (progress.Reward is not { } reward ||
                    (reward.Tick > progress.LearnedTick && reward.Tick <= town.Tick && reward.Silver == petition.RewardSilver &&
                    RequirementMet(town, petition, beforeTick: reward.Tick))));
    }
}
