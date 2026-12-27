using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;
using Tavern.Core.Town;

namespace Tavern.Application;

public sealed record KeeperNotice(string Id, int Tick, string Title, string Text, bool Important, bool Pending = false);
public sealed record ContractDue(string MemberId, string Name, int PriceSilver, int PaidThroughTick)
{
    public bool Overrun { get; init; }
}

internal static class KeeperInbox
{
    private static string Date(int tick) => $"day {tick / 4 + 1}, {new TownClock(tick).Watch}";
    private static string Money(long kr) => kr % 60 == 0 ? $"{kr / 60} Sechser" : $"{kr} Kreuzer";
    private static string Site(string id) => CitySite.Find(id)?.Name ?? id;
    private static string Person(TownState state, string id) => state.Applicant(id)?.Name ?? id;

    // A warning is a preview. Do not spend a watch, write history or roll anything
    // until the keeper sends the command again with explicit consent.
    public static string? Confirm(TownState state, TownCommand command, PartyPreview? preview)
    {
        var warnings = new List<string>();
        var draft = command switch { Dispatch d => d.Draft, SearchExpedition s => s.Draft, _ => null };
        if (preview != null)
        {
            foreach (var period in preview.ResearchInterruptions)
                warnings.Add($"{Person(state, period.WizardId)} will abandon {period.Subject} and lose " +
                    $"{period.WatchesLost} watches of work" +
                    (period.SilverAlreadySpent == 0 ? "." : $" and {period.SilverAlreadySpent} Sechser already spent."));
        }
        if (command is ResolveContract contract)
        {
            bool owed = KeeperDecisions.EarnedOverrun(state, contract.MemberId);
            long price = 60L * KeeperDecisions.WeeklyCost(state, contract.MemberId);
            if (owed || contract.Renew && state.TreasuryKreuzer() < price)
                warnings.Add($"{Person(state, contract.MemberId)}{(owed ? " earned a week for late service, even on release" : " needs another week")}. " +
                    $"Pay {Money(price)} and leave {Money(state.TreasuryKreuzer() - price)} in the treasury?");
        }
        // Quote an offer before rolling it so the prompt cannot reveal acceptance.
        long priceKreuzer = command switch
        {
            StartRecruitment call => 60L * Hiring.CallFee(state, call.Advertise),
            Offer offer when state.FirstPlayable => 60L * PlaytestEconomy.WeeklyPay(state.Applicant(offer.ApplicantId)!, offer.Terms),
            FinishTownVisit { Service: { } order } => TownServices.CostKreuzer(state, order),
            FinishTownVisit { MarketPurchase: { } purchase } => state.Market!.CostKreuzer(state, purchase),
            _ => preview?.CostKreuzer ?? 0
        };
        long balance = state.TreasuryKreuzer();
        if (priceKreuzer > 0 && priceKreuzer > balance)
        {
            string terms = command switch
            {
                Offer => "If accepted, the first week",
                FinishTownVisit { Service.Service: TownService.Treatment } => "The full course, charged on treatment days,",
                _ => "This purchase"
            };
            warnings.Add($"{terms} costs {Money(priceKreuzer)}. That leaves {Money(balance - priceKreuzer)} before other receipts and payments. Proceed on credit?");
        }
        if (command is Pass or Dispatch or SearchExpedition or RunInn or FinishRecruitment or
            FinishExpeditionPreparation or FinishTownVisit or GatherRumours)
        {
            int boundary = state.Tick + 1;
            var care = TownServices.Treatment(state).Where(day => day.StartTick == boundary &&
                !(draft?.MemberIds.Contains(day.PatientId) ?? false)).Sum(day => day.PriceSilver);
            var upkeep = boundary % 4 == 0 ? TownServices.Catalogue.Where(o => o.DailyCost > 0 &&
                TownServices.Due(state, o) < boundary).Sum(o => o.DailyCost) : 0;
            if (care + upkeep > 0 && (care + upkeep) * 60L > balance - priceKreuzer)
                warnings.Add($"Scheduled care and supplies may require credit. Pay {care + upkeep} Sechser this watch?");
        }
        return warnings.Count == 0 ? null : string.Join("\n", warnings) +
            (draft == null ? "" : "\nSend this party anyway?");
    }

    public static ImmutableArray<KeeperNotice> Read(TownState town, TavernView view)
    {
        var notes = ImmutableArray.CreateBuilder<KeeperNotice>();
        if (town.Bankruptcy != null)
            notes.Add(new("bankruptcy", town.Tick, "Bankruptcy", town.Bankruptcy, true, true));
        else
        {
            if (town.DebtDeadline is int due)
                notes.Add(new($"debt:{due}", town.Tick, "The inn is in debt",
                    $"Clear the debt by {Date(due)}. A watch ending below −500 Sechser closes the inn.", true, true));
            foreach (var contract in view.ContractsDue)
                notes.Add(new($"due:{contract.MemberId}:{contract.PaidThroughTick}", town.Tick,
                    $"Contract due · {contract.Name}", contract.Overrun
                        ? $"A late return earned {contract.PriceSilver} Sechser even on release."
                        : $"Renew for {contract.PriceSilver} Sechser or end the contract.", true, true));
        }
        notes.AddRange(town.KeeperEvents.Reverse().Select(n => new KeeperNotice(n.Id, n.Tick, n.Title, n.Text, n.Important)));
        return notes.ToImmutable();
    }

    public static TownState Record(TownState before, TownState town, TownCommand command)
    {
        int tick = town.Tick;
        var events = town.KeeperEvents.ToBuilder();
        void Add(string id, string title, string text, bool important = false) =>
            events.Add(new($"{tick}:{id}", tick, title, text, important));

        if (command is AnswerIntroduction answer)
            Add("answered:" + answer.Id, answer.Accept ? "Joined the company" : "Invitation declined",
                Introductions.Find(answer.Id)!.Name + (answer.Accept ? " joined for a full share, with no upkeep." : " will stay behind."));
        if (before.FirstFuneralTick == null && town.FirstFuneralTick != null)
        {
            string names = string.Join(", ", town.Negotiations.Keys.Where(id =>
                town.Status(id) == Whereabouts.ConfirmedDead).Select(id => Person(town, id)));
            Add("first-funeral", "A place left empty", $"At the first funeral we lit a candle in memory of {names}.", true);
        }
        if (command is StartRecruitment call && Hiring.CallFee(before, call.Advertise) > 0)
            Add("call", town.CallIds.IsEmpty ? "Nobody answered the call" : "Recruitment opened", $"The call cost {Hiring.CallFee(before, call.Advertise)} Sechser.");
        if (command is Offer offer && town.IsHired(offer.ApplicantId))
            Add($"hire:{offer.ApplicantId}", "New hire", $"{Person(town, offer.ApplicantId)} accepted {offer.Terms} terms.");
        if (command is ResolveContract choice)
        {
            long cost = before.TreasuryKreuzer() - town.TreasuryKreuzer();
            Add($"contract:{choice.MemberId}:{before.Negotiations[choice.MemberId].PaidThroughTick}",
                choice.Renew ? "Contract renewed" : "Contract ended",
                $"{Person(town, choice.MemberId)}. " + (cost == 0 ? "Released without further pay." : $"Paid {Money(cost)}."));
        }

        foreach (var a in town.Research)
        {
            var p = a.Period;
            if (p.EndTick == null || !before.Research.Any(prev => prev.Period.WizardId == p.WizardId &&
                prev.Period.StartTick == p.StartTick && prev.Period.Status == ResearchStatus.InProgress)) continue;
            string result = p.Status switch { ResearchStatus.Learned => "learned", ResearchStatus.TooShort => "ran out of time studying", _ => "stopped studying" };
            Add($"study:{p.WizardId}:{p.StartTick}", "Research", $"{Person(town, p.WizardId)} {result} {p.Subject}.");
        }
        if (tick != before.Tick)
        {
            foreach (var a in town.Research.Where(a => a.Period.StartTick == tick))
                Add($"study-start:{a.Period.WizardId}", "Research begun",
                    $"{Person(town, a.Period.WizardId)} began studying {a.Period.Subject} for {a.Period.CommittedDays} days.");
            if (before.DebtDeadline != null && town.DebtDeadline == null)
                Add("solvent", "Debt cleared", "The inn has cleared its debts.");
            if (town.GeneratedRecruitmentEnabled)
            {
                var soon = town.Negotiations.Where(n => town.ActiveHire(n.Key) && n.Value.PaidThroughTick == tick + 3 &&
                    town.Status(n.Key) == Whereabouts.InTown).Select(n => n.Key).ToArray();
                if (soon.Length > 0)
                {
                    int total = soon.Sum(id => KeeperDecisions.WeeklyCost(town, id));
                    var names = soon.Select(id => $"{Person(town, id)} ({KeeperDecisions.WeeklyCost(town, id)})");
                    Add("pay", "Contracts expiring", $"{string.Join(", ", names)}. Paid through {Date(tick + 3)}. " +
                        $"Renewing all costs {total} Sechser, leaving {Money(town.TreasuryKreuzer() - total * 60L)} at today's balance.", true);
                }
            }

            // Only observations already published to the keeper can enter this history.
            foreach (var trip in town.Expeditions)
            {
                var entry = town.ReportedEntry(trip);
                var site = town.SiteFor(entry.Destination) is { } graph ? graph.Name :
                    entry.Destination == town.AuthoredQuarry?.Id ? town.AuthoredQuarry.Name : "the quarry";
                for (int i = 0; i < entry.Reports.Length; ++i)
                {
                    var r = entry.Reports[i];
                    if (r.ReturnTick != tick) continue;
                    string summary = r.JournalDelivery != null ? "A recovered account is now in the journal." :
                        $"{r.Returned.Length} returned. The inn received {r.Settlement.TavernSilver} Sechser.";
                    if (r.Missing.Length > 0)
                        summary += " Missing from this party — " + string.Join(", ", r.Missing.Select(id => Person(town, id))) + ".";
                    Add($"report:{entry.DepartureTick}:{i}", $"Report from {site}", summary + " See the journal.", true);
                }
                if (entry.ExpectedReturnTick == tick && entry.Reports.IsEmpty)
                    Add($"late:{entry.DepartureTick}", "Party overdue", $"No word from {site}. Check the expedition journal for search options.", true);
            }
            foreach (string id in town.Negotiations.Keys.Where(town.ActiveHire))
            {
                var status = town.Status(id);
                if (status is not (Whereabouts.ConfirmedDead or Whereabouts.Disappeared) || before.Status(id) == status)
                    continue;
                if (status == Whereabouts.ConfirmedDead)
                    Add($"death:{id}", "Death confirmed", $"{Person(town, id)} has died. See the memorial.", true);
                else
                    Add($"missing:{id}", "Disappearance", $"{Person(town, id)} has disappeared. Their fate is unknown.", true);
            }
            if (!before.HasSplitBlockReport() && town.HasSplitBlockReport())
                Add("split-block", "New destination", "A returning account reveals the way to Old Quarry (Split Block).", true);
            if (town.Market is { } market)
                foreach (var receipt in market.Receipts.Where(o => o.ReadyTick == tick && o.CollectionTick == null))
                    Add($"order:{receipt.PurchaseTick}", "Order ready",
                        $"Collect {market.Catalogue.Items.First(i => i.Id == receipt.ItemId).Name} at {Site(receipt.SellerId)}.", true);
            foreach (var service in TownServices.Catalogue.Where(o => o.LeadWatches > 0 && TownServices.Due(town, o) == tick))
                Add($"service:{service.Service}", "Work complete", $"{service.Name} is complete at the inn.", true);
            var previous = RathausView.Project(before);
            var current = RathausView.Project(town);
            if (!previous.HasNewPetitions && current.HasNewPetitions)
                Add("petitions", "More work posted", "Ask about new commissions at the Rathaus.");
            foreach (var p in current.Petitions.Where(p => p.CanClaim &&
                !previous.Petitions.Any(old => old.Petition.Id == p.Petition.Id && old.CanClaim)))
                Add($"reward:{p.Petition.Id}", "Payment available", $"Claim {p.Petition.RewardSilver} Sechser for {p.Petition.Title} at the Rathaus.");
        }
        if (events.Count > KeeperDecisions.HistoryLimit)
            events.RemoveRange(0, events.Count - KeeperDecisions.HistoryLimit);
        return town with { KeeperEvents = events.ToImmutable() };
    }
}
