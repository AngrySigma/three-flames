using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Simulation;
using Tavern.Core.Town;

namespace Tavern.Application;

public abstract record RathausVisitAction;
public sealed record RathausInquiry : RathausVisitAction;
public sealed record ClaimRathausReward(string PetitionId) : RathausVisitAction;

public sealed record RathausPetitionView(RathausPetition Petition, int LearnedTick, RathausRewardReceipt? Reward, bool CanClaim)
{
    public int? ClaimedTick => Reward?.Tick;
}

public sealed record RathausView(bool CanInquire, ImmutableArray<RathausPetitionView> Petitions)
{
    internal static RathausView Project(TownState town)
    {
        var known = from petition in Rathaus.Catalogue(town)
                    join progress in town.RathausPetitions on petition.Id equals progress.PetitionId
                    select new RathausPetitionView(petition, progress.LearnedTick, progress.Reward,
                        progress.Reward == null && Rathaus.RequirementMet(town, petition));
        return new(town.ActiveTownVisit == Rathaus.SiteId, known.ToImmutableArray());
    }
}

public sealed record RathausVisitResult(ImmutableArray<RathausPetition> Learned, RathausPetition? Claimed)
{
    public bool NoNewPetitions => Claimed == null && Learned.IsEmpty;
}
