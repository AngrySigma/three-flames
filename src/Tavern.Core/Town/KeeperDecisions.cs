using System;
using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;

namespace Tavern.Core.Town;

public sealed record KeeperEvent(string Id, int Tick, string Title, string Text, bool Important)
{
    // Old history has already been delivered. Only new important events enter the queue.
    public bool AwaitingAcknowledgement { get; init; }
}

public static class KeeperDecisions
{
    public const int DebtWatches = 12;
    public const int FloorKreuzer = -500 * PlaytestEconomy.KreuzerPerSechser;
    public const int HistoryLimit = 100;

    public static bool Due(TownState town, string id) =>
        town.GeneratedRecruitmentEnabled && town.ActiveHire(id) &&
        town.Negotiations[id].PaidThroughTick < town.Tick && town.Status(id) == Whereabouts.InTown;

    public static int WeeklyCost(TownState town, string id) =>
        PlaytestEconomy.WeeklyPay(town.Applicant(id)!, town.Negotiations[id].Terms);

    // A late return earns a week even when the keeper releases the traveller.
    public static bool EarnedOverrun(TownState town, string id) =>
        town.Expeditions.Any(e => e.Entry.Reports.Any(r =>
            r.ReturnTick > town.Negotiations[id].PaidThroughTick && r.Returned.Any(m => m.Id == id)));

    public static TownState Resolve(TownState town, string id, bool renew)
    {
        if (!Due(town, id)) throw new InvalidOperationException("The contract is not due.");
        var paid = town.Negotiations[id].PaidThroughTick!.Value;
        if (renew || EarnedOverrun(town, id))
            town = PlaytestEconomy.PayWeek(town, id, paid);
        if (renew) return town;

        var agreement = town.Negotiations[id] with { EndedTick = town.Tick };
        return WizardResearch.Interrupt(town, [id]) with
        {
            Negotiations = town.Negotiations.SetItem(id, agreement),
            PendingResearch = town.PendingResearch.Remove(id),
            RetainerAssignments = town.RetainerAssignments.RemoveAll(a => a.RetainerId == id)
        };
    }

    // Only the closing balance counts. Temporary expenses may be covered by an
    // account returning in this very watch. Work exclusively in whole Kreuzer.
    public static TownState Settle(TownState town)
    {
        if (!town.GeneratedRecruitmentEnabled) return town;
        long balance = town.TreasuryKreuzer();
        int? deadline = balance < 0 ? town.DebtDeadline ?? (int)Math.Min(int.MaxValue, (long)town.Tick + DebtWatches) : null;
        return town with { DebtDeadline = deadline,
            Bankruptcy = balance < FloorKreuzer ? "The inn closed the watch below the debt limit of −500 Sechser."
                : deadline <= town.Tick ? "The inn remained in debt at the end of the three-day grace period." : null };
    }
}
