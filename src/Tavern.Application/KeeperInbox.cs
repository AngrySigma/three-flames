using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;
using Tavern.Core.Town;
using Tavern.Core.World;
using static Tavern.Application.MoneyText;

namespace Tavern.Application;

public sealed record KeeperNotice(string Id, int Tick, string Title, string Text, bool Important, bool Pending = false);
public sealed record ContractDue(string MemberId, string Name, int PriceSilver, int PaidThroughTick)
{
    public bool Overrun { get; init; }
}

internal static class KeeperInbox
{
    private static string Date(int tick) => $"day {tick / 4 + 1}, {new TownClock(tick).Watch}";
    private static string Site(string id) => CitySite.Find(id)?.Name ?? id;
    private static string Person(TownState state, string id) => state.Applicant(id)?.Name ?? id;

    private static long ScheduledPayments(TownState state, PartyDraft? departure = null)
    {
        if (state.Tick == int.MaxValue) return 0;
        int boundary = state.Tick + 1;
        long care = TownServices.Treatment(state).Where(day => day.StartTick == boundary &&
            !(departure?.MemberIds.Contains(day.PatientId) ?? false)).Sum(day => (long)day.PriceSilver);
        long supplies = boundary % 4 == 0 ? TownServices.Catalogue.Where(o => o.DailyCost > 0 &&
            TownServices.Due(state, o) < boundary).Sum(o => o.DailyCost) : 0;
        return (care + supplies) * PlaytestEconomy.KreuzerPerSechser;
    }

    // A warning is a preview. Do not spend a watch, write history or roll anything
    // until the keeper sends the command again with explicit consent.
    public static string? Confirm(TownState state, TownCommand command, PartyPreview? preview, out bool credit)
    {
        credit = false;
        var warnings = new List<string>();
        var draft = command switch { Dispatch d => d.Draft, SearchExpedition s => s.Draft, _ => null };
        if (preview != null)
        {
            foreach (var period in preview.ResearchInterruptions)
                warnings.Add($"{Person(state, period.WizardId)} will abandon {period.Subject} and lose " +
                    $"{period.WatchesLost} watches of work" +
                    (period.SilverAlreadySpent == 0 ? "." : $" and {FromSechser(period.SilverAlreadySpent)} already spent."));
        }
        if (command is ResolveContract contract)
        {
            bool owed = KeeperDecisions.EarnedOverrun(state, contract.MemberId);
            long price = 60L * KeeperDecisions.WeeklyCost(state, contract.MemberId);
            credit = (owed || contract.Renew) && state.TreasuryKreuzer() < price;
            if (owed || credit)
                warnings.Add($"{Person(state, contract.MemberId)}{(owed ? " earned a week for late service, even on release" : " needs another week")}. " +
                    $"Pay {FromKreuzer(price)} and leave {FromKreuzer(state.TreasuryKreuzer() - price)} in the treasury?");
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
            credit = true;
            string terms = command switch
            {
                Offer => "If accepted, the first week",
                FinishTownVisit { Service.Service: TownService.Treatment } => "The full course, charged on treatment days,",
                _ => "This purchase"
            };
            warnings.Add($"{terms} costs {FromKreuzer(priceKreuzer)}. That leaves {FromKreuzer(balance - priceKreuzer)} before other receipts and payments. Proceed on credit?");
        }
        if (command is Pass or SpendWatchTogether or Dispatch or SearchExpedition or RunInn or FinishRecruitment or
            FinishExpeditionPreparation or FinishTownVisit or GatherRumours)
        {
            long scheduled = ScheduledPayments(state, draft);
            if (scheduled > 0 && scheduled > balance - priceKreuzer)
            {
                credit = true;
                warnings.Add($"Scheduled care and supplies may require credit. Pay {FromKreuzer(scheduled)} this watch?");
            }
        }
        return warnings.Count == 0 ? null : string.Join("\n", warnings) +
            (draft == null ? "" : "\nSend this party anyway?");
    }

    private const string PassKey = "world:inquisitor-pass";
    private const string PassTitle = "A Stranger on the Pass";
    private const string PassText = "The muleteers say a stranger has been stopping travellers above the last pasture. " +
        "Three mornings running now, in the same bend of the road.";

    // Older previews identified the stranger in both the inbox and archived
    // daily accounts. Replace only this report's copy, keeping its receipt.
    private static bool IsPassReport(string id) => id.AsSpan(id.IndexOf(':') + 1).SequenceEqual(PassKey);

    private static DailyAccount RestoreAccount(DailyAccount sheet)
    {
        if (!sheet.MandatoryNotices.Any(n => IsPassReport(n.Id))) return sheet;
        return sheet with
        {
            MandatoryNotices = [.. sheet.MandatoryNotices.Select(n => IsPassReport(n.Id)
                ? n with { Title = PassTitle, Text = PassText } : n)]
        };
    }

    // Move the read marker only across obsolete entries, never past an unread event.
    public static TownState RestoreHistory(TownState town)
    {
        var events = town.KeeperEvents.ToBuilder();
        int read = -1;
        for (int i = 0; i < events.Count; i++)
            if (events[i].Id == town.LastReadNotice) read = i;
        for (int i = 0; i < events.Count; i++)
        {
            var entry = events[i];
            if (IsPassReport(entry.Id))
                events[i] = entry with { Title = PassTitle, Text = PassText };
            string kind = entry.Id.Split(':', 3).ElementAtOrDefault(1) ?? "";
            if (kind is not ("call" or "hire" or "contract" or "answered")) continue;
            if (entry.AwaitingAcknowledgement)
                events[i] = entry with { AwaitingAcknowledgement = false };
            if (i == read + 1) read = i;
        }
        return town with { KeeperEvents = events.ToImmutable(), DailyAccounts = [.. town.DailyAccounts.Select(RestoreAccount)],
            LastReadNotice = read >= 0 ? events[read].Id : town.LastReadNotice };
    }

    private static KeeperEvent? FirstWaiting(TownState town)
    {
        if (town.GameOverReason != null || town.Introductions.Scheduled(town.Tick) != null) return null;
        KeeperEvent? scene = null;
        foreach (var e in town.KeeperEvents)
        {
            if (!e.AwaitingAcknowledgement) continue;
            if (!InnOpening.IsScene(e)) return e;
            scene ??= e;
        }
        return scene;
    }

    private static KeeperNotice Notice(KeeperEvent e) => new(e.Id, e.Tick, e.Title, e.Text, e.Important);

    // History has a read-through cursor. A popup can also be read on its own,
    // without advancing past quieter events. Pending decisions aren't history.
    public static ImmutableArray<KeeperNotice> Unread(TownState town) =>
        [.. town.KeeperEvents.Reverse().TakeWhile(e => e.Id != town.LastReadNotice)
            .Where(e => !e.Important || e.AwaitingAcknowledgement).Select(Notice)];

    public static KeeperNotice? Blocking(TownState town) =>
        FirstWaiting(town) is { } first ? Notice(first) : null;

    public static TownState Acknowledge(TownState town, string id)
    {
        if (FirstWaiting(town) is not { } first || first.Id != id) return town;
        var events = town.KeeperEvents.ToBuilder();
        events[events.IndexOf(first)] = first with { AwaitingAcknowledgement = false };
        return Store(town, events);
    }

    public static ImmutableArray<KeeperNotice> Read(TownState town, TavernView view)
    {
        var notes = ImmutableArray.CreateBuilder<KeeperNotice>();
        if (town.GameOverReason is { } ending)
            notes.Add(ending == town.Bankruptcy ? new("bankruptcy", town.Tick, "Bankruptcy", ending, true, true) :
                new("rf-release", town.Tick, "The last pin", ending, true, true));
        else
        {
            if (town.DebtDeadline is int due)
                notes.Add(new($"debt:{due}", town.Tick, "The inn is in debt",
                    $"Clear the debt by {Date(due)}. A watch ending below {FromKreuzer(KeeperDecisions.FloorKreuzer)} closes the inn.", true, true));
            foreach (var contract in view.ContractsDue)
                notes.Add(new($"due:{contract.MemberId}:{contract.PaidThroughTick}", town.Tick,
                    $"Contract due · {contract.Name}", contract.Overrun
                        ? $"A late return earned {FromSechser(contract.PriceSilver)} even on release."
                        : $"Renew for {FromSechser(contract.PriceSilver)} or end the contract.", true, true));
        }
        notes.AddRange(town.KeeperEvents.Reverse().Select(Notice));
        return notes.ToImmutable();
    }

    internal static KeeperEvent Entry(int tick, string id, string title, string text, bool important) =>
        new($"{tick}:{id}", tick, title, text, important) { AwaitingAcknowledgement = important };

    // Opening history only. Loading a save or advancing the clock never schedules a second copy.
    public static ImmutableArray<KeeperEvent> WorldNewsPreview(int tick) =>
    [
        Entry(tick, PassKey, PassTitle, PassText, true),
        Entry(tick, "world:avalanche-keep", "The Keep Beneath the Snow",
            "An avalanche swept the far side of the mountain last night. At first light the shepherds saw a stone keep " +
            "where the snow had been. One of them claims there was a light in the upper window.", true),
        Entry(tick, "review:control", "Road conditions", "The lower road is muddy after last night's rain.", true)
    ];

    public static TownState Record(TownState before, TownState town, bool creditConfirmed)
    {
        int tick = town.Tick;
        var events = town.KeeperEvents.ToBuilder();
        void Add(string id, string title, string text, bool important = false) =>
            events.Add(Entry(tick, id, title, text, important));

        if (before.FirstFuneralTick == null && town.FirstFuneralTick != null)
        {
            string names = string.Join(", ", town.Negotiations.Keys.Where(id =>
                town.Status(id) == Whereabouts.ConfirmedDead).Select(id => Person(town, id)));
            Add("first-funeral", "A place left empty", $"At the first funeral we lit a candle in memory of {names}.");
        }

        foreach (var a in town.Research)
        {
            var p = a.Period;
            if (p.EndTick == null || !before.Research.Any(prev => prev.Period.WizardId == p.WizardId &&
                prev.Period.StartTick == p.StartTick && prev.Period.Status == ResearchStatus.InProgress)) continue;
            string result = p.Status switch { ResearchStatus.Learned => "learned", ResearchStatus.TooShort => "ran out of time studying", _ => "stopped studying" };
            bool interrupted = p.Status == ResearchStatus.Interrupted;
            string detail = interrupted ? $" Lost {p.EndTick - p.StartTick} watches of work." : "";
            if (interrupted && p.CostSilver > 0) detail += $" The {FromSechser(p.CostSilver)} spent cannot be recovered.";
            Add($"study:{p.WizardId}:{p.StartTick}", interrupted ? "Research interrupted" : "Research",
                $"{Person(town, p.WizardId)} {result} {p.Subject}." + detail, interrupted);
        }
        if (tick != before.Tick)
        {
            foreach (var a in town.Research.Where(a => a.Period.StartTick == tick))
                Add($"study-start:{a.Period.WizardId}", "Research begun",
                    $"{Person(town, a.Period.WizardId)} began studying {a.Period.Subject} for {a.Period.CommittedDays} days.");
            if (town.DebtDeadline is int due && town.GameOverReason == null)
            {
                if (before.DebtDeadline == null && !creditConfirmed)
                    Add("credit", "The inn entered debt",
                        $"The balance fell to {FromKreuzer(town.TreasuryKreuzer())}. Restore it to zero by {Date(due)} to keep the inn open.", true);
                else if (due - tick == 4)
                    Add("deadline", "One day to clear the debt",
                        $"The inn owes {FromKreuzer(-town.TreasuryKreuzer())}. Clear the debt by {Date(due)} or the inn will close.", true);
            }
            if (before.DebtDeadline != null && town.DebtDeadline == null)
                Add("solvent", "Debt cleared", "The inn has cleared its debts.");
            if (town.GeneratedRecruitmentEnabled)
            {
                long scheduled = ScheduledPayments(town);
                if (scheduled > town.SpendableKreuzer() && town.GameOverReason == null)
                    Add("shortfall", "Payment exceeds available credit",
                        $"Care and supplies cost {FromKreuzer(scheduled)} next watch. " +
                        $"The inn will close if its final balance falls below {FromKreuzer(KeeperDecisions.FloorKreuzer)}.", true);
                var soon = town.Negotiations.Where(n => town.ActiveHire(n.Key) && n.Value.PaidThroughTick == tick + 3 &&
                    town.Status(n.Key) == Whereabouts.InTown).Select(n => n.Key).ToArray();
                if (soon.Length > 0)
                {
                    int total = soon.Sum(id => KeeperDecisions.WeeklyCost(town, id));
                    var names = soon.Select(id => $"{Person(town, id)} ({FromSechser(KeeperDecisions.WeeklyCost(town, id))})");
                    string warning = total * 60L > town.SpendableKreuzer() ? " Renewing everyone would exceed the credit limit." : "";
                    Add("pay", "Contracts expiring", $"{string.Join(", ", names)}. Paid through {Date(tick + 3)}. " +
                        $"Renewing all costs {FromSechser(total)}, leaving {FromKreuzer(town.TreasuryKreuzer() - total * 60L)} at today's balance." + warning, true);
                }
            }

            // Only observations already published to the keeper can enter this history.
            foreach (var trip in town.Expeditions)
            {
                var entry = town.ReportedEntry(trip);
                var mouth = MegadungeonEntrances.For(entry.Destination);
                var site = mouth != null ? mouth.Name : town.SiteFor(entry.Destination) is { } graph ? graph.Name :
                    entry.Destination == town.AuthoredQuarry?.Id ? town.AuthoredQuarry.Name : "the quarry";
                for (int i = 0; i < entry.Reports.Length; ++i)
                {
                    var r = entry.Reports[i];
                    if (r.ReturnTick != tick) continue;
                    string summary = r.JournalDelivery != null ? "A recovered account is now in the journal." :
                        $"{r.Returned.Length} returned. The inn received {FromSechser(r.Settlement.TavernSilver)}.";
                    if (r.Missing.Length > 0)
                        summary += " Missing from this party — " + string.Join(", ", r.Missing.Select(id => Person(town, id))) + ".";
                    Add($"report:{entry.DepartureTick}:{i}", $"Report from {site}", summary + " See the journal.", true);
                }
                if (entry.ExpectedReturnTick == tick && entry.Reports.IsEmpty)
                    Add($"late:{entry.DepartureTick}", "Party overdue", mouth == null
                        ? $"No word from {site}. Check the expedition journal for search options."
                        : $"No word from {site}.", true);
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
                Add($"reward:{p.Petition.Id}", "Payment available", $"Claim {FromSechser(p.Petition.RewardSilver)} for {p.Petition.Title} at the Rathaus.");
        }
        return Store(town, events);
    }

    private static TownState Store(TownState town, ImmutableArray<KeeperEvent>.Builder events)
    {
        if (town.GameOverReason == null) InnOpening.Schedule(events, town.Tick);
        if (events.Count > KeeperDecisions.HistoryLimit)
        {
            // Keep the cursor even if an unattended client fills the history
            // before acknowledging the welcome. Older scenes age out normally.
            var last = events.LastOrDefault(InnOpening.IsScene);
            while (events.Count > KeeperDecisions.HistoryLimit)
                events.RemoveAt(events[0] == last && !InnOpening.Complete(last) ? 1 : 0);
        }
        return town with { KeeperEvents = events.ToImmutable() };
    }
}
