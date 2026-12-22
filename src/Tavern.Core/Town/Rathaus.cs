using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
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
        [
            new("carters-fork", "The carters’ dispute",
                "Two carters claim the same road. Bring back a map of the Cart Fork at Thuins Old Quarry.",
                town.AuthoredQuarry!.Id, town.AuthoredQuarry.Fork.Id, 25),
            new("cutters-bay", "A place to turn the wagons",
                "The stonecutters want their wagons back underground. Map the Loading Bay at Thuins Old Quarry.",
                town.AuthoredQuarry.Id, town.AuthoredQuarry.Bay.Id, 40),
            new("old-quarry-stair", "Children on the stair",
                "The watch wants to know where the children go. Map the Dare stair inside the Old Quarry.",
                town.Dungeon!.Id, "ktt-dare-stair", 45),
            new("old-quarry-baths", "Water for the hospital",
                "The hospital wants a survey of the old water supply. Map the Baths inside the Old Quarry.",
                town.Dungeon.Id, "ktt-baths", 70)
        ];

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
