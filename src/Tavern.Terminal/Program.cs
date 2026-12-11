using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Tavern.Application;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;
using Tavern.Core.Town;

namespace Tavern.Terminal;

internal static class Program
{
    internal const string SendToQuarry = "Send to quarry";

    private static async Task<int> Main(string[] args)
    {
        bool numbered = false, playtest = false;
        string? loadPath = null, savePath = null, contentPath = null;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--numbered":
                    numbered = true;
                    break;
                case "--playtest":
                    playtest = true;
                    break;
                case "--content" when i + 1 < args.Length:
                    contentPath = args[++i];
                    break;
                case "--load" when i + 1 < args.Length:
                    loadPath = args[++i];
                    break;
                case "--save" when i + 1 < args.Length:
                    savePath = args[++i];
                    break;
                default:
                    return Usage();
            }
        }
        if (loadPath != null && (playtest || savePath != null || contentPath != null) ||
            playtest && contentPath != null) return Usage();
        if (savePath != null && File.Exists(savePath))
        {
            Console.Error.WriteLine("This save already exists. Use --load to resume it or choose a new --save path.");
            return 1;
        }

        GameSession game;
        try
        {
            if (loadPath != null) game = GameSession.Load(loadPath);
            else if (contentPath != null) game = GameSession.NewWithContent(contentPath, savePath, seed: 4);
            else game = playtest ? GameSession.New(savePath, seed: 107, firstPlayable: true) : GameSession.New(savePath);
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            Console.Error.WriteLine(loadPath != null ? "Could not load this town. Check the file and save version."
                : contentPath != null ? "Could not start this town. Check the content file and save path."
                : "Could not create the town save. Check the file path and permissions.");
            return 1;
        }

        if (numbered || Console.IsInputRedirected || Console.IsOutputRedirected ||
            Environment.GetEnvironmentVariable("TERM") == "dumb")
            await RunNumbered(game);
        else
            await new FullScreenTown(game).Run();
        return 0;
    }

    private static int Usage()
    {
        Console.Error.WriteLine("Usage: Tavern.Terminal [--numbered] [--load <town save> | [--playtest | --content <quarry file>] [--save <new path>]]");
        return 2;
    }

    internal static bool IsFileError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or InvalidDataException
            or JsonException or ArgumentException or NotSupportedException;

    private static async Task RunNumbered(GameSession game)
    {
        var draft = new PartyDraft([], []);
        string? destinationId = null;
        ExpeditionBriefing? briefing = null;
        bool resumePreparation = game.GetView().Activity == TownActivity.ExpeditionPreparation;
        Console.WriteLine("THE THREE FLAMES — STERZING");
        while (true)
        {
            var view = game.GetView();
            if (resumePreparation)
            {
                resumePreparation = false;
                try { (draft, destinationId, briefing) = await Prepare(game, view, draft, destinationId, briefing); }
                catch (Exception ex) when (IsFileError(ex)) { Console.WriteLine("Could not write the town save. Check the file path and permissions."); }
                continue;
            }
            Console.WriteLine($"\nDay {view.Time.DayIndex + 1} / {view.Time.Watch} (tick {view.Time.Tick})");
            var visit = view.ActiveTownVisit;
            if (visit != null) Console.WriteLine($"Active town visit — {visit.Name}");
            if (view.Rathaus.CanInquire)
                foreach (string line in RathausDetails(view.Rathaus)) Console.WriteLine(line);
            Console.WriteLine("1. Inspect town");
            if (visit != null) Console.WriteLine("2. Finish visit (one watch)");
            else
            {
                string preparation = view.Activity == TownActivity.ExpeditionPreparation ? "Resume expedition preparation" : "Prepare party";
                Console.WriteLine($"2. Search and bargain (one watch)\n3. {preparation}\n4. Pass one watch");
            }
            if (view.Rathaus.CanInquire) Console.WriteLine("3. Inquire about petitions (one watch)");
            Console.WriteLine("5. Save town to file\n6. Load town from file\n7. Read expedition journals and receipts");
            bool canSearch = visit == null && !view.SearchableDepartures.IsEmpty;
            int lastChoice = canSearch ? 8 : 7;
            if (canSearch) Console.WriteLine("8. Search for overdue expedition");
            int gatherChoice = game.Validate(new GatherRumours(view.Time.Tick)) == null ? ++lastChoice : -1;
            if (gatherChoice >= 0) Console.WriteLine($"{gatherChoice}. Gather rumours (one watch)");
            var openRathaus = new StartTownVisit(view.Time.Tick, Rathaus.SiteId);
            int rathausChoice = game.Validate(openRathaus) == null ? ++lastChoice : -1;
            if (rathausChoice >= 0) Console.WriteLine($"{rathausChoice}. Visit the Rathaus (one watch)");
            var claims = view.Rathaus.CanInquire ? view.Rathaus.Petitions.Where(p => p.CanClaim).ToArray() : [];
            int firstClaimChoice = lastChoice + 1;
            foreach (var claim in claims)
                Console.WriteLine($"{++lastChoice}. {RathausClaimLabel(claim.Petition)} (one watch)");
            Console.WriteLine("0. Quit");
            var choice = ReadChoice(lastChoice);
            try
            {
                switch (choice)
                {
                    case 1:
                        Inspect(view);
                        break;
                    case 2 when visit != null:
                        await Commit(game, new FinishTownVisit(view.Time.Tick));
                        break;
                    case 2:
                        await Recruit(game);
                        break;
                    case 3 when view.Rathaus.CanInquire:
                        await Commit(game, new FinishTownVisit(view.Time.Tick) { RathausAction = new RathausInquiry() });
                        break;
                    case 3:
                        if (await OpenPreparation(game, view))
                            (draft, destinationId, briefing) = await Prepare(game, game.GetView(), draft, destinationId, briefing);
                        break;
                    case 4:
                        await Commit(game, new Pass(view.Time.Tick));
                        break;
                    case 5:
                        if (ReadPath() is string savePath)
                        {
                            if (File.Exists(savePath))
                            {
                                Console.WriteLine("1. Replace this save\n0. Cancel");
                                if (ReadChoice(1) == 0) break;
                            }
                            await game.SaveCopyAsync(savePath);
                            Console.WriteLine("Saved a copy of the current town.");
                        }
                        break;
                    case 6:
                        if (ReadPath() is string loadPath)
                        {
                            game = GameSession.Load(loadPath);
                            draft = new([], []);
                            destinationId = null;
                            briefing = null;
                            resumePreparation = game.GetView().Activity == TownActivity.ExpeditionPreparation;
                            Console.WriteLine("Town loaded. Committed watches will autosave to this file.");
                        }
                        break;
                    case 7:
                        ShowJournal(Console.Out, view);
                        break;
                    case 8 when canSearch:
                        if (await OpenPreparation(game, view) && await SearchForExpedition(game, game.GetView(), draft))
                            (draft, destinationId, briefing) = (new([], []), null, null);
                        break;
                    case var _ when choice == gatherChoice:
                        await Commit(game, new GatherRumours(view.Time.Tick));
                        break;
                    case var _ when choice == rathausChoice:
                        await Commit(game, openRathaus);
                        break;
                    case var _ when choice >= firstClaimChoice:
                        await Commit(game, new FinishTownVisit(view.Time.Tick)
                        {
                            RathausAction = new ClaimRathausReward(claims[choice - firstClaimChoice].Petition.Id)
                        });
                        break;
                    default:
                        return;
                }
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                Console.WriteLine(choice == 6 ? "Could not load this town. Check the file and save version."
                    : "Could not write the town save. Check the file path and permissions.");
            }
        }
    }

    private static int ReadChoice(int last)
    {
        while (true)
        {
            Console.Write("> ");
            string? line = Console.ReadLine();
            if (line == null) return 0;
            if (int.TryParse(line, out int choice) && choice >= 0 && choice <= last)
                return choice;
            Console.WriteLine($"Choose a number from 0 to {last}.");
        }
    }

    private static string? ReadPath()
    {
        Console.Write("Town save path (blank to cancel)> ");
        string? path = Console.ReadLine()?.Trim();
        return string.IsNullOrEmpty(path) ? null : path;
    }

    internal static string Items(IEnumerable<Item> items) =>
        string.Join(", ", items.Select(item => item.Name).DefaultIfEmpty("none"));

    internal static string Money(long kreuzer)
    {
        string sign = kreuzer < 0 ? "−" : "";
        long sechser = Math.Abs(kreuzer / PlaytestEconomy.KreuzerPerSechser);
        long remainder = Math.Abs(kreuzer % PlaytestEconomy.KreuzerPerSechser);
        if (remainder == 0) return $"{sign}{sechser} Sechser";
        return sechser == 0 ? $"{sign}{remainder} Kreuzer" : $"{sign}{sechser} Sechser, {remainder} Kreuzer";
    }

    internal static string RathausClaimLabel(RathausPetition petition) => $"Claim {petition.RewardSilver} Sechser · {petition.Title}";

    internal static IEnumerable<string> RathausDetails(RathausView rathaus)
    {
        if (rathaus.Petitions.IsEmpty) yield break;
        yield return "Rathaus petitions";
        foreach (var entry in rathaus.Petitions)
        {
            string status = entry.Reward is { } receipt ? $"{receipt.Silver} Sechser paid at tick {receipt.Tick}"
                : entry.CanClaim ? $"{entry.Petition.RewardSilver} Sechser ready to claim"
                : $"Requirement pending · {entry.Petition.RewardSilver} Sechser reward";
            yield return $"  {entry.Petition.Title} · {status}";
            yield return $"    {entry.Petition.Requirement}";
        }
    }

    internal static string RathausOutcome(RathausVisitResult outcome) =>
        outcome.Claimed is { } claimed ? $"Claimed {claimed.RewardSilver} Sechser for {claimed.Title}. One watch passed."
            : outcome.NoNewPetitions ? "No new Rathaus petitions. One watch passed."
            : outcome.Learned.Length == 1 ? "Learned a new Rathaus petition. One watch passed."
            : $"Learned {outcome.Learned.Length} new Rathaus petitions. One watch passed.";

    internal static DestinationView Destination(TavernView view, string? id) =>
        view.Destinations.FirstOrDefault(destination => destination.Id == id) ?? view.Destinations[0];

    internal static DestinationView SearchDestination(TavernView view, int departureTick) =>
        Destination(view, view.Library.First(entry => entry.DepartureTick == departureTick).Destination);

    internal static string OrderName(ExpeditionOrder order) => order switch
    {
        ExpeditionOrder.BringEveryoneBack => "Bring everyone back",
        _ => order.ToString()
    };

    internal static string SendLabel(DestinationView destination) => destination.Id == Expedition.Quarry
        ? SendToQuarry : $"Send to {destination.Name}";

    internal sealed record DraftSupply(Item Item, string Label, MarketOffer? Market = null)
    {
        internal int Quantity(PartyDraft draft) => draft.SupplyQuantities.FirstOrDefault(q => q.SupplyId == Item.SupplyId)?.Quantity ?? 0;
        internal string DraftLabel(PartyDraft draft)
        {
            int quantity = Quantity(draft);
            return Market != null && quantity > 0 ? $"{Item.Name} ×{quantity} to pack (market · {Money(Market.PriceKreuzer)} each)" : Label;
        }
        internal bool Selected(PartyDraft draft) => draft.SupplyIds.Contains(Item.Id) || Market != null && Quantity(draft) > 0;
    }

    internal static IEnumerable<DraftSupply> DraftSupplies(TavernView view)
    {
        foreach (var item in view.Stock)
        {
            bool recoveredSword = view.CommonProperty.Any(loot => loot.Id == item.Id && loot.Kind == LootKind.MagicSword);
            yield return new(item, recoveredSword || item.Id != item.SupplyId ? $"{item.Name} ({item.Id})" : item.Name);
        }
        foreach (var offer in view.MarketSupplies)
            yield return new(offer.Item, $"{offer.Item.Name} (market · {Money(offer.PriceKreuzer)})", offer);
    }

    internal static PartyDraft ToggleDraftSupply(PartyDraft draft, DraftSupply supply) =>
        draft with
        {
            SupplyIds = supply.Market != null && supply.Quantity(draft) > 0 ? draft.SupplyIds : Toggle(draft.SupplyIds, supply.Item.Id),
            SupplyQuantities = draft.SupplyQuantities.RemoveAll(q => q.SupplyId == supply.Item.SupplyId)
        };

    internal static PartyDraft SetSupplyQuantity(PartyDraft draft, string supplyId, int quantity)
    {
        var quantities = draft.SupplyQuantities;
        var current = quantities.FirstOrDefault(q => q.SupplyId == supplyId);
        if (quantity == 0)
            quantities = quantities.RemoveAll(q => q.SupplyId == supplyId);
        else
            quantities = current == null ? quantities.Add(new(supplyId, quantity)) : quantities.Replace(current, new(supplyId, quantity));
        return draft with
        {
            SupplyIds = draft.SupplyIds.RemoveAll(id => PlaytestEconomy.SupplyKind(id) == supplyId),
            SupplyQuantities = quantities
        };
    }

    private static string SupplyName(TavernView view, string id) =>
        view.MarketSupplies.FirstOrDefault(o => o.SupplyId == id)?.Item.Name ??
        view.Stock.FirstOrDefault(i => i.SupplyId == id)?.Name ?? PlaytestEconomy.FindSupply(id)?.Name ?? id;

    internal static string PackedItems(IEnumerable<Item> items) => string.Join(", ", items
        .Select(item => item.Id == item.SupplyId ? item.Name : $"{item.Name} ({item.Id})").DefaultIfEmpty("none"));

    internal static string PackedSummary(TavernView view, IEnumerable<SupplyQuantity> packed) =>
        string.Join(", ", packed.Select(q => $"{SupplyName(view, q.SupplyId)} ×{q.Quantity}").DefaultIfEmpty("none"));

    private static IEnumerable<string> PurchaseLines(TavernView view, IEnumerable<SupplyPurchase> purchases)
    {
        foreach (var purchase in purchases)
        {
            string count = purchase.Quantity > 1 ? $" ×{purchase.Quantity}" : "";
            yield return $"Buy {SupplyName(view, purchase.SupplyId)}{count} · {Money(purchase.CostKreuzer)}";
        }
    }

    internal static IEnumerable<string> PreparationCosts(TavernView view, PartyPreview preview)
    {
        foreach (string purchase in PurchaseLines(view, preview.SupplyPurchases)) yield return purchase;
        foreach (var extension in preview.ContractExtensions)
            yield return $"Extend {MemberLabel(view, extension.MemberId)} for one week · {extension.PriceSechser} Sechser";
        yield return $"Total preparation cost · {Money(preview.CostKreuzer)}";
    }

    internal static IEnumerable<string> SupplySummary(TavernView view)
    {
        yield return $"Town supplies — {Items(view.Stock)}";
        if (!view.MarketSupplies.IsEmpty)
            yield return $"Market supplies — {string.Join(", ", view.MarketSupplies.Select(offer => $"{offer.Item.Name} ({Money(offer.PriceKreuzer)})"))}";
    }

    internal static IEnumerable<string> MemorialSummary(TavernView view)
    {
        yield return "Graveyard memorial";
        if (view.Memorial.IsEmpty) yield return "  No confirmed deaths.";
        foreach (var entry in view.Memorial)
        {
            var report = view.Library.First(expedition => expedition.DepartureTick == entry.Report.DepartureTick)
                .Reports[entry.Report.ReportIndex];
            yield return $"  {entry.Name} · Journal departure {entry.Report.DepartureTick}, report at tick {report.ReturnTick}";
            var equipment = entry.Equipment;
            yield return equipment.RecordedAtDeath ? "    Equipment witnessed at death" : "    Equipment from the published account";
            yield return $"    Equipped — {string.Join(", ", equipment.Equipped.Select(item => item.Name).DefaultIfEmpty("none"))}";
            yield return $"    Carried — {string.Join(", ", equipment.Carried.Select(item => item.Name).DefaultIfEmpty("none"))}";
        }
    }

    private static string SkillName(SpecialistSkill skill) => skill switch
    {
        SpecialistSkill.SneakAttack => "Sneak Attack",
        SpecialistSkill.SleightOfHand => "Sleight of Hand",
        _ => skill.ToString()
    };

    internal static string Describe(Adventurer person)
    {
        string description = $"{person.Name} — level {person.Level} {person.Class}, {person.Role}, equipped with {Items(person.Equipped)}";
        if (person.SkillIncreases.IsEmpty) return description;

        return $"{description}. {DescribeIncreases(person.SkillIncreases)}";
    }

    private static string DescribeIncreases(ImmutableSortedDictionary<SpecialistSkill, int> increases) =>
        "Skill increases — " + string.Join(", ", increases.Select(pair => $"{SkillName(pair.Key)} +{pair.Value}"));

    private static string Describe(ApplicantView applicant) =>
        Describe(applicant.Person) + (applicant.LastRefusedTerms is { } terms ? $" (refused {terms})" : "");

    internal static string TreasureShare(HirePay pay) => pay.Shares switch
    {
        0 => "no treasure share",
        1 => "1 full treasure share",
        _ => $"{pay.Shares} treasure shares"
    };

    internal static string? OfferPayment(HiringQuote quote)
    {
        if (quote.PrepaidWeekSechser is int cost)
            return quote.Pay.Shares != 0 ? $"{cost} Sechser prepaid lodging for one week"
                : $"{cost} Sechser in prepaid wages for one week";
        return quote.Pay.DailyWageSilver > 0 ? $"{quote.Pay.DailyWageSilver} silver per day" : null;
    }

    private static string DescribeOffer(OfferTerms terms, HiringQuote quote) => OfferPayment(quote) is string payment
        ? $"Offer {terms} · {payment} · {TreasureShare(quote.Pay)}"
        : $"Offer {terms} · {TreasureShare(quote.Pay)}";

    private static void Inspect(TavernView view)
    {
        Console.WriteLine($"Applicants ({view.Applicants.Length})");
        foreach (var applicant in view.Applicants) Console.WriteLine($"  {Describe(applicant)}");
        Console.WriteLine($"Hired roster ({view.Roster.Length})");
        var grants = view.Library.SelectMany(entry => entry.Reports)
            .SelectMany(report => report.Settlement.Awards)
            .Where(award => award.ResearchSubject != null)
            .ToLookup(award => award.Id, award => award.ResearchSubject);
        foreach (var hire in view.Roster)
        {
            Console.WriteLine($"  {Describe(hire.Person)} ({hire.AgreedTerms} terms, {hire.Status})");
            if (hire.PaidThroughTick is int paidThrough)
                Console.WriteLine($"    Paid through tick {paidThrough}");
            if (hire.PersonalSilver is long balance)
                Console.WriteLine($"    Personal purse — {balance} silver");
            if (hire.Pay.DailyWageSilver > 0)
                Console.WriteLine($"    Daily wage — {hire.Pay.DailyWageSilver} silver. Wages paid — {hire.WagesPaid} silver.");
            if (hire.HolyWater is { } ritual)
            {
                string last = ritual.LastBasinTick is int tick ? $", last at tick {tick}" : "";
                Console.WriteLine($"    Holy water — {ritual.Conditions.CastingWatch} watch. Basin castings — {ritual.BasinCastings}{last}.");
                if (ritual.VialBlessedTick is int blessed)
                    Console.WriteLine($"    Vial blessed at tick {blessed}.");
            }
            if (!hire.Person.Spellbook.IsEmpty)
                Console.WriteLine($"    Spells in book — {string.Join(", ", hire.Person.Spellbook)}");
            foreach (var subject in grants[hire.Person.Id])
                Console.WriteLine($"    Research subject granted — {subject}");
            if (hire.PendingResearch is { } plan)
                Console.WriteLine($"    {plan.Subject} — waiting for funds, {StudyDays(plan.CommittedDays)} planned, total cost {plan.CostSilver} silver");
            foreach (var period in hire.Research)
            {
                string status = period.Status switch
                {
                    ResearchStatus.InProgress => "in progress",
                    ResearchStatus.TooShort => "period too short",
                    ResearchStatus.Interrupted => "interrupted",
                    ResearchStatus.Learned => "learned",
                    _ => period.Status.ToString()
                };
                string end = period.EndTick is int tick ? $", ended at tick {tick}" : "";
                string fee = period.CostSilver == 0 ? "free research" : $"{period.CostSilver} silver paid at start";
                Console.WriteLine($"    {period.Subject} — {status}, {StudyDays(period.CommittedDays)} starting at tick {period.StartTick}{end}, {fee}");
            }
        }
        foreach (string line in SupplySummary(view)) Console.WriteLine(line);
        Console.WriteLine($"Treasury after payroll — {Money(view.TreasuryKreuzer)}");
        ShowProperty(Console.Out, "Common property", view.CommonProperty);
        ShowProperty(Console.Out, "Library catalogue", view.LibraryBooks);
        Console.WriteLine($"Research library value — {view.ResearchLibrarySilver} silver");
        foreach (string line in MemorialSummary(view)) Console.WriteLine(line);
    }

    private static string StudyDays(int days) => days == 1 ? "1 day" : $"{days} days";

    private static void ShowProperty(TextWriter output, string heading, ImmutableArray<RecoveredLoot> items)
    {
        output.WriteLine($"{heading} ({items.Length})");
        foreach (var item in items)
        {
            string detail = item.Kind switch
            {
                LootKind.Book => item.LibraryCreditSilver is int credit ? $", library credit {credit} Sechser" : "",
                LootKind.MagicSword => $", {item.TreasureXp} treasure XP on recovery",
                _ => ""
            };
            output.WriteLine($"  {item.Id} ({item.Kind}) — treasure value {item.SilverValue} Sechser{detail}");
        }
    }

    internal static string MemberLabel(TavernView view, string id)
    {
        var person = view.Roster.FirstOrDefault(h => h.Person.Id == id)?.Person;
        return person == null ? id : $"{person.Name} ({id})";
    }

    internal static string SearchTargetLabel(TavernView view, int departureTick)
    {
        var entry = view.Library.FirstOrDefault(e => e.DepartureTick == departureTick);
        return entry == null ? $"Departure tick {departureTick}" :
            $"Departure tick {departureTick} · {string.Join(", ", entry.Roster.Select(id => MemberLabel(view, id)))}";
    }

    internal static string DepartureNotice(TownCommand command, TavernView view) => command switch
    {
        SearchExpedition search => $"Search party departed at tick {view.Time.Tick} to look for departure tick {search.DepartureTick}.",
        Dispatch { Destination: Expedition.Quarry } => $"Party departed for the quarry at tick {view.Time.Tick}.",
        Dispatch dispatch => $"Party departed for {Destination(view, dispatch.Destination).Name} at tick {view.Time.Tick}.",
        _ => ""
    };

    internal static string Health(Condition health)
    {
        string mobility = health.Mobile ? "" : ", unable to walk";
        string treatment = health.NeedsTreatment ? ", needs treatment" : "";
        return $"{health.Wounds}/{health.MaxWounds} Wounds, {health.Stamina}/{health.MaxStamina} Stamina{mobility}{treatment}";
    }

    internal static void ShowJournal(TextWriter output, TavernView view)
    {
        foreach (var destination in view.Destinations)
            output.WriteLine($"{destination.Name} · Known destination tags: {string.Join(", ", destination.KnownTags.DefaultIfEmpty("none"))}");
        ShowRumours(output, view.Rumours);

        foreach (var entry in view.Library)
        {
            var destination = Destination(view, entry.Destination);
            output.WriteLine($"Departure tick {entry.DepartureTick} — {destination.Name} · {OrderName(entry.Order)} · estimated return tick {entry.ExpectedReturnTick}");
            foreach (string line in BriefingMenu.Summary(destination.Briefings, entry.Briefing)) output.WriteLine($"  {line}");
            foreach (string purchase in PurchaseLines(view, entry.SupplyPurchases)) output.WriteLine($"  {purchase}");
            if (!entry.PackedSupplies.IsEmpty) output.WriteLine($"  Packed · {PackedSummary(view, entry.PackedSupplies)}");
            foreach (string id in entry.Roster)
            {
                var packing = entry.DispatchPacking.FirstOrDefault(item => item.MemberId == id);
                string supplies = packing == null ? "" : $" · supplies: {string.Join(", ", packing.SupplyIds.DefaultIfEmpty("none"))}";
                output.WriteLine($"  {MemberLabel(view, id)}{supplies}");
            }
        }
        if (!ShowLibrary(output, view)) output.WriteLine("No expedition reports yet.");
    }

    private static void ShowRumours(TextWriter output, IEnumerable<RumourView> rumours)
    {
        foreach (var rumour in rumours)
        {
            string repeat = rumour.Hearing.Repeat ? " (heard before)" : "";
            output.WriteLine($"Rumour heard at {ReportDate(rumour.Hearing.Tick)}{repeat} — {rumour.Text}");
        }
    }

    internal static string RumourNotice(TavernView view) =>
        view.Rumours.Any(rumour => rumour.Hearing.Tick == view.Time.Tick)
            ? "Spent one watch gathering rumours. Read the leads in Journal."
            : "Spent one watch gathering rumours. Nothing new was heard.";

    private static string ReportDate(int tick)
    {
        var when = new TownClock(tick);
        return $"tick {when.Tick} (day {when.DayIndex + 1}, {when.Watch})";
    }

    internal static bool ShowLibrary(TextWriter output, TavernView view, int? deliveryTick = null)
    {
        bool shown = false;
        foreach (var entry in view.Library)
        {
            string destination = entry.Destination == Expedition.Quarry
                ? "the quarry" : Destination(view, entry.Destination).Name;
            foreach (var report in entry.Reports)
            {
                if (deliveryTick.HasValue && report.ReturnTick != deliveryTick.Value) continue;
                shown = true;
                string branch = report.SideReport ? "side account" : "main account";
                string date = ReportDate(report.ReturnTick);
                if (report.JournalDelivery is { } journal)
                {
                    output.WriteLine($"Recovered journal for departure tick {entry.DepartureTick}, delivered at {date} — {branch}");
                    output.WriteLine($"  Last bearer — {MemberLabel(view, journal.BearerId)}");
                    output.WriteLine($"  Finder — {MemberLabel(view, journal.FinderId)}, departure tick {journal.FinderDepartureTick}");
                    ShowObservations(output, report, view, destination);
                    continue;
                }

                var receipt = report.Settlement;
                output.WriteLine($"Settlement for departure tick {entry.DepartureTick}, return {date} — {branch}");
                foreach (var member in report.Returned)
                    output.WriteLine($"  Returned — {MemberLabel(view, member.Id)} — {Health(member.Health)}");
                if (!report.Missing.IsEmpty)
                    output.WriteLine($"  Missing at return — {string.Join(", ", report.Missing.Select(id => MemberLabel(view, id)))}");
                ShowObservations(output, report, view, destination);
                if (report.TreasureSilver > 0) output.WriteLine($"Cash to divide — {report.TreasureSilver} Sechser");
                foreach (var award in receipt.Awards)
                {
                    var name = view.Roster.FirstOrDefault(h => h.Person.Id == award.Id)?.Person.Name ?? award.Id;
                    output.WriteLine($"  {name} — {award.TreasureXp} treasure XP, {award.CombatXp} combat XP, {award.Silver} Sechser paid");
                    if (!award.SkillIncreases.IsEmpty)
                        output.WriteLine($"    {DescribeIncreases(award.SkillIncreases)}");
                    if (award.ResearchSubject is string subject)
                        output.WriteLine($"    Research subject granted — {subject}");
                }
                output.WriteLine($"Tavern cash share — {receipt.TavernSilver} Sechser");
                ShowProperty(output, "Returned common property", receipt.CommonProperty);
            }
        }
        return shown;
    }

    private static void ShowObservations(TextWriter output, ReturnReport report, TavernView view, string destination)
    {
        foreach (var observation in report.Log)
        {
            if (observation.Action == "RecoveredJournal" && observation.Actor is string finder && observation.Subject is string bearer)
            {
                output.WriteLine($"  Tick {observation.Tick} — {MemberLabel(view, finder)} recovered the journal of {MemberLabel(view, bearer)} from departure tick {observation.Value} at {observation.Location}.");
                continue;
            }
            string action = observation.Action switch
            {
                "Dispatched" => "departed",
                "DispatchedToSearch" when observation.Value is int target => $"set out to search for departure tick {target}",
                "TravelOut" => $"travelled toward {destination}",
                "TravelHome" => "travelled home",
                "ReachedEntrance" => "reached the entrance",
                "ReturnedToEntrance" => "returned to the entrance",
                "Returned" => "returned to town",
                "HeldGround" => "held ground",
                "WolfWithdrew" => "saw the wolf withdraw",
                "RecoveredHoard" => "recovered the hoard",
                "ExpeditionGoalBlocked" => "could not complete the expedition goal",
                "ExpeditionGoalCompleted" => "completed the expedition goal",
                "DeclinedFoundSword" => "declined to take the sword",
                "Rested" => "rested",
                "RegainedMobility" => "could walk again",
                "FoundOldKiln" => "found the old kiln",
                "RejoinedRoad" => "rejoined the road",
                "FledAtRoundStart" or "PartyFlightAtRoundStart" => "fled at the start of the round",
                "CoordinatedBreakaway" => "made a coordinated breakaway",
                "CoveredWithdrawal" => "began a covered withdrawal",
                "WithdrewUnderCover" => "withdrew under cover",
                "HeldRearGuard" => "held position as the rear guard",
                "RunnersCleared" => "got clear of pursuit",
                "RearGuardBreakaway" => "broke away from the rear guard position",
                "CoverFailed" => "saw the cover fail",
                "RejoinedFugitives" => "rejoined the other fugitives",
                "PickedUpCasualty" => "picked up a casualty",
                "RunningPace" => "ran",
                "RanThrough" => "ran through the gallery",
                "GainedGround" => "gained ground",
                "WolfFollowed" => "was pursued by the wolf",
                "CrossedEntrance" => "crossed the entrance",
                "DungeonChaseEnded" => "escaped pursuit",
                "Used" => "used a supply",
                "Dropped" => "dropped a supply",
                "HeardArchersAhead" => "heard archers ahead",
                "HeardMeleePatrolAhead" => "heard a melee patrol ahead",
                "ReadiedShield" => "readied the shield",
                "KeptShieldReadied" => "kept the shield ready",
                "PackedShield" => "packed the shield",
                "KeptShieldPacked" => "kept the shield packed",
                "SawGoblinBows" => "saw goblins carrying bows",
                "SawGoblinSpears" => "saw goblins carrying spears",
                "WithdrewBehindShield" => "withdrew behind the shield",
                "WithdrewBehindStone" => "withdrew behind stone",
                "BrokeContact" => "broke contact",
                "FoundSword" => "found a sword",
                "PackedFoundSword" => "packed the newly found sword",
                "EquippedFoundSword" => "equipped the newly found sword",
                "RepackedSword" => "repacked the sword",
                "EquippedIssuedSword" => "equipped the tavern-issued sword",
                "KeptSwordReadied" => "kept the sword ready",
                "WolfBroke" => "saw the wolf break and flee",
                "WolfAmbush" => "was ambushed by a wolf",
                "WolfBite" => "was bitten by the wolf",
                "WolfWounded" => "wounded the wolf",
                "WolfSlain" => "killed the wolf",
                "BiteAvoided" => "avoided the wolf's bite",
                "Entered" => $"entered {destination}",
                "ReachedFork" => "reached the fork",
                "EncounteredCaptors" => "encountered captors",
                "SurrenderTerms" => "heard the demand to surrender",
                "Surrendered" => "surrendered",
                "Captured" => "was captured by",
                "SearchedHoldingRoom" => "searched the holding room",
                "Rescued" => "was rescued by",
                "FreedCaptive" => "freed",
                "FoundHoldingRoomEmpty" => "found the holding room empty",
                "TurnedBackInDarkness" => "turned back in darkness",
                "FoundDoorOpen" => "found the door already open",
                "FoundStuckDoor" => "found a stuck door",
                "LubricatedDoor" => "lubricated the door",
                "BashedDoor" => "bashed the door",
                "SurprisedRoomOccupants" => "opened the door and surprised the occupants",
                "OpenedDoor" => "opened the door",
                "DoorStayedShut" => "saw the door stay shut",
                "OccupantsYielded" => "saw the occupants yield the passage",
                "DiscoveredChamber" => "discovered the chamber",
                "MetWanderingScouts" => "encountered wandering scouts",
                "FoundWaysideMarker" => "found a wayside marker",
                "LookedForCompanion" => "looked for a missing companion",
                "WanderingScoutsPassed" => "saw the wandering scouts pass",
                "RecoveredSmallSiteTreasure" => "recovered treasure",
                "LitLantern" => "lit the lantern",
                "HeardDogWarning" => "heard a dog",
                "SawBaySigns" => "saw signs of the dog",
                "ChoseBay" => "chose to explore the bay",
                "ChoseRecess" => "chose to explore the recess",
                "TurnedBack" => "turned back",
                "ReachedRoom" => "reached another room",
                "MappedPassage" => "mapped a passage",
                "RestedInDungeon" => "stopped to rest",
                "SawQuarryMouse" => "saw a quarry mouse",
                "HeardQuarryMouse" => "heard a quarry mouse",
                "FoundTrayEmpty" => "found the tray empty",
                "FoundPayPouch" => "found the pay pouch",
                "FoundExposedStash" => "found the exposed stash",
                "FoundStashEmpty" => "found the stash empty",
                "SawTallyScrape" => "noticed a scrape beside the tally",
                "ExposedStash" => "uncovered the stash",
                "SearchedTallyRecess" => "searched the tally recess",
                "PackedCoins" => "packed the coins",
                "DogSurprisedParty" => "was surprised by the dog",
                "MetBayDog" => "encountered the dog in the bay",
                "StruckBayDog" => "struck the dog",
                "DogBroke" => "saw the dog break and flee",
                "DogSlain" => "killed the dog",
                "DogBite" => "was bitten by the dog",
                "WithdrewFromBayDog" => "withdrew from the dog",
                "DogPursuitEnded" => "escaped the dog's pursuit",
                "FoundBayClear" => "found the bay clear",
                "Died" => "died",
                _ => observation.Action
            };
            string actor = observation.Actor is string id
                ? view.Roster.FirstOrDefault(h => h.Person.Id == id)?.Person.Name ?? id
                : "The party";
            string subject = observation.Subject is string item ? observation.Action switch
            {
                "Rescued" or "FreedCaptive" => $" {MemberLabel(view, item)}",
                "Captured" => $" {item}",
                _ => $" ({item})"
            } : "";
            string value = observation.Value is int amount && observation.Action != "DispatchedToSearch" ? $" [{amount}]" : "";
            string tag = observation.BriefingTag is string reported ? $" Reported tag: {reported}." : "";
            output.WriteLine($"  Tick {observation.Tick} — {actor} {action}{subject} at {observation.Location}{value}.{tag}");
        }
    }

    private static async Task Recruit(GameSession game)
    {
        int tick = game.GetView().Time.Tick;
        if (game.GetView().Recruitment != RecruitmentPhase.Bargaining)
            await Commit(game, new StartRecruitment(tick));
        while (game.GetView().Recruitment == RecruitmentPhase.Bargaining)
        {
            Console.WriteLine("1. Bargain with an applicant\n0. Finish the search");
            if (ReadChoice(1) == 0)
            {
                await Commit(game, new FinishRecruitment(tick));
                return;
            }
            if (ChooseOffer(game.GetView()) is Offer offer) await Commit(game, offer);
        }
    }

    private static Offer? ChooseOffer(TavernView view)
    {
        if (view.Applicants.IsEmpty)
        {
            Console.WriteLine("There are no applicants in town.");
            return null;
        }
        Console.WriteLine("Choose an applicant");
        for (int i = 0; i < view.Applicants.Length; i++)
            Console.WriteLine($"{i + 1}. {Describe(view.Applicants[i])}");
        Console.WriteLine("0. Back");
        int applicant = ReadChoice(view.Applicants.Length);
        if (applicant == 0) return null;
        var selected = view.Applicants[applicant - 1];
        Console.WriteLine($"1. {DescribeOffer(OfferTerms.Standard, selected.StandardOffer)}");
        Console.WriteLine($"2. {DescribeOffer(OfferTerms.Improved, selected.ImprovedOffer)}");
        Console.WriteLine("0. Back");
        var id = selected.Person.Id;
        return ReadChoice(2) switch
        {
            1 => new Offer(view.Time.Tick, id, OfferTerms.Standard),
            2 => new Offer(view.Time.Tick, id, OfferTerms.Improved),
            _ => null
        };
    }

    private static async Task<bool> Commit(GameSession game, TownCommand command)
    {
        CommandResult result;
        try { result = await game.CommitAsync(command); }
        catch (Exception ex) when (IsFileError(ex))
        {
            Console.WriteLine("Could not write the town save. Check the file path and permissions.");
            return false;
        }
        Console.WriteLine(result.Outcome switch
        {
            TownOutcome.SearchStarted => "The applicants are ready to bargain.",
            TownOutcome.SearchFinished => "Search finished. One watch passed.",
            TownOutcome.Passed => "Watch passed.",
            TownOutcome.VisitStarted => $"{result.View.ActiveTownVisit!.Name} visit opened. The watch has not advanced.",
            TownOutcome.VisitFinished when result.RathausVisit is { } rathaus => RathausOutcome(rathaus),
            TownOutcome.VisitFinished => "Town visit finished. One watch passed.",
            TownOutcome.RumoursGathered => RumourNotice(result.View),
            TownOutcome.Refused => "Offer refused.",
            TownOutcome.Hired => "Applicant hired.",
            TownOutcome.PreparationStarted => "Expedition preparation opened. The watch has not advanced.",
            TownOutcome.PreparationFinished => "Finished without dispatching. One watch passed.",
            TownOutcome.Dispatched => DepartureNotice(command, result.View),
            _ => result.Error
        });
        if (result.RathausVisit is { } visit)
            foreach (var petition in visit.Learned)
                Console.WriteLine($"  {petition.Title} · {petition.Requirement}");
        if (result.Outcome == TownOutcome.RumoursGathered)
            ShowRumours(Console.Out, result.View.Rumours.Where(rumour => rumour.Hearing.Tick == result.View.Time.Tick));
        if (!result.Arrivals.IsEmpty) ShowLibrary(Console.Out, result.View, result.View.Time.Tick);
        return result.Committed;
    }

    private static async Task<bool> OpenPreparation(GameSession game, TavernView view) =>
        view.Activity == TownActivity.ExpeditionPreparation || await Commit(game, new StartExpeditionPreparation(view.Time.Tick));

    private static async Task<bool> SearchForExpedition(GameSession game, TavernView view, PartyDraft draft)
    {
        Console.WriteLine("Choose which expedition to look for.");
        for (int i = 0; i < view.SearchableDepartures.Length; i++)
            Console.WriteLine($"{i + 1}. {SearchTargetLabel(view, view.SearchableDepartures[i])}");
        Console.WriteLine("0. Back to town");
        int choice = ReadChoice(view.SearchableDepartures.Length);
        if (choice == 0) return false;

        int target = view.SearchableDepartures[choice - 1];
        return await ReviewDeparture(game, view, draft, new SearchExpedition(view.Time.Tick, target, draft), SearchDestination(view, target));
    }

    private static async Task<bool> ReviewDeparture(GameSession game, TavernView view, PartyDraft draft, TownCommand command, DestinationView destination)
    {
        if (game.Validate(command) is { } error)
        {
            Console.WriteLine(error);
            return false;
        }

        string review = command is SearchExpedition search
            ? $"Review search — {destination.Name} · {SearchTargetLabel(view, search.DepartureTick)}"
            : $"Review dispatch — {destination.Name} · {OrderName(destination.DefaultOrder)} (tick {view.Time.Tick})";
        Console.WriteLine(review);
        ShowPartyPreview(game.PreviewParty(draft, destination.Id, (command as Dispatch)?.Briefing), view, destination);
        Console.WriteLine(command is SearchExpedition
            ? "1. Confirm search (one watch)\n0. Back to town"
            : "1. Confirm dispatch (one watch)\n0. Back to draft");
        return ReadChoice(1) == 1 && await Commit(game, command);
    }

    private static async Task<(PartyDraft Draft, string? DestinationId, ExpeditionBriefing? Briefing)> Prepare(
        GameSession game, TavernView view, PartyDraft draft, string? destinationId, ExpeditionBriefing? briefing)
    {
        var available = view.Roster.Where(h => h.Status == Whereabouts.InTown && h.Condition is { Mobile: true }).ToImmutableArray();
        var supplies = DraftSupplies(view).ToArray();
        var destination = Destination(view, destinationId);
        int sendChoice = available.Length + supplies.Length + 1;
        int finishChoice = sendChoice + 1;
        int destinationChoice = view.Destinations.Length > 1 ? finishChoice + 1 : 0;
        int lastFixedChoice = Math.Max(finishChoice, destinationChoice);
        int quantityChoice = view.MarketSupplies.IsEmpty ? 0 : lastFixedChoice + 1;
        while (true)
        {
            int lastChoice = Math.Max(lastFixedChoice, quantityChoice);
            int briefingChoice = destination.Briefings.Goals.IsEmpty ? 0 : ++lastChoice;
            Console.WriteLine($"\nExpedition preparation · tick {view.Time.Tick}");
            Console.WriteLine($"Treasury — {Money(view.TreasuryKreuzer)}");
            Console.WriteLine($"Destination — {destination.Name} · {OrderName(destination.DefaultOrder)}");
            if (available.IsEmpty) Console.WriteLine("No mobile hire is available in town.");
            for (int i = 0; i < available.Length; i++)
            {
                var member = available[i].Person;
                ShowOption(i + 1, member.Name, draft.MemberIds.Contains(member.Id));
            }
            for (int i = 0; i < supplies.Length; i++)
            {
                var supply = supplies[i];
                ShowOption(available.Length + i + 1, supply.DraftLabel(draft), supply.Selected(draft));
            }
            string send = SendLabel(destination);
            Console.WriteLine($"{sendChoice}. {send}\n{finishChoice}. Finish without dispatching (one watch)");
            if (destinationChoice != 0) Console.WriteLine($"{destinationChoice}. Choose destination");
            if (quantityChoice != 0) Console.WriteLine($"{quantityChoice}. Set supply quantity");
            if (briefingChoice != 0) Console.WriteLine($"{briefingChoice}. Set expedition briefing");
            Console.WriteLine("0. Back to menu");
            ShowPartyPreview(game.PreviewParty(draft, destination.Id, briefing), view, destination);

            int choice = ReadChoice(lastChoice);
            if (choice == 0) return (draft, destination.Id, briefing);
            if (choice == sendChoice)
            {
                var dispatch = new Dispatch(view.Time.Tick, draft, destination.Id, destination.DefaultOrder) { Briefing = briefing };
                if (await ReviewDeparture(game, view, draft, dispatch, destination)) return (new([], []), null, null);
            }
            else if (choice == finishChoice)
            {
                if (await Commit(game, new FinishExpeditionPreparation(view.Time.Tick))) return (new([], []), null, null);
            }
            else if (choice == destinationChoice)
            {
                for (int i = 0; i < view.Destinations.Length; i++)
                    Console.WriteLine($"{i + 1}. {view.Destinations[i].Name} · {OrderName(view.Destinations[i].DefaultOrder)}");
                Console.WriteLine("0. Back to draft");
                int selected = ReadChoice(view.Destinations.Length);
                if (selected > 0 && view.Destinations[selected - 1].Id != destination.Id)
                {
                    destination = view.Destinations[selected - 1];
                    briefing = null;
                }
            }
            else if (choice == quantityChoice)
                draft = ReadSupplyQuantity(view, draft);
            else if (choice == briefingChoice)
                briefing = ReadBriefing(destination.Briefings, briefing);
            else if (choice <= available.Length)
                draft = draft with { MemberIds = Toggle(draft.MemberIds, available[choice - 1].Person.Id) };
            else
                draft = ToggleDraftSupply(draft, supplies[choice - available.Length - 1]);
        }
    }

    internal static string QuantityAvailability(TavernView view, MarketOffer offer)
    {
        int owned = view.StockQuantities.FirstOrDefault(q => q.SupplyId == offer.SupplyId)?.Quantity ?? 0;
        return $"{owned} in stock · {offer.AffordableQuantity} affordable before other costs";
    }

    private static PartyDraft ReadSupplyQuantity(TavernView view, PartyDraft draft)
    {
        for (int i = 0; i < view.MarketSupplies.Length; i++)
        {
            var offer = view.MarketSupplies[i];
            Console.WriteLine($"{i + 1}. {offer.Item.Name} · {QuantityAvailability(view, offer)}");
        }
        Console.WriteLine("0. Back to draft");
        int choice = ReadChoice(view.MarketSupplies.Length);
        if (choice == 0) return draft;

        var supply = view.MarketSupplies[choice - 1];
        Console.WriteLine($"Total {supply.Item.Name} to pack, using stock first (0 to clear, blank to cancel)");
        while (true)
        {
            Console.Write("> ");
            string? line = Console.ReadLine();
            if (string.IsNullOrWhiteSpace(line)) return draft;
            if (int.TryParse(line, out int quantity) && quantity >= 0) return SetSupplyQuantity(draft, supply.SupplyId, quantity);
            Console.WriteLine("Enter a nonnegative whole number.");
        }
    }

    private static ExpeditionBriefing? ReadBriefing(BriefingOptions options, ExpeditionBriefing? briefing)
    {
        var fields = BriefingMenu.Fields(options, briefing);
        for (int i = 0; i < fields.Count; i++) Console.WriteLine($"{i + 1}. {fields[i].Label}");
        Console.WriteLine("0. Back to draft");
        int field = ReadChoice(fields.Count);
        if (field == 0) return briefing;

        var choices = fields[field - 1].Choices;
        for (int i = 0; i < choices.Count; i++) Console.WriteLine($"{i + 1}. {choices[i].Label}");
        Console.WriteLine("0. Cancel change");
        int choice = ReadChoice(choices.Count);
        return choice == 0 ? briefing : choices[choice - 1].Value;
    }

    private static void ShowPartyPreview(PartyPreview preview, TavernView view, DestinationView destination)
    {
        foreach (string line in BriefingMenu.Summary(destination.Briefings, preview.Briefing)) Console.WriteLine(line);
        if (preview.Party is not { } party)
        {
            Console.WriteLine(preview.Error);
            return;
        }

        Console.WriteLine($"Party pace — {party.FeetPerTurn} feet per exploration turn");
        for (int i = 0; i < party.Formation.Length; i++)
        {
            var carrier = party.Formation[i];
            Console.WriteLine($"{i + 1} in formation — {carrier.Member.Name}, equipped with {Items(carrier.Member.Equipped)}");
            Console.WriteLine($"  Supplies — {PackedItems(carrier.Supplies)}. Load {carrier.LoadPoints}, pace {carrier.FeetPerTurn} feet per turn.");
        }
        if (!party.PackedSupplies.IsEmpty) Console.WriteLine($"Packed · {PackedSummary(view, party.PackedSupplies)}");
        Console.WriteLine($"Estimated return tick {preview.ExpectedReturnTick}");
        foreach (string cost in PreparationCosts(view, preview)) Console.WriteLine(cost);
        if (preview.Error is { } error) Console.WriteLine(error);
    }

    private static void ShowOption(int number, string name, bool selected) =>
        Console.WriteLine($"{number}. [{(selected ? "x" : " ")}] {name}");

    internal static ImmutableArray<string> Toggle(ImmutableArray<string> selected, string id) =>
        selected.Contains(id) ? selected.Remove(id) : selected.Add(id);
}
