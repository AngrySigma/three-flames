using Tavern.Application;
using Tavern.Core.Expeditions;
using Tavern.Core.Town;

namespace Tavern.CampaignPlayer;

internal sealed class CampaignPlayer(GameSession game, Options options)
{
    internal const int DesiredParty = 4;
    private const int MinimumParty = 2;
    private const int MaxRecruitmentWatchesPerTrip = 2;
    private const int MaxShopsPerTrip = 2;
    private const int OverdueGrace = 3;
    private const int MaxNoProgressTrips = 3;
    private const long SupplyReserve = 600;
    private readonly HashSet<int> searched = [];
    private readonly HashSet<(int Departure, int Index)> reported = [];
    private readonly Dictionary<string, int> staleTrips = new(StringComparer.Ordinal);
    private readonly Advice advice = new(options);
    private int trips, noDispatchWatches;
    private bool confirmationRequired;
    private TavernView View => game.GetView();
    private int Tick => View.Time.Tick;
    private bool TimeLeft => !confirmationRequired && View is { GameOverReason: null } view && view.Time.Tick < options.MaxWatches;

    internal async Task<int> Run()
    {
        Program.Emit("campaign_start", new { options.Seed, options.PolicySeed, options.Trips, options.MaxWatches,
            starting_tick = Tick, options.ConfirmWarnings, destinations = View.Destinations.Select(d => d.Id), View.TreasuryKreuzer });
        string reason = "trip_limit";
        while (trips < options.Trips && TimeLeft)
        {
            int beforeRound = Tick;
            for (int i = 0; i < MaxRecruitmentWatchesPerTrip && TimeLeft && Ready(View).Count() < DesiredParty; i++)
            {
                if (!await Recruit()) break;
            }

            if (Ready(View).Count() < MinimumParty)
            {
                if (Ready(View).Count() + Recoverable(View) < MinimumParty && !CanAffordClassed(View))
                {
                    reason = "insufficient_party_and_funds";
                    break;
                }
                if (!await WaitForProgress(beforeRound)) { reason = "party_unavailable"; break; }
                continue;
            }

            if (View.Destinations.IsEmpty)
            {
                if (TimeLeft && game.Validate(new GatherRumours(Tick)) == null) await Commit(new GatherRumours(Tick));
                if (!await WaitForProgress(beforeRound)) { reason = "no_known_destination"; break; }
                continue;
            }

            bool anyFresh = View.Destinations.Any(d => staleTrips.GetValueOrDefault(d.Id) < MaxNoProgressTrips);
            bool searchAvailable = Ready(View).Count() >= MinimumParty && View.SearchableDepartures.Any(t => !searched.Contains(t));
            if (!anyFresh && !searchAvailable) { reason = "no_progress_in_known_destinations"; break; }

            await Shop();
            if (!TimeLeft) break;
            if (!await Commit(new StartExpeditionPreparation(Tick))) break;
            var choices = Strategy.Expeditions(game, View, options.PolicySeed, staleTrips, searched, trips < options.StarterTrips);
            if (choices.Count == 0)
            {
                // A failed draft or an organised expedition still away costs at most one preparation watch.
                Program.Emit("no_legal_dispatch", new { tick = Tick, roster = Ready(View).Select(h => h.Person.Id),
                    destinations = View.Destinations.Select(d => d.Id), View.TreasuryKreuzer });
                await Commit(new FinishExpeditionPreparation(Tick));
                if (!await WaitForProgress(beforeRound)) { reason = "no_legal_dispatch"; break; }
                continue;
            }

            var choice = await advice.Choose(choices, View, trips + 1);
            var prior = View;
            var destination = choice.Destination;
            if (!await Commit(choice.Command)) break;
            trips++;
            noDispatchWatches = 0;
            int departure = Tick;
            if (choice.Command is SearchExpedition search) searched.Add(search.DepartureTick);
            long expected = View.Library.Single(e => e.DepartureTick == departure).ExpectedReturnTick;
            while (TimeLeft && Tick < Math.Min(expected + OverdueGrace, options.MaxWatches) &&
                !View.Library.Single(e => e.DepartureTick == departure).Reports.Any())
                await Commit(new Pass(Tick));

            // Search and split parties may have a public report before every member is accounted for.
            while (TimeLeft && Tick < Math.Min(expected + OverdueGrace, options.MaxWatches) && ActiveAway(departure))
                await Commit(new Pass(Tick));

            var resulting = View.Library.Single(e => e.DepartureTick == departure);
            var current = View;
            var reward = Strategy.Reward(prior, current, resulting, destination);
            bool progressed = reward.Silver > 0 || reward.NewRooms > 0 || reward.NewPassages > 0 ||
                reward.NewDestinations > 0 || reward.NewFinds > 0;
            staleTrips[destination] = progressed ? 0 : staleTrips.GetValueOrDefault(destination) + 1;
            Program.Emit("trip_result", new { trip = trips, departure_tick = departure, end_tick = Tick,
                expected_return_tick = expected, destination, selected = choice.Id, choice.Score, reward,
                resulting.PackedSupplies, resulting.SupplyPurchases,
                report_count = resulting.Reports.Length, members = current.Roster.Where(h => resulting.Roster.Contains(h.Person.Id))
                    .Select(h => new { id = h.Person.Id, h.Person.Name, h.Status, h.Condition, h.Experience }),
                current.TreasuryKreuzer, knowledge = current.Destinations.FirstOrDefault(d => d.Id == destination) });
            Reload();
        }
        if (View.GameOverReason != null) reason = "bankruptcy";
        else if (confirmationRequired) reason = "confirmation_required";
        else if (!TimeLeft && trips < options.Trips) reason = "watch_limit";
        Program.Emit("campaign_end", new { reason, trips, tick = Tick, View.TreasuryKreuzer, View.GameOverReason,
            destinations = View.Destinations.Select(d => d.Id), roster = View.Roster.Select(h => new { h.Person.Id, h.Status, h.Condition }),
            report_count = reported.Count, advice_requests = advice.Requests, advice_accepted = advice.Accepted });
        return reason == "trip_limit" ? 0 : 3;
    }

    private bool ActiveAway(int departure) => View.Library.Single(e => e.DepartureTick == departure).Roster
        .Any(id => View.Roster.Any(h => h.Person.Id == id && h.Status == Whereabouts.Away));

    internal static IEnumerable<HireView> Ready(TavernView view) => view.Roster.Where(h =>
        h.Status == Whereabouts.InTown && h.Person.Kind == HireKind.Adventurer &&
        h.Condition is { Mobile: true, Retired: false, Wounds: > 0 });

    private static int Recoverable(TavernView view) => view.Roster.Count(h =>
        h.Status == Whereabouts.InTown && h.Person.Kind == HireKind.Adventurer &&
        h.Condition is { Retired: false } && !Ready(view).Contains(h));

    private static bool CanAffordClassed(TavernView view) => view.TreasuryKreuzer >=
        SupplyReserve + (25L + view.RecruitmentFeeSilver) * PlaytestEconomy.KreuzerPerSechser;

    private async Task<bool> WaitForProgress(int roundStart)
    {
        if (!TimeLeft) return false;
        if (Tick == roundStart) await Commit(new Pass(Tick));
        noDispatchWatches += Tick - roundStart;
        return noDispatchWatches < 12;
    }

    private async Task<bool> Recruit()
    {
        if (!CanAffordClassed(View)) return false;
        if (!await Commit(new StartRecruitment(Tick))) return false;
        var considered = new HashSet<string>(StringComparer.Ordinal);
        while (Ready(View).Count() < DesiredParty)
        {
            var view = View;
            var ordered = view.Applicants.Where(a => !a.OfferClosed && a.Person.Kind == HireKind.Adventurer && !considered.Contains(a.Person.Id))
                .OrderByDescending(a => Strategy.HireScore(a, Ready(view), options.PolicySeed, Tick)).ThenBy(a => a.Person.Id, StringComparer.Ordinal);
            var applicant = ordered.FirstOrDefault();
            if (applicant == null) break;
            considered.Add(applicant.Person.Id);
            long budget = view.TreasuryKreuzer - SupplyReserve;
            bool Affordable(HiringQuote quote) => (quote.PrepaidWeekSechser ?? 0L) * PlaytestEconomy.KreuzerPerSechser <= budget;
            if (!Affordable(applicant.StandardOffer)) continue;
            var terms = Affordable(applicant.ImprovedOffer) ? OfferTerms.Improved : OfferTerms.Standard;
            var offer = new Offer(Tick, applicant.Person.Id, terms);
            if (game.Validate(offer) == null && !await Commit(offer)) return false;
        }
        await Commit(new FinishRecruitment(Tick));
        return true;
    }

    private async Task Shop()
    {
        for (int count = 0; count < MaxShopsPerTrip && TimeLeft; count++)
        {
            var view = View;
            var desire = Strategy.Shop(view, options.PolicySeed);
            if (desire == null) break;
            var (seller, quote) = desire.Value;
            var open = new StartTownVisit(Tick, seller.SiteId);
            if (game.Validate(open) != null) break;
            if (!await Commit(open)) return;
            var buy = new FinishTownVisit(Tick)
            {
                MarketPurchase = new MarketPurchaseRequest(quote.Equipment.Id, 1, quote.Equipment.CityPriceKreuzer)
            };
            if (game.Validate(buy) == null) await Commit(buy);
            else await Commit(new FinishTownVisit(Tick));
        }
    }

    private async Task<bool> Commit(TownCommand command)
    {
        if (!await Execute(command)) return false;
        if (View.Visitor is { } guest && !await Execute(new AnswerIntroduction(Tick, guest.Id, true)))
            return false;
        while (View.ContractsDue.FirstOrDefault() is { } due)
        {
            long price = (long)due.PriceSilver * PlaytestEconomy.KreuzerPerSechser;
            bool renew = due.Overrun || View.TreasuryKreuzer - price >= SupplyReserve;
            if (!await Execute(new ResolveContract(Tick, due.MemberId, renew))) break;
            if (View.ContractsDue.Contains(due)) throw new InvalidOperationException("Contract decision made no progress.");
        }
        return true;
    }

    private async Task<bool> Execute(TownCommand command)
    {
        string? failure = game.Validate(command);
        if (failure != null) throw new InvalidOperationException($"{command.GetType().Name}: {failure}");
        var before = View;
        var result = await game.CommitAsync(command);
        if (!result.Committed && result.Confirmation is { } warning)
        {
            Program.Emit("confirmation", new { tick = command.ExpectedTick, action = command.GetType().Name,
                warning, confirmed = options.ConfirmWarnings });
            if (!options.ConfirmWarnings)
            {
                confirmationRequired = true;
                return false;
            }
            command = command with { Confirmed = true };
            result = await game.CommitAsync(command);
        }
        Program.Emit("command", new { tick = command.ExpectedTick, action = command.GetType().Name, command = (object)command,
            result.Outcome, result.Error, after_tick = result.View.Time.Tick, treasury_before = before.TreasuryKreuzer,
            treasury_after = result.View.TreasuryKreuzer, market_receipt = result.MarketReceipt });
        if (!result.Committed) throw new InvalidOperationException(result.Error ?? "Command rejected.");
        foreach (var notice in result.View.Notices.ExceptBy(before.Notices.Select(n => n.Id), n => n.Id).Reverse())
            Program.Emit("notice", notice);
        PublishReports(result.View);
        return true;
    }

    private void PublishReports(TavernView view)
    {
        foreach (var entry in view.Library)
        for (int index = 0; index < entry.Reports.Length; index++)
        {
            if (!reported.Add((entry.DepartureTick, index))) continue;
            var report = entry.Reports[index];
            Program.Emit("report", new { entry.DepartureTick, entry.Destination, report_index = index,
                report.ReturnTick, report.SideReport, report.JournalDelivery, report.Returned, report.Missing,
                report.TreasureSilver, report.Settlement, events = report.Log,
                journal = JournalProse.Render(view, new ReportReference(entry.DepartureTick, index)),
                knowledge = view.Destinations.FirstOrDefault(d => d.Id == entry.Destination) });
        }
    }

    private void Reload()
    {
        string fingerprint = JsonFingerprint(View);
        // The normal commit path already persists to options.Save. Loading that path exercises the real boundary.
        game = GameSession.Load(options.Save);
        if (fingerprint != JsonFingerprint(View)) throw new InvalidOperationException("Public view changed on save reload.");
        Program.Emit("reload", new { tick = Tick, after_trip = trips, public_view_unchanged = true });
    }

    private static string JsonFingerprint(TavernView view) => System.Text.Json.JsonSerializer.Serialize(view, Program.Json);
}
