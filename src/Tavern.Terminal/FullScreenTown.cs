using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Tavern.Application;
using Tavern.Core.Expeditions;
using Tavern.Core.Town;
using static Tavern.Application.MoneyText;

namespace Tavern.Terminal;

internal sealed class FullScreenTown(GameSession game)
{
    private enum Page
    {
        Town, Recruits, Party, Journal, Supplies, Destinations, SearchTargets, Review, Briefing, BriefingChoices,
        Employers, Market, MarketOrder, Notices, Talk, History
    }
    private enum Focus { Tabs, List, Actions }
    private enum Action
    {
        Search, CycleRole, FinishSearch, OfferStandard, OfferImproved, Pass, GatherRumours, Quit,
        ToggleMember, MoveLater, ChooseSupplies, ReviewDispatch, ToggleSupply, Back,
        ChooseSearchTarget, ClearSearchTarget, ReviewSearch, ConfirmDeparture, PrepareExpedition, FinishPreparation,
        ChooseDestination, SelectDestination, VisitRathaus, FinishTownVisit, UseService, ChooseBriefing,
        ImproveSearch, ChooseEmployer, SelectEmployer, OpenMarket, ReviewPurchase, AdjustOrder, MarketOrderBack,
        Renew, Release, Talk, SpendWatch, History
    }

    private sealed record Choice(string Id, string Label);
    private sealed record Control(Action Action, string Label, string? Unavailable = null, int? DepartureTick = null,
        RathausVisitAction? RathausAction = null, TownCommand? MarketCommand = null, int QuantityStep = 0);
    private sealed record Screen(string Heading, List<Choice> Choices, List<string> Details, List<Control> Controls);

    private const int MinimumWidth = 25;
    private const int MinimumHeight = 10;
    private static readonly Page[] allTabs = [Page.Town, Page.Recruits, Page.Party, Page.Notices, Page.Journal];
    private static readonly Page[] reviewTabs = [Page.Town, Page.Notices, Page.Journal];
    private static Page[] Tabs(TavernView view)
    {
        if (view.Visitor != null) return [Page.Town];
        if (view.GameOverReason != null || !view.ContractsDue.IsEmpty)
            return view.SceneHistory.IsEmpty ? reviewTabs : [Page.Town, Page.Talk, Page.Notices, Page.Journal];
        return PersonaMenu.Visible(view)
            ? [Page.Town, Page.Recruits, Page.Party, Page.Talk, Page.Notices, Page.Journal]
            : allTabs;
    }
    private readonly Dictionary<Page, string> selections = [];
    private PartyDraft draft = Program.NewDraft(game.GetView());
    private string? destinationId;
    private BriefingMenu.Choice? briefing;
    private TownCommand? reviewedDeparture;
    private string? employerId;
    private string marketFilter = "";
    private int marketQuantity = 1;
    private Page page = Page.Town;
    private Focus focus = Focus.Actions;
    private int actionIndex, detailOffset;
    private string status = "";
    private bool quit;
    private CancellationToken stopping;

    public async Task Run()
    {
        var initial = game.GetView();
        if (initial.Activity == TownActivity.ExpeditionPreparation) Open(Page.Party, Focus.List);
        else if (MarketMenu.ActiveSeller(initial) != null) Open(Page.Market, Focus.List);
        using var stop = new CancellationTokenSource();
        stopping = stop.Token;
        void Cancel(object? sender, ConsoleCancelEventArgs args)
        {
            args.Cancel = true;
            stop.Cancel();
        }
        Console.CancelKeyPress += Cancel;
        Console.Write("\u001b[?1049h\u001b[?25l");
        try
        {
            while (!quit && !stop.IsCancellationRequested)
            {
                var view = game.GetView();
                if (view.BlockingNotice is { } notice)
                {
                    if (await Prompt(Program.NoticeLine(notice), acknowledgment: true))
                    {
                        try { await game.AcknowledgeNoticeAsync(notice.Id); }
                        catch (Exception ex) when (Program.IsFileError(ex))
                        {
                            await Prompt("Could not save the acknowledgment. Check the file path and permissions.", acknowledgment: true);
                        }
                    }
                    continue;
                }
                if (!Tabs(view).Contains(CurrentTab)) Open(Page.Town, Focus.Actions);
                var screen = BuildScreen(view);
                var size = TerminalFrame.Size();
                actionIndex = Math.Clamp(actionIndex, 0, Math.Max(0, screen.Controls.Count - 1));
                if (focus == Focus.List && screen.Choices.Count == 0)
                    focus = Focus.Actions;
                if (focus == Focus.Actions && screen.Controls.Count == 0)
                    focus = Focus.Tabs;

                int listIndex = screen.Choices.FindIndex(choice => choice.Id == selections.GetValueOrDefault(page));
                if (listIndex < 0 && screen.Choices.Count > 0) listIndex = 0;
                if (listIndex >= 0) selections[page] = screen.Choices[listIndex].Id;
                int detailPageRows = Draw(view, screen, size, listIndex);

                if (await ReadKey(size) is { } key)
                    await HandleKey(key, screen, view, listIndex, detailPageRows);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        finally
        {
            Console.CancelKeyPress -= Cancel;
            Console.Write("\u001b[0m\u001b[?25h\u001b[?1049l");
        }
    }

    private async Task<ConsoleKeyInfo?> ReadKey((int Width, int Height) size)
    {
        while (!Console.KeyAvailable && size == TerminalFrame.Size())
            await Task.Delay(60, stopping);
        if (stopping.IsCancellationRequested || !Console.KeyAvailable) return null;
        if (ControlsFit(size) && ControlsFit(TerminalFrame.Size())) return Console.ReadKey(intercept: true);
        while (!stopping.IsCancellationRequested && Console.KeyAvailable)
            Console.ReadKey(intercept: true);
        return null;
    }

    private async Task<bool> Prompt(string message, bool acknowledgment, string? heading = null)
    {
        int offset = 0;
        while (!stopping.IsCancellationRequested)
        {
            var size = TerminalFrame.Size();
            var frame = new TerminalFrame(size.Width, size.Height);
            int rows = 0;
            if (!ControlsFit(size)) frame.Add($"Resize to {MinimumWidth} × {MinimumHeight} or larger.");
            else
            {
                frame.Add(heading ?? (acknowledgment ? "Keeper notice" : "Confirm action"), TerminalFrame.Emphasis);
                (offset, rows) = frame.AddBody([], -1, false, message.Split('\n').ToList(), offset, size.Height - 2);
                frame.Add(acknowledgment ? "Enter OK" : "Y Proceed   Esc Cancel", TerminalFrame.Selected);
            }
            frame.Paint();
            switch ((await ReadKey(size))?.Key)
            {
                case ConsoleKey.Enter: return acknowledgment;
                case ConsoleKey.Y when !acknowledgment: return true;
                case ConsoleKey.Escape or ConsoleKey.N when !acknowledgment: return false;
                case ConsoleKey.PageDown: offset += rows; break;
                case ConsoleKey.PageUp: offset = Math.Max(0, offset - rows); break;
            }
        }
        return false;
    }

    private async Task<string?> ChooseReply(PersonaPreview preview, bool spend)
    {
        int selected = -1, offset = 0;
        bool reveal = false;
        while (!stopping.IsCancellationRequested)
        {
            var size = TerminalFrame.Size();
            var frame = new TerminalFrame(size.Width, size.Height);
            int rows = 0;
            if (!ControlsFit(size)) frame.Add($"Resize to {MinimumWidth} × {MinimumHeight} or larger.");
            else
            {
                frame.Add(spend ? "Elsbeth · 1 watch" : "Elsbeth · free", TerminalFrame.Emphasis);
                var body = preview.Lines.Select(PersonaMenu.Line).ToList();
                body.Add("");
                body.Add("How do you reply?");
                int start = body.Count;
                for (int i = 0; i < preview.Choices.Length; i++)
                    body.Add($"{(i == selected ? "›" : " ")} {TerminalFrame.Clean(preview.Choices[i])}");
                if (reveal)
                {
                    offset = TerminalFrame.Wrap(body.Take(start + selected), frame.Width).Count();
                    reveal = false;
                }
                (offset, rows) = frame.AddBody([], -1, false, body, offset, size.Height - 2);
                frame.Add(frame.Width >= 48 ? "↑/↓ Select  Enter Reply  Esc Cancel  PgUp/PgDn" : "↑↓ Pick  Enter  Esc Back",
                    TerminalFrame.Selected);
            }
            frame.Paint();
            switch ((await ReadKey(size))?.Key)
            {
                case ConsoleKey.Escape: return null;
                case ConsoleKey.Enter when selected >= 0: return preview.Choices[selected];
                case ConsoleKey.UpArrow:
                    selected = Step(Math.Max(0, selected), -1, preview.Choices.Length);
                    reveal = true;
                    break;
                case ConsoleKey.DownArrow:
                    selected = Step(selected, 1, preview.Choices.Length);
                    reveal = true;
                    break;
                case ConsoleKey.PageDown: offset += rows; break;
                case ConsoleKey.PageUp: offset = Math.Max(0, offset - rows); break;
            }
        }
        return null;
    }

    private Screen BuildScreen(TavernView view)
    {
        return page switch
        {
            Page.Town => Town(view),
            Page.Recruits => Recruits(view),
            Page.Employers => Employers(view),
            Page.Market or Page.MarketOrder => Market(view),
            Page.Journal => Journal(view),
            Page.Talk when view.GameOverReason != null || !view.ContractsDue.IsEmpty => History(view),
            Page.Talk => Conversations(view),
            Page.History => History(view),
            Page.Notices => new("Keeper notices · newest first", [], Program.NoticeLines(view).ToList(), []),
            Page.Destinations => Destinations(view),
            Page.SearchTargets => SearchTargets(view),
            Page.Briefing or Page.BriefingChoices => Briefing(view),
            _ => Party(view)
        };
    }

    private Screen Conversations(TavernView view)
    {
        var choices = view.Personas.Select(p => new Choice(p.MemberId, p.Name)).ToList();
        List<string> details = [];
        List<Control> controls = [];
        if (!view.Personas.IsEmpty)
        {
            var person = view.Personas.FirstOrDefault(p => p.MemberId == selections.GetValueOrDefault(page))
                ?? view.Personas[0];
            details.Add(PersonaMenu.Relationship(person));
            controls.Add(new(Action.Talk, PersonaMenu.Talk, person.CanTalk ? null : "Talk unavailable."));
            controls.Add(new(Action.SpendWatch, PersonaMenu.Spend(person),
                person.CanSpendWatch ? null : "A watch together is unavailable."));
        }
        controls.Add(new(Action.History, $"{PersonaMenu.History} ({view.SceneHistory.Length})",
            view.SceneHistory.IsEmpty ? "No conversations yet." : null));
        return new("Conversations", choices, details, controls);
    }

    private Screen History(TavernView view)
    {
        var choices = view.SceneHistory.Select((s, i) =>
            new Choice(i.ToString(), $"{i + 1}. {PersonaMenu.Title(s)} · {PersonaMenu.Speakers(s)}")).ToList();
        int index = choices.FindIndex(c => c.Id == selections.GetValueOrDefault(page));
        return new(PersonaMenu.History, choices, PersonaMenu.Lines(view.SceneHistory[Math.Max(0, index)]).ToList(), []);
    }

    private Screen Town(TavernView view)
    {
        var details = view.Notices.Where(n => n.Pending).Select(Program.NoticeLine).ToList();
        if (view.GameOverReason is { } reason)
            return new("Game over", [], [reason, "Open Notices or Journal to review the campaign.", .. details],
                [new(Action.Quit, "Quit")]);
        if (view.Visitor is { } visitor)
        {
            var answer = new AnswerIntroduction(view.Time.Tick, visitor.Id, true);
            return new(visitor.Name, [], [.. Program.IntroductionLines(view, visitor)],
                [new(Action.UseService, $"Accept · {visitor.Welcome}", MarketCommand: answer),
                 new(Action.UseService, $"Decline · {visitor.Decline}", MarketCommand: answer with { Accept = false }),
                 new(Action.Quit, "Quit")]);
        }
        if (!view.ContractsDue.IsEmpty)
        {
            var due = view.ContractsDue[0];
            return new($"Contracts due · {due.Name}", [], [.. Program.ContractLines(view), .. details],
                [new(Action.Renew, $"Renew · {FromSechser(due.PriceSilver)}", game.Validate(new ResolveContract(view.Time.Tick, due.MemberId, true))),
                 new(Action.Release, Program.ReleaseLabel(due)), new(Action.Quit, "Quit")]);
        }
        var serviceControls = ServiceMenu.Choices(view, includeSellers: false).Select(option =>
            new Control(Action.UseService, option.Label, game.Validate(option.Command), MarketCommand: option.Command));
        if (view.ActiveTownVisit == null || view.Rathaus.CanInquire)
            details.AddRange(Program.RathausDetails(view.Rathaus));
        if (details.Count > 0) details.Add("");
        details.AddRange(BeneathMenu.Town(view));
        details.Add("Hired roster");
        if (view.Roster.IsEmpty) details.Add("No hires yet.");
        foreach (var hire in view.Roster)
        {
            string condition = hire.Condition is { } health ? $" — {Program.Health(health)}" : "";
            string location = hire.Status == Whereabouts.InTown ? "In town" : hire.Status.ToString();
            details.Add($"{hire.Person.Name} · {location}{condition}");
            if (view.Personas.FirstOrDefault(p => p.MemberId == hire.Person.Id) is { } person)
                details.Add($"  {PersonaMenu.Relationship(person)}");
            string pay = hire.Pay.DailyWageSilver > 0 ? $"{FromSechser(hire.Pay.DailyWageSilver)} per day"
                : hire.Pay.Shares == 1 ? "1 share" : $"{hire.Pay.Shares} shares";
            details.Add($"  {hire.AgreedTerms} terms · {pay}");
            if (hire.EmployerId is string employer) details.Add($"  Employer · {Program.MemberLabel(view, employer)}");
            if (hire.Volunteer) details.Add("  Volunteer · No upkeep");
            if (hire.PaidThroughTick is int paidThrough) details.Add($"  Paid through tick {paidThrough}");
        }

        details.Add("");
        if (view.Recruitment == RecruitmentPhase.Bargaining)
            details.Add($"Applicants available · {string.Join(", ", view.Applicants.Select(a => a.Person.Name).DefaultIfEmpty("none"))}");
        if (!view.SearchableDepartures.IsEmpty)
            details.Add("Overdue expeditions · Open Party to prepare a search.");
        details.AddRange(Program.SupplySummary(view));
        details.AddRange(MarketMenu.TownDetails(view));
        var latest = view.Library.SelectMany(entry => entry.Reports
            .Select(report => (entry.DepartureTick, Report: report)))
            .OrderBy(x => x.Report.ReturnTick).LastOrDefault();
        if (latest.Report is { } report)
        {
            string outcome = report.JournalDelivery != null
                ? "journal delivered"
                : $"{string.Join(", ", report.Returned.Select(member => Program.MemberLabel(view, member.Id)))} returned";
            details.Add($"Latest report · departure {latest.DepartureTick}, tick {report.ReturnTick} · {outcome}");
        }
        details.AddRange(Program.MemorialSummary(view));

        if (view.ActiveTownVisit is { } visit)
        {
            var visitControls = new List<Control>
            {
                new(Action.FinishTownVisit, "Finish visit · 1 watch", game.Validate(new FinishTownVisit(view.Time.Tick)))
            };
            if (view.Rathaus.CanInquire)
            {
                visitControls.Add(RathausControl(view, new RathausInquiry(), "Inquire about petitions"));
                foreach (var claim in view.Rathaus.Petitions.Where(p => p.CanClaim))
                    visitControls.Add(RathausControl(view, new ClaimRathausReward(claim.Petition.Id),
                        Program.RathausClaimLabel(claim.Petition)));
            }
            if (MarketMenu.ActiveSeller(view) != null)
                visitControls.Insert(0, new(Action.OpenMarket, "Browse equipment"));
            visitControls.AddRange(serviceControls);
            visitControls.Add(new(Action.Quit, "Quit"));
            return new($"Active visit · {visit.Name}", [], details, visitControls);
        }

        var controls = new List<Control>
        {
            view.Recruitment == RecruitmentPhase.Bargaining
                ? new(Action.FinishSearch, "Finish search · 1 watch")
                : RecruitmentControl(view),
            new(Action.Pass, "Pass · 1 watch", game.Validate(new Pass(view.Time.Tick))),
            new(Action.PrepareExpedition, view.Activity == TownActivity.ExpeditionPreparation ? "Resume preparation" : "Prepare expedition",
                view.Activity == TownActivity.ExpeditionPreparation ? null : game.Validate(new StartExpeditionPreparation(view.Time.Tick)))
        };
        if (game.Validate(new GatherRumours(view.Time.Tick)) == null)
            controls.Add(new(Action.GatherRumours, "Gather rumours · 1 watch · Look for new destinations"));
        if (game.Validate(new StartTownVisit(view.Time.Tick, Rathaus.SiteId)) == null)
            controls.Add(new(Action.VisitRathaus, "Visit the Rathaus · 1 watch"));
        if (view.Activity == TownActivity.Town)
        {
            foreach (var seller in view.EquipmentSellers)
            {
                var command = new StartTownVisit(view.Time.Tick, seller.SiteId);
                controls.Add(new(Action.UseService, $"Visit {MarketMenu.SellerName(view, seller.SiteId)} · 1 watch",
                    game.Validate(command), MarketCommand: command));
            }
        }
        controls.AddRange(serviceControls);
        controls.Add(new(Action.Quit, "Quit"));
        RecruitmentOptions(view, controls);
        return new("Town", [], details, controls);
    }

    private int roleIndex;
    private bool improvedSearch;
    private string? Target => roleIndex == 0 ? null : roleIndex == 1 ? GeneratedRecruitment.AnyOccupation :
        GeneratedRecruitment.Targets[roleIndex - 2];

    private void RecruitmentOptions(TavernView view, List<Control> controls)
    {
        if (!view.TargetedRecruitment || view.Recruitment == RecruitmentPhase.Bargaining) return;
        controls.Add(new(Action.CycleRole, "Change recruitment target"));
        if (GeneratedRecruitment.IsOccupation(Target))
            controls.Add(new(Action.ChooseEmployer, employerId == null ? "Choose an employer" :
                $"Employer · {Program.MemberLabel(view, employerId)}"));
        if (!view.OpeningRecruitment || Target != null)
            controls.Add(new(Action.ImproveSearch, improvedSearch ? "Use ordinary search" :
                $"Improve search · {FromSechser(Hiring.ImprovedSearchFee)}"));
    }

    private StartRecruitment SearchCommand(TavernView view) => new(view.Time.Tick, Target)
    {
        EmployerId = GeneratedRecruitment.IsOccupation(Target) ? employerId : null,
        Advertise = improvedSearch
    };

    private Control RecruitmentControl(TavernView view)
    {
        int fee = improvedSearch ? Hiring.ImprovedSearchFee : view.RecruitmentFeeSilver;
        return new(Action.Search, $"Recruit {Target ?? "any class"} · {FromSechser(fee)} · 1 watch", game.Validate(SearchCommand(view)));
    }

    private Control RathausControl(TavernView view, RathausVisitAction action, string label) =>
        new(Action.FinishTownVisit, $"{label} · 1 watch",
            game.Validate(new FinishTownVisit(view.Time.Tick) { RathausAction = action }), RathausAction: action);

    private Screen Recruits(TavernView view)
    {
        bool bargaining = view.Recruitment == RecruitmentPhase.Bargaining;
        var applicants = view.Applicants;
        var choices = applicants.Select(a => new Choice(a.Person.Id,
            a.Person.Name)).ToList();
        var applicant = applicants.FirstOrDefault(a => a.Person.Id == selections.GetValueOrDefault(page))
            ?? applicants.FirstOrDefault();
        var details = new List<string>();
        var controls = new List<Control>();
        string heading = "Recruits";
        if (applicant == null)
            details.Add(view.EmptySearch ? "Nobody answered the call this watch." : bargaining ? "No applicants left in this search." : "Search to invite applicants and open bargaining.");
        else if (applicant.OfferClosed)
            details.Add(Program.Describe(applicant));
        else
        {
            if (bargaining) heading = Program.TreasureShare(applicant.StandardOffer.Pay);
            details.Add(Program.Describe(applicant));
            details.Add(Program.DescribeOffer(OfferTerms.Standard, applicant.StandardOffer, applicant.Person));
            details.Add(Program.DescribeOffer(OfferTerms.Improved, applicant.ImprovedOffer, applicant.Person));
            details.Add("Improved is more likely to be accepted.");
            if (view.RecruitmentEmployerId is string bound)
                details.Add($"Employer · {Program.MemberLabel(view, bound)}");
            else if (Retainers.IsMercenary(applicant.Person))
            {
                string label = employerId == null ? "Choose an employer" : $"Employer · {Program.MemberLabel(view, employerId)}";
                details.Add(label);
                controls.Add(new(Action.ChooseEmployer, "Choose employer"));
            }
            controls.Add(new(Action.OfferStandard, OfferControl(OfferTerms.Standard, applicant.StandardOffer),
                game.Validate(RecruitmentOffer(view, applicant, OfferTerms.Standard))));
            controls.Add(new(Action.OfferImproved, OfferControl(OfferTerms.Improved, applicant.ImprovedOffer),
                game.Validate(RecruitmentOffer(view, applicant, OfferTerms.Improved))));
        }

        controls.Add(bargaining
            ? new(Action.FinishSearch, "Finish search · 1 watch", game.Validate(new FinishRecruitment(view.Time.Tick)))
            : RecruitmentControl(view));
        RecruitmentOptions(view, controls);
        return new(heading, choices, details, controls);
    }

    private Offer RecruitmentOffer(TavernView view, ApplicantView applicant, OfferTerms terms) =>
        new(view.Time.Tick, applicant.Person.Id, terms)
        {
            EmployerId = view.RecruitmentEmployerId ?? (Retainers.IsMercenary(applicant.Person) ? employerId : null)
        };

    private static Screen Employers(TavernView view)
    {
        var choices = Program.Employers(view).Select(hire => new Choice(hire.Person.Id, $"{hire.Person.Name} · {hire.Person.Class}")).ToList();
        return new("Choose an employer", choices, choices.Count == 0 ? ["No adventurer is in town to employ this applicant."] : [],
            choices.Count == 0 ? [] : [new(Action.SelectEmployer, "Use employer")]);
    }

    private static string OfferControl(OfferTerms terms, HiringQuote quote) => quote.PrepaidWeekSechser is int cost
        ? $"{terms} · {FromSechser(cost)}" : $"Offer {terms}";

    private Screen Market(TavernView view)
    {
        var seller = MarketMenu.ActiveSeller(view)!;
        string name = MarketMenu.SellerName(view, seller.SiteId);
        if (page == Page.MarketOrder)
        {
            var quote = seller.Offers.First(item => item.Equipment.Id == selections[Page.Market]);
            var wearers = MarketMenu.RequiresWearer(quote.Equipment)
                ? MarketMenu.Wearers(view).Select(hire => new Choice(hire.Person.Id, hire.Person.Name)).ToList() : [];
            var wearer = wearers.FirstOrDefault(choice => choice.Id == selections.GetValueOrDefault(Page.MarketOrder))
                ?? wearers.FirstOrDefault();
            var command = MarketMenu.Buy(view, quote, marketQuantity, wearer?.Id);
            var details = new List<string>
            {
                MarketMenu.Quote(quote),
                $"Quantity {marketQuantity} · total {FromKreuzer((long)quote.Equipment.CityPriceKreuzer * marketQuantity)}",
            };
            if (MarketMenu.RequiresWearer(quote.Equipment)) details.Add("Choose the wearer for this fitted commission.");
            return new("Review equipment order", wearers, details,
                [new(Action.FinishTownVisit, "Confirm purchase · 1 watch", game.Validate(command), MarketCommand: command),
                 new(Action.AdjustOrder, "Increase quantity", marketQuantity >= quote.AffordableQuantity
                     ? "Another unit exceeds the spending limit." : null, QuantityStep: 1),
                 new(Action.AdjustOrder, "Decrease quantity", marketQuantity == 1
                     ? "The minimum order is one." : null, QuantityStep: -1),
                 new(Action.MarketOrderBack, "Back to equipment")]);
        }

        var offers = seller.Offers.Where(quote => quote.Equipment.Name.Contains(marketFilter, StringComparison.OrdinalIgnoreCase) ||
            quote.Equipment.Id.Contains(marketFilter, StringComparison.OrdinalIgnoreCase)).ToList();
        var choices = offers.Select(quote => new Choice(quote.Equipment.Id, MarketMenu.Quote(quote))).ToList();
        var selected = offers.FirstOrDefault(quote => quote.Equipment.Id == selections.GetValueOrDefault(Page.Market))
            ?? offers.FirstOrDefault();
        var marketDetails = new List<string> { $"Type to filter by item name or ID · {marketFilter}" };
        if (selected == null) marketDetails.Add("No equipment matches this filter.");
        else marketDetails.Add(MarketMenu.Quote(selected));
        marketDetails.AddRange(MarketMenu.TownDetails(view));
        var controls = new List<Control>();
        if (choices.Count > 0) controls.Add(new(Action.ReviewPurchase, "Review purchase"));
        foreach (var receipt in MarketMenu.Ready(view, seller))
            controls.Add(new(Action.FinishTownVisit, $"{MarketMenu.CollectionLabel(view, receipt)} · 1 watch",
                MarketCommand: MarketMenu.Collect(view, receipt.PurchaseTick)));
        controls.Add(new(Action.FinishTownVisit, "Finish visit · 1 watch", game.Validate(new FinishTownVisit(view.Time.Tick))));
        controls.Add(new(Action.Quit, "Quit"));
        return new(name, choices, marketDetails, controls);
    }

    private Screen Party(TavernView view)
    {
        if (view.Activity != TownActivity.ExpeditionPreparation)
            return new("Expedition preparation", [], [], [new(Action.PrepareExpedition, "Prepare expedition",
                game.Validate(new StartExpeditionPreparation(view.Time.Tick)))]);

        var search = page == Page.Review ? reviewedDeparture as SearchExpedition :
            view.PreparingSearchFor is int target ? new SearchExpedition(view.Time.Tick, target, draft) : null;
        var destination = search == null ? Program.Destination(view, destinationId) : Program.SearchDestination(view, search.DepartureTick);
        var departureBriefing = search != null ? null : page == Page.Review ? (reviewedDeparture as Dispatch)?.Briefing : briefing?.Value;
        var preview = game.PreviewParty(draft, destination.Id, departureBriefing);
        var available = view.Roster.Where(h => h.Status == Whereabouts.InTown && h.Condition is { Mobile: true })
            .OrderBy(h => h.Person.Role).ToList();
        var details = new List<string>();
        var choices = new List<Choice>();
        var controls = new List<Control>();

        details.Add(search == null ? $"Destination · {destination.Name} · {BriefingMenu.OrderLabel(destination, briefing?.Order ?? destination.DefaultOrder, departureBriefing)}"
            : $"Search {destination.Name} · {Program.SearchTargetLabel(view, search.DepartureTick)}");
        details.Add(Program.PreparationTerms(view));
        if (preview.Party is { } prepared) details.Add(Program.LightSummary(prepared, destination));
        if (destination.Megadungeon != null) details.Add(BeneathMenu.Entrance(destination));
        details.AddRange(BriefingMenu.Summary(destination.Briefings, departureBriefing));
        details.AddRange(CastleMenu.Forecast(destination, view.Time.Tick, departureBriefing));
        if (search == null) details.AddRange(BeneathMenu.Preview(destination, preview));
        if (preview.Party is { } party)
        {
            details.Add($"Party pace · {party.FeetPerTurn} feet per turn");
            if (!CastleMenu.Applies(destination))
                details.Add(BeneathMenu.Estimate(destination, view.Time.Tick, preview.ExpectedReturnTick));
            details.AddRange(Program.PreparationCosts(view, preview));
        }
        if (page != Page.Review && preview.Error is { } error)
            details.Add(error);

        if (page == Page.Review)
        {
            string? unavailable = game.Validate(reviewedDeparture!);
            if (unavailable != null) details.Insert(0, unavailable);
            AddFormation(details, view, preview.Party, includeEquipment: true);
            controls.Add(new(Action.Back, "Back to draft"));
            string confirmation = search == null ? "Confirm dispatch" : "Confirm search";
            controls.Add(new(Action.ConfirmDeparture, unavailable == null ? $"{confirmation} · 1 watch" : confirmation, unavailable));
            return new(search == null ? "Review dispatch" : "Review search", choices, details, controls);
        }

        if (page == Page.Supplies)
        {
            var supplies = Program.DraftSupplies(view).ToArray();
            choices.AddRange(supplies.Select(supply => new Choice(supply.Item.Id,
                $"[{(supply.Selected(draft) ? "x" : " ")}] {supply.DraftLabel(draft)}")));
            var row = supplies.FirstOrDefault(s => s.Item.Id == selections.GetValueOrDefault(page)) ?? supplies.FirstOrDefault();
            if (row?.Market is { } market)
            {
                details.Insert(0, $"{market.Item.Name} · {FromKreuzer(market.PriceKreuzer)} each · {Program.QuantityAvailability(view, market)}");
                details.Insert(1, "+ / - sets total to pack, using stock first.");
            }
            else if (row?.Owned is int owned)
                details.Insert(0, $"{row.Item.Name} · + / - to pack up to {owned} in stock.");
            AddFormation(details, view, preview.Party, includeEquipment: true);
            if (choices.Count > 0) controls.Add(new(Action.ToggleSupply, "Toggle supply"));
            controls.Add(new(Action.Back, "Back to party"));
            return new("Choose supplies", choices, details, controls);
        }

        var positions = preview.Party?.Formation
            .Select((carrier, index) => (carrier.Member.Id, Index: index + 1))
            .ToDictionary(place => place.Id, place => place.Index) ?? [];
        foreach (var hire in available.OrderBy(h => positions.GetValueOrDefault(h.Person.Id, int.MaxValue)))
        {
            string id = hire.Person.Id;
            string marker = positions.TryGetValue(id, out int place)
                ? $"{place}." : draft.MemberIds.Contains(id) ? "[x]" : "[ ]";
            choices.Add(new(id, $"{marker} {hire.Person.Name}"));
        }

        var selected = available.FirstOrDefault(h => h.Person.Id == selections.GetValueOrDefault(page))
            ?? available.FirstOrDefault(h => h.Person.Id == choices.FirstOrDefault()?.Id);
        if (selected is { } member)
        {
            string id = member.Person.Id;
            details.Add($"{member.Person.Name} · {member.Person.Role}");
            details.Add($"Equipment · {Program.Items(member.Person.Equipped)}");
            if (preview.Party?.Formation.FirstOrDefault(c => c.Member.Id == id) is { } carrier)
                details.Add($"Carries {Program.PackedItems(carrier.PackedOnly)} · load {carrier.LoadPoints}");
            bool included = draft.MemberIds.Contains(id);
            controls.Add(new(Action.ToggleMember, included ? "Remove member" : "Add member"));
            if (included)
                controls.Add(new(Action.MoveLater, "Move member later", LaterMember(view, id) == null
                    ? "The member is last in their formation role." : null));
        }
        else
            details.Add("No mobile hire is available in town.");

        AddFormation(details, view, preview.Party, includeEquipment: false);
        controls.Add(new(Action.ChooseSupplies, "Choose supplies"));
        if (search == null && view.Destinations.Length > 1) controls.Add(new(Action.ChooseDestination, "Choose destination"));
        if (!view.SearchableDepartures.IsEmpty)
            controls.Add(new(Action.ChooseSearchTarget, "Search for overdue expedition"));
        controls.Add(new(Action.FinishPreparation, Program.CancelPreparation,
            game.Validate(new FinishExpeditionPreparation(view.Time.Tick))));
        if (search != null)
            controls.Add(new(Action.ReviewSearch, "Review search", game.Validate(search), search.DepartureTick));
        else controls.Add(new(Action.ReviewDispatch, Program.SendLabel(destination)));
        if (search == null && !destination.Briefings.Goals.IsEmpty) controls.Add(new(Action.ChooseBriefing, BriefingMenu.ActionLabel(destination)));
        return new("Party formation", choices, details, controls);
    }

    private Screen Briefing(TavernView view)
    {
        var destination = Program.Destination(view, destinationId);
        var fields = BriefingMenu.Fields(destination, briefing);
        var details = BriefingMenu.Summary(destination.Briefings, briefing?.Value).ToList();
        details.AddRange(CastleMenu.Forecast(destination, view.Time.Tick, briefing?.Value));
        details.AddRange(CastleMenu.Opportunities(destination));
        if (destination.Megadungeon is { } map)
        {
            if (briefing?.Value == null)
                details.Add($"Order · {Program.OrderName(briefing?.Order ?? destination.DefaultOrder)}");
            details.Add(BeneathMenu.Entrance(destination));
            details.AddRange(BeneathMenu.Guidance(destination));
            details.Add(BeneathMenu.Targets(destination));
            details.AddRange(BeneathMenu.Routes(map, view.Time.Tick));
        }
        else if (briefing == null) details.Add("Using destination orders until you set a briefing.");
        if (page == Page.BriefingChoices)
        {
            var field = fields[int.Parse(selections[Page.Briefing])];
            int choiceIndex = int.TryParse(selections.GetValueOrDefault(page), out int selected) ? selected : 0;
            details.Insert(0, field.Choices[choiceIndex].Label);
            return new(field.Label, field.Choices.Select((choice, i) => new Choice(i.ToString(), choice.Label)).ToList(),
                details, [new(Action.Back, "Back to briefing")]);
        }
        return new($"Briefing · {destination.Name}", fields.Select((field, i) => new Choice(i.ToString(), field.Label)).ToList(),
            details, [new(Action.Back, "Back to draft")]);
    }

    private Screen Destinations(TavernView view)
    {
        var selected = Program.Destination(view, selections.GetValueOrDefault(page) ?? destinationId);
        var choices = view.Destinations.Select(destination => new Choice(destination.Id, destination.Name)).ToList();
        var details = new List<string>();
        if (selected.Megadungeon is { } map)
        {
            details.Add($"Beneath Sterzing · {BeneathMenu.Entrance(selected)}");
            details.Add(BeneathMenu.Estimate(selected, view.Time.Tick, selected.ExpectedReturnTick));
            details.AddRange(BeneathMenu.Guidance(selected));
            details.Add(BeneathMenu.Targets(selected));
            details.AddRange(BeneathMenu.Routes(map, view.Time.Tick));
        }
        else
        {
            var current = selected.Id == Program.Destination(view, destinationId).Id ? briefing : null;
            details.Add($"Order · {BriefingMenu.OrderLabel(selected, current?.Order ?? selected.DefaultOrder, current?.Value)}");
            details.AddRange(CastleMenu.Forecast(selected, view.Time.Tick, current?.Value));
            if (!CastleMenu.Applies(selected)) details.Add($"Known tags · {string.Join(", ", selected.KnownTags.DefaultIfEmpty("none"))}");
        }
        details.AddRange(Program.DungeonKnowledgeLines(view, selected));
        return new("Choose destination", choices, details,
            [new(Action.SelectDestination, "Use destination"), new(Action.Back, "Back to draft")]);
    }

    private Screen SearchTargets(TavernView view)
    {
        var controls = view.SearchableDepartures.Select(tick => new Control(Action.ReviewSearch,
            Program.SearchTargetLabel(view, tick), game.Validate(new SetSearchTarget(view.Time.Tick, tick)), tick)).ToList();
        if (view.PreparingSearchFor != null)
            controls.Add(new(Action.ClearSearchTarget, "Return to ordinary expedition"));
        controls.Add(new(Action.Back, "Back to draft"));
        return new("Choose search target", [], [], controls);
    }

    private static void AddFormation(List<string> details, TavernView view, PreparedParty? party, bool includeEquipment)
    {
        if (party == null) return;
        if (!party.PackedSupplies.IsEmpty)
            details.Add($"Packed · {Program.PackedSummary(view, party.PackedSupplies)}");
        details.Add("Formation · supplies by carrier");
        for (int i = 0; i < party.Formation.Length; i++)
        {
            var carrier = party.Formation[i];
            details.Add($"{i + 1}. {carrier.Member.Name} · load {carrier.LoadPoints} · carries {Program.PackedItems(carrier.Supplies)}");
            if (includeEquipment) details.Add($"   Equipment · {Program.Items(carrier.EquippedKit)}");
        }
    }

    private static Screen Journal(TavernView view)
    {
        using var output = new StringWriter();
        Program.ShowJournal(output, view);
        return new("Expedition journal", [], output.ToString().TrimEnd().Split(Environment.NewLine).ToList(), []);
    }

    private string? LaterMember(TavernView view, string id)
    {
        int position = draft.MemberIds.IndexOf(id);
        if (position < 0) return null;
        var role = view.Roster.First(h => h.Person.Id == id).Person.Role;
        return draft.MemberIds.Skip(position + 1)
            .FirstOrDefault(candidate => view.Roster.Any(h => h.Person.Id == candidate && h.Person.Role == role));
    }

    private async Task HandleKey(ConsoleKeyInfo key, Screen screen, TavernView view, int listIndex, int detailPageRows)
    {
        if (key.Key is not (ConsoleKey.PageUp or ConsoleKey.PageDown))
            status = "";
        switch (key.Key)
        {
            case ConsoleKey.Escape:
                if (page == Page.MarketOrder) Open(Page.Market, Focus.List);
                else if (page == Page.History) Open(Page.Talk, Focus.List);
                else if (page == Page.Employers) Open(Page.Recruits, Focus.Actions);
                else if (CurrentTab == Page.Party && page != Page.Party) BackToDraft();
                else if (page != Page.Town) Open(Page.Town, Focus.Actions);
                else focus = Focus.Tabs;
                break;
            case ConsoleKey.Tab:
                ChangeFocus(screen, key.Modifiers.HasFlag(ConsoleModifiers.Shift) ? -1 : 1);
                break;
            case ConsoleKey.LeftArrow or ConsoleKey.RightArrow when focus == Focus.Tabs:
                var tabs = Tabs(view);
                int tab = Array.IndexOf(tabs, CurrentTab);
                Open(tabs[Step(tab, key.Key == ConsoleKey.RightArrow ? 1 : -1, tabs.Length)], Focus.Tabs);
                break;
            case ConsoleKey.UpArrow or ConsoleKey.DownArrow:
                int step = key.Key == ConsoleKey.DownArrow ? 1 : -1;
                if (focus == Focus.List)
                {
                    selections[page] = screen.Choices[Step(listIndex, step, screen.Choices.Count)].Id;
                    actionIndex = detailOffset = 0;
                }
                else if (focus == Focus.Actions)
                {
                    actionIndex = Step(actionIndex, step, screen.Controls.Count);
                    detailOffset = 0;
                }
                else if (screen.Choices.Count == 0)
                    detailOffset = Math.Max(0, detailOffset + step);
                break;
            case ConsoleKey.PageUp:
                detailOffset = Math.Max(0, detailOffset - detailPageRows);
                break;
            case ConsoleKey.PageDown:
                detailOffset += detailPageRows;
                break;
            case ConsoleKey.D when page == Page.Party && key.Modifiers is 0 or ConsoleModifiers.Shift:
                if (view.Activity == TownActivity.ExpeditionPreparation) OpenDispatchReview(view);
                else await OpenPreparation(view);
                break;
            case var _ when page == Page.Supplies && focus == Focus.List && key.KeyChar is '+' or '=' or '-':
                AdjustQuantity(view, key.KeyChar == '-' ? -1 : 1);
                break;
            case var _ when page == Page.Market && focus != Focus.Tabs && key.Key == ConsoleKey.Backspace:
                if (marketFilter.Length > 0) FilterMarket(marketFilter[..^1]);
                break;
            case var _ when page == Page.Market && focus != Focus.Tabs &&
                (char.IsLetterOrDigit(key.KeyChar) || key.KeyChar is ' ' or '-' or '\''):
                FilterMarket(marketFilter + key.KeyChar);
                break;
            case ConsoleKey.Enter:
                if (focus == Focus.Actions)
                    await Activate(screen.Controls[actionIndex], view);
                else if (focus == Focus.List && page == Page.Party)
                    draft = draft with { MemberIds = Program.Toggle(draft.MemberIds, selections[page]) };
                else if (focus == Focus.List && page == Page.Supplies)
                    ToggleSupply(view);
                else if (focus == Focus.List && page == Page.Destinations)
                    SelectDestination(view);
                else if (focus == Focus.List && page == Page.Market)
                    ReviewPurchase();
                else if (focus == Focus.List && page == Page.Employers)
                    SelectEmployer();
                else if (focus == Focus.List && page == Page.Briefing)
                {
                    selections.Remove(Page.BriefingChoices);
                    Open(Page.BriefingChoices, Focus.List);
                }
                else if (focus == Focus.List && page == Page.BriefingChoices)
                {
                    var fields = BriefingMenu.Fields(Program.Destination(view, destinationId), briefing);
                    briefing = fields[int.Parse(selections[Page.Briefing])].Choices[listIndex];
                    Open(Page.Briefing, Focus.List);
                }
                else
                    ChangeFocus(screen, 1);
                break;
        }
    }

    private static int Step(int index, int delta, int count) => (index + delta + count) % count;

    private void ChangeFocus(Screen screen, int step)
    {
        do { focus = (Focus)Step((int)focus, step, 3); }
        while ((focus == Focus.List && screen.Choices.Count == 0) ||
               (focus == Focus.Actions && screen.Controls.Count == 0));
    }

    private Page CurrentTab => page switch
    {
        Page.Supplies or Page.Destinations or Page.SearchTargets or Page.Review or Page.Briefing or Page.BriefingChoices => Page.Party,
        Page.Employers => Page.Recruits,
        Page.History => Page.Talk,
        Page.Market or Page.MarketOrder => Page.Town,
        _ => page
    };

    private void FilterMarket(string filter)
    {
        marketFilter = filter;
        Open(Page.Market, Focus.List);
    }

    private void ReviewPurchase()
    {
        marketQuantity = 1;
        selections.Remove(Page.MarketOrder);
        Open(Page.MarketOrder, Focus.Actions);
    }

    private void SelectEmployer()
    {
        employerId = selections[Page.Employers];
        Open(Page.Recruits, Focus.Actions);
    }

    private void BackToDraft()
    {
        if (page == Page.BriefingChoices) Open(Page.Briefing, Focus.List);
        else Open(Page.Party, Focus.Actions);
    }

    private void Open(Page next, Focus nextFocus)
    {
        page = next;
        focus = nextFocus;
        actionIndex = detailOffset = 0;
    }

    private void OpenReview(TownCommand departure)
    {
        reviewedDeparture = departure;
        Open(Page.Review, Focus.Actions);
    }

    private void OpenDispatchReview(TavernView view)
    {
        if (view.PreparingSearchFor is int target)
        {
            OpenReview(new SearchExpedition(view.Time.Tick, target, draft));
            return;
        }
        var destination = Program.Destination(view, destinationId);
        OpenReview(new Dispatch(view.Time.Tick, draft, destination.Id, briefing?.Order ?? destination.DefaultOrder) { Briefing = briefing?.Value });
    }

    private async Task OpenPreparation(TavernView view)
    {
        if (view.Activity == TownActivity.ExpeditionPreparation || await Commit(new StartExpeditionPreparation(view.Time.Tick)))
            Open(Page.Party, Focus.List);
    }

    private void SelectDestination(TavernView view)
    {
        if (selections[Page.Destinations] != Program.Destination(view, destinationId).Id) briefing = null;
        destinationId = selections[Page.Destinations];
        Open(Page.Party, Focus.Actions);
    }

    private void ToggleSupply(TavernView view)
    {
        var supply = Program.DraftSupplies(view).First(s => s.Item.Id == selections[Page.Supplies]);
        draft = Program.ToggleDraftSupply(draft, supply);
    }

    private void AdjustQuantity(TavernView view, int step)
    {
        var supply = Program.DraftSupplies(view).First(s => s.Item.Id == selections[Page.Supplies]);
        if (!supply.CanSetQuantity) return;
        int quantity = supply.Quantity(draft);
        if (quantity == 0) quantity = draft.SupplyIds.Count(id => PlaytestEconomy.SupplyKind(id) == supply.Item.SupplyId);
        int updated = (int)Math.Clamp((long)quantity + step, 0, supply.Limit);
        if (quantity != updated) draft = Program.SetSupplyQuantity(draft, supply.Item.SupplyId, updated);
    }

    private async Task Activate(Control control, TavernView view)
    {
        if (control.Unavailable is { } reason)
        {
            status = reason;
            return;
        }

        int tick = view.Time.Tick;
        switch (control.Action)
        {
            case Action.Renew or Action.Release:
                if (await Commit(new ResolveContract(tick, view.ContractsDue[0].MemberId, control.Action == Action.Renew)))
                    Open(Page.Town, Focus.Actions);
                break;
            case Action.CycleRole:
                roleIndex = (roleIndex + 1) % (GeneratedRecruitment.Targets.Length + 2);
                improvedSearch = false;
                break;
            case Action.ImproveSearch:
                improvedSearch = !improvedSearch;
                break;
            case Action.Search:
                if (await Commit(SearchCommand(view)))
                {
                    roleIndex = 0;
                    improvedSearch = false;
                    employerId = null;
                    Open(Page.Recruits, Focus.List);
                }
                break;
            case Action.ChooseEmployer:
                Open(Page.Employers, Focus.List);
                break;
            case Action.SelectEmployer:
                SelectEmployer();
                break;
            case Action.FinishSearch:
                if (await Commit(new FinishRecruitment(tick))) Open(Page.Town, Focus.Actions);
                break;
            case Action.OfferStandard or Action.OfferImproved:
                var applicants = view.Applicants;
                var applicant = applicants.First(choice => choice.Person.Id == selections[Page.Recruits]);
                await Commit(RecruitmentOffer(view, applicant,
                    control.Action == Action.OfferStandard ? OfferTerms.Standard : OfferTerms.Improved));
                break;
            case Action.Pass:
                await Commit(new Pass(tick));
                break;
            case Action.History:
                Open(Page.History, Focus.List);
                break;
            case Action.Talk or Action.SpendWatch:
                var resident = view.Personas.First(p => p.MemberId == selections[Page.Talk]);
                bool spend = control.Action == Action.SpendWatch;
                var preview = spend ? resident.Watch : resident.Talk;
                if (preview == null) break;
                if (preview.Choices.IsEmpty) await Commit(preview.Command());
                else if (await ChooseReply(preview, spend) is { } reply)
                    await Commit(preview.Command(reply), preview);
                else status = "Cancelled. No watch passed.";
                if (page == Page.Talk) Open(Page.Talk, Focus.List);
                break;
            case Action.UseService:
                if (await Commit(control.MarketCommand!)) Open(Page.Town, Focus.Actions);
                break;
            case Action.VisitRathaus:
                if (await Commit(new StartTownVisit(tick, Rathaus.SiteId))) Open(Page.Town, Focus.Actions);
                break;
            case Action.FinishTownVisit:
                if (await Commit(control.MarketCommand ?? new FinishTownVisit(tick) { RathausAction = control.RathausAction }))
                    Open(Page.Town, Focus.Actions);
                break;
            case Action.OpenMarket:
                if (control.MarketCommand == null || await Commit(control.MarketCommand))
                    FilterMarket("");
                break;
            case Action.ReviewPurchase:
                ReviewPurchase();
                break;
            case Action.AdjustOrder:
                marketQuantity += control.QuantityStep;
                break;
            case Action.MarketOrderBack:
                Open(Page.Market, Focus.List);
                break;
            case Action.GatherRumours:
                await Commit(new GatherRumours(tick));
                break;
            case Action.Quit:
                quit = true;
                break;
            case Action.ToggleMember:
                draft = draft with { MemberIds = Program.Toggle(draft.MemberIds, selections[page]) };
                break;
            case Action.MoveLater:
                string id = selections[page];
                string next = LaterMember(view, id)!;
                int position = draft.MemberIds.IndexOf(id);
                draft = draft with { MemberIds = draft.MemberIds.SetItem(position, next).SetItem(draft.MemberIds.IndexOf(next), id) };
                break;
            case Action.ToggleSupply:
                ToggleSupply(view);
                break;
            case Action.ChooseSupplies:
                Open(Page.Supplies, Focus.List);
                break;
            case Action.PrepareExpedition:
                await OpenPreparation(view);
                break;
            case Action.ChooseDestination:
                selections[Page.Destinations] = Program.Destination(view, destinationId).Id;
                Open(Page.Destinations, Focus.List);
                break;
            case Action.SelectDestination:
                SelectDestination(view);
                break;
            case Action.ChooseBriefing:
                selections.Remove(Page.Briefing);
                Open(Page.Briefing, Focus.List);
                break;
            case Action.ChooseSearchTarget:
                Open(Page.SearchTargets, Focus.Actions);
                break;
            case Action.ClearSearchTarget:
                if (await Commit(new SetSearchTarget(tick, null))) BackToDraft();
                break;
            case Action.ReviewSearch when control.DepartureTick is int target:
                if (target != view.PreparingSearchFor && !await Commit(new SetSearchTarget(tick, target))) break;
                OpenReview(new SearchExpedition(tick, target, draft));
                break;
            case Action.ReviewDispatch:
                OpenDispatchReview(view);
                break;
            case Action.Back:
                BackToDraft();
                break;
            case Action.ConfirmDeparture or Action.FinishPreparation:
                var command = control.Action == Action.ConfirmDeparture ? reviewedDeparture! : new FinishExpeditionPreparation(tick);
                if (await Commit(command))
                {
                    draft = Program.NewDraft(view);
                    destinationId = null;
                    briefing = null;
                    reviewedDeparture = null;
                    Open(Page.Town, Focus.Actions);
                }
                break;
        }
    }

    private async Task<bool> Commit(TownCommand command, PersonaPreview? opening = null)
    {
        detailOffset = 0;
        try
        {
            var result = await game.CommitAsync(command);
            if (!result.Committed && result.Confirmation is { } warning)
            {
                if (!await Prompt(warning, acknowledgment: false))
                {
                    status = "Cancelled.";
                    return false;
                }
                result = await game.CommitAsync(command with { Confirmed = true });
            }
            status = result.Outcome switch
            {
                TownOutcome.SearchStarted => result.View.EmptySearch ? "No applicants. Finish the search to spend the watch." :
                    "Applicants are ready. Finish the search to spend the watch.",
                TownOutcome.SearchFinished => "Search finished. One watch passed.",
                TownOutcome.Hired when command is Offer hire => $"{MemberName(result.View, hire.ApplicantId)} hired on {hire.Terms} terms.",
                TownOutcome.Hired when command is AnswerIntroduction guest => $"{MemberName(result.View, guest.Id)} joined the company.",
                TownOutcome.IntroductionDeclined => "Invitation declined.",
                TownOutcome.Refused when command is Offer offer => $"{MemberName(result.View, offer.ApplicantId)} refused {offer.Terms} terms.",
                TownOutcome.InnWorked => $"Inn work · {FromSechser(TownServices.WorkSilver)} at dawn.",
                TownOutcome.Passed => "One watch passed.",
                TownOutcome.Talked => "Free conversation. No watch passed.",
                TownOutcome.SpentWatchTogether => "Spent one watch together.",
                TownOutcome.VisitStarted => $"{result.View.ActiveTownVisit!.Name} visit opened. The watch has not advanced.",
                TownOutcome.VisitFinished when result.RathausVisit is { } rathaus => Program.RathausOutcome(rathaus),
                TownOutcome.VisitFinished when result.MarketReceipt is { } receipt => MarketMenu.Receipt(result.View, receipt),
                TownOutcome.VisitFinished => "Town visit finished. One watch passed.",
                TownOutcome.RumoursGathered => Program.RumourNotice(result.View),
                TownOutcome.PreparationStarted => "Expedition preparation opened. The watch has not advanced.",
                TownOutcome.PreparationFinished => Program.PreparationCancelled,
                TownOutcome.Dispatched => Program.DepartureNotice(command, result.View),
                TownOutcome.ContractRenewed => "Contract renewed.",
                TownOutcome.ContractEnded => "Hire released.",
                _ => result.Error ?? ""
            };
            if (!result.Arrivals.IsEmpty)
                status += " An expedition account arrived. Open Journal.";
            foreach (var scene in PersonaMenu.Delivered(result, opening))
                await Prompt(string.Join('\n', PersonaMenu.Lines(scene)), acknowledgment: true, heading: "Conversation");
            if (result.View.Visitor != null || result.View.GameOverReason != null || !result.View.ContractsDue.IsEmpty)
                Open(Page.Town, Focus.Actions);
            return result.Committed;
        }
        catch (Exception ex) when (Program.IsFileError(ex))
        {
            status = "Could not write the town save. Check the path and permissions.";
            return false;
        }
    }

    private static string MemberName(TavernView view, string id) =>
        view.HireName(id) ??
        view.Applicants.FirstOrDefault(a => a.Person.Id == id)?.Person.Name ?? id;

    private static bool ControlsFit((int Width, int Height) size) =>
        size.Width >= MinimumWidth && size.Height >= MinimumHeight;

    private int Draw(TavernView view, Screen screen, (int Width, int Height) size, int listIndex)
    {
        var frame = new TerminalFrame(size.Width, size.Height);
        if (!ControlsFit(size))
        {
            frame.Add($"Resize to {MinimumWidth} × {MinimumHeight} or larger.");
            frame.Paint();
            return 0;
        }

        // Keep room for the selected price and scrollable details even at 25 × 10.
        bool shortScreen = size.Height < 13;
        if (!shortScreen)
            frame.Add("THE THREE FLAMES · STERZING", TerminalFrame.Emphasis);
        string time = $"Day {view.Time.DayIndex + 1} · {view.Time.Watch} · tick {view.Time.Tick}";
        if (time.Length > frame.Width)
            time = $"D{view.Time.DayIndex + 1} {view.Time.Watch} · tick {view.Time.Tick}";
        string funds = Program.Funds(view);
        if (funds.Length > frame.Width) funds = Program.Funds(view, compact: true);
        if (time.Length + funds.Length + 4 <= frame.Width)
            frame.Add(time.PadRight(frame.Width - funds.Length) + funds);
        else
        {
            frame.Add(time);
            if (funds.Length <= frame.Width) frame.Add(funds);
            else
            {
                frame.Add($"Treasury {FromKreuzer(view.TreasuryKreuzer, compact: true)}");
                if (view.SpendableKreuzer > view.TreasuryKreuzer)
                    frame.Add($"Spendable {FromKreuzer(view.SpendableKreuzer, compact: true)}");
            }
        }
        string navigation = string.Join(" ", Tabs(view).Select(tab => tab == CurrentTab ? $"[{tab}]" : tab.ToString()));
        if (navigation.Length > frame.Width && shortScreen) navigation = $"[{CurrentTab}]";
        foreach (string line in TerminalFrame.Wrap([navigation], frame.Width))
            frame.Add(line, focus == Focus.Tabs ? TerminalFrame.Selected : TerminalFrame.Emphasis);
        var selected = focus == Focus.Actions ? screen.Controls[actionIndex] : null;
        if (selected != null && selected.Label.Length + 2 > frame.Width)
            screen.Details.Insert(0, selected.Label);
        // Keep the result readable even when the next action is unavailable or the receipt wraps.
        if (status.Length > 0 || selected?.Unavailable != null)
        {
            int visible = size.Height >= 16 ? 2 : size.Height >= 12 ? 1 : 0;
            var feedback = new[] { status, selected?.Unavailable ?? "" }.Where(s => s.Length > 0).Distinct();
            var lines = TerminalFrame.Wrap(feedback, frame.Width).ToList();
            foreach (string line in lines.Take(visible)) frame.Add(line, TerminalFrame.Emphasis);
            screen.Details.InsertRange(0, lines.Skip(visible));
        }

        int actionRows = screen.Controls.Count == 0 ? 0
            : Math.Min(screen.Controls.Count, Math.Max(1, (size.Height - frame.Count - 4) / 3));
        int bodyEnd = size.Height - actionRows - (shortScreen ? 1 : 2);
        int bodyRows = bodyEnd - frame.Count - 1;
        string heading = screen.Heading;
        if (page == Page.Party)
        {
            string shortcut = view.Activity == TownActivity.ExpeditionPreparation
                ? $"[D] {Program.SendLabel(Program.Destination(view, destinationId))}" : "[D] Prepare expedition";
            if (heading.Length + 2 + shortcut.Length <= frame.Width) heading += $"  {shortcut}";
            else heading = shortcut;
        }
        frame.Add(heading, TerminalFrame.Emphasis);
        var list = screen.Choices.Select((choice, i) =>
            $"{(i == listIndex ? "› " : "  ")}{choice.Label}").ToList();

        int detailPageRows;
        (detailOffset, detailPageRows) = frame.AddBody(list, listIndex, focus == Focus.List, screen.Details, detailOffset, bodyRows);
        while (frame.Count < bodyEnd) frame.Add("");
        if (!shortScreen) frame.Add(new string('─', frame.Width), TerminalFrame.Dim);
        if (screen.Controls.Count > 0)
        {
            var actions = screen.Controls.Select((action, i) =>
                $"{(i == actionIndex ? "› " : "  ")}{action.Label}{(action.Unavailable != null ? " (unavailable)" : "")}").ToList();
            int skip = TerminalFrame.VisibleStart(actionIndex, actions.Count, actionRows);
            for (int i = skip; i < skip + actionRows; i++)
                frame.Add(actions[i], focus == Focus.Actions && i == actionIndex ? TerminalFrame.Selected : "");
        }

        string help = focus switch
        {
            Focus.Tabs => "←/→ Tabs  Tab Next",
            Focus.List => "↑/↓ Select  Enter  Tab",
            _ => "↑/↓ Action  Enter  Tab"
        };
        if (page == Page.Supplies && screen.Choices.Count > 0)
            help = frame.Width >= 64 ? $"{help}   + / - Quantity   PgUp/PgDn Scroll   Esc Back" : "+/- Quantity  Esc Back";
        else if (page == Page.Party && view.Activity == TownActivity.ExpeditionPreparation && frame.Width >= 68)
            help += "    PgUp/PgDn Scroll    Esc Town (keep draft)";
        else
            help += frame.Width >= 46 ? "    PgUp/PgDn Scroll    Esc Back" : "  Esc";
        frame.Add(help, TerminalFrame.Dim);
        frame.Paint();
        return detailPageRows;
    }
}
