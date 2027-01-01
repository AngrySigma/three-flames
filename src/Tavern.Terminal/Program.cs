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
using static Tavern.Application.MoneyText;

namespace Tavern.Terminal;

internal static class Program
{
    internal const string SendToQuarry = "Send to quarry";
    internal const string CancelPreparation = "Cancel preparation · free";
    internal const string PreparationCancelled = "Preparation cancelled. No watch spent. Funds and stock unchanged.";

    private static bool HasMarket(TavernView view) => view.EquipmentSellers.Any(s => s.SiteId == "market");

    internal static PartyDraft NewDraft(TavernView view) => new([], []) { StockOnly = HasMarket(view) };

    internal static string PreparationTerms(TavernView view) => HasMarket(view)
        ? $"Dispatch · 1 watch. {(view.Stock.IsEmpty ? "No supplies in stock." : "Pack from town stock.")} Cancel for free to visit Market."
        : view.MarketSupplies.IsEmpty ? "Dispatch · 1 watch. Cancel preparation for free."
        : "Only dispatch spends a watch and buys supplies.";

    private static async Task<int> Main(string[] args)
    {
        bool numbered = false, playtest = false, december = false, fundedMarket = false;
        string? loadPath = null, savePath = null, contentPath = null;
        string? roadProfile = null;
        ulong? seed = null;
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
                case "--december-playtest":
                    december = true;
                    break;
                case "--funded-market":
                    fundedMarket = true;
                    break;
                case "--road-profile" when i + 1 < args.Length:
                    roadProfile = args[++i];
                    break;
                case "--seed" when i + 1 < args.Length && ulong.TryParse(args[i + 1], out ulong parsed):
                    seed = parsed;
                    i++;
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
        if (loadPath != null && (playtest || december || savePath != null || contentPath != null || seed.HasValue) ||
            playtest && (december || contentPath != null) || december && contentPath != null ||
            !december && (fundedMarket || roadProfile != null)) return Usage();
        if (savePath != null && File.Exists(savePath))
        {
            Console.Error.WriteLine("This save already exists. Use --load to resume it or choose a new --save path.");
            return 1;
        }

        GameSession game;
        try
        {
            if (loadPath != null) game = GameSession.Load(loadPath);
            else if (contentPath != null) game = GameSession.NewWithContent(contentPath, savePath, seed ?? 4);
            else if (playtest) game = GameSession.New(savePath, seed ?? 107UL, firstPlayable: true);
            else game = GameSession.NewCampaign(Path.Combine(AppContext.BaseDirectory, "content"),
                savePath, seed ?? 4, roadProfile, fundedMarket);
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            Console.Error.WriteLine(loadPath != null ? "Could not load this town. Check the file and save version."
                : playtest ? "Could not create the town save. Check the file path and permissions."
                : "Could not start this town. Check the content, road profile and save path.");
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
        Console.Error.WriteLine("Usage: Tavern.Terminal [--numbered] [--load <town save> | [--playtest | --content <quarry file> | --december-playtest [--road-profile <id>] [--funded-market]] [--seed <number>] [--save <new path>]]");
        return 2;
    }

    internal static bool IsFileError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or InvalidDataException
            or JsonException or ArgumentException or NotSupportedException;

    internal static string[] IntroductionLines(TavernView view, Introduction guest) =>
        [$"Day {view.Time.DayIndex + 1} · Morning at The Three Flames", $"{guest.Name} — {guest.Opening}",
            $"Elsbeth — {guest.Question}", $"{guest.Name} — {guest.Request}", Introduction.Terms];

    private static async Task RunNumbered(GameSession game)
    {
        var draft = NewDraft(game.GetView());
        string? destinationId = null;
        BriefingMenu.Choice? briefing = null;
        bool resumePreparation = game.GetView().Activity == TownActivity.ExpeditionPreparation;
        Console.WriteLine("THE THREE FLAMES — STERZING");
        bool bargaining = false;
        while (true)
        {
            var view = game.GetView();
            if (view.Visitor is { } visitor)
            {
                foreach (string line in IntroductionLines(view, visitor)) Console.WriteLine(line);
                Console.WriteLine($"1. Accept · {visitor.Welcome}\n2. Decline · {visitor.Decline}\n0. Quit");
                int answer = ReadChoice(2);
                if (answer == 0) return;
                await Commit(game, new AnswerIntroduction(view.Time.Tick, visitor.Id, answer == 1));
                continue;
            }
            if (view.BlockingNotice is { } notice)
            {
                Console.WriteLine($"{NoticeLine(notice)}\n1. OK\n0. Quit");
                if (ReadChoice(1) == 0) return;
                try { await game.AcknowledgeNoticeAsync(notice.Id); }
                catch (Exception ex) when (IsFileError(ex))
                {
                    Console.WriteLine("Could not save the acknowledgment. Check the file path and permissions.");
                }
                continue;
            }
            if (view.GameOverReason != null || !view.ContractsDue.IsEmpty)
            {
                if (!await KeeperDecision(game, view)) return;
                continue;
            }
            if (bargaining && view.Recruitment == RecruitmentPhase.Bargaining)
            {
                bargaining = await Recruit(game, view);
                continue;
            }
            var seller = MarketMenu.ActiveSeller(view);
            if (resumePreparation)
            {
                resumePreparation = false;
                try { (draft, destinationId, briefing) = await Prepare(game, view, draft, destinationId, briefing); }
                catch (Exception ex) when (IsFileError(ex)) { Console.WriteLine("Could not write the town save. Check the file path and permissions."); }
                continue;
            }
            Console.WriteLine($"\nDay {view.Time.DayIndex + 1} / {view.Time.Watch} (tick {view.Time.Tick})");
            foreach (var pending in view.Notices.Where(n => n.Pending)) Console.WriteLine(NoticeLine(pending));
            var visit = view.ActiveTownVisit;
            if (visit != null) Console.WriteLine($"Active town visit — {visit.Name}");
            Console.WriteLine(Funds(view));
            foreach (string line in BeneathMenu.Town(view)) Console.WriteLine(line);
            if (view.Rathaus.CanInquire)
                foreach (string line in RathausDetails(view.Rathaus)) Console.WriteLine(line);
            Console.WriteLine("1. Inspect town");
            if (visit != null) Console.WriteLine("2. Finish visit (one watch)");
            else
            {
                string preparation = view.Activity == TownActivity.ExpeditionPreparation ? "Resume expedition preparation" : "Prepare party";
                string recruit = view.Recruitment == RecruitmentPhase.Bargaining ? "Resume bargaining"
                    : $"Search for applicants · {FromSechser(view.RecruitmentFeeSilver)} · 1 watch";
                Console.WriteLine($"2. {recruit}\n3. {preparation}\n4. Pass one watch");
            }
            if (view.Rathaus.CanInquire) Console.WriteLine("3. Inquire about petitions (one watch)");
            if (seller != null)
            {
                Console.WriteLine("3. Buy or commission equipment");
                if (MarketMenu.Ready(view, seller).Any()) Console.WriteLine("4. Collect an equipment order");
            }
            Console.WriteLine("5. Save town to file\n6. Load town from file\n7. Read expedition journals and receipts");
            bool canSearch = visit == null && !view.SearchableDepartures.IsEmpty;
            int lastChoice = canSearch ? 8 : 7;
            if (canSearch) Console.WriteLine("8. Search for overdue expedition");
            int gatherChoice = game.Validate(new GatherRumours(view.Time.Tick)) == null ? ++lastChoice : -1;
            if (gatherChoice >= 0) Console.WriteLine($"{gatherChoice}. Gather rumours (one watch) · Look for new destinations");
            var openRathaus = new StartTownVisit(view.Time.Tick, Rathaus.SiteId);
            int rathausChoice = game.Validate(openRathaus) == null ? ++lastChoice : -1;
            if (rathausChoice >= 0) Console.WriteLine($"{rathausChoice}. Visit the Rathaus (one watch)");
            bool inTown = view.Activity == TownActivity.Town;
            int sellersChoice = inTown && !view.EquipmentSellers.IsEmpty ? ++lastChoice : -1;
            if (sellersChoice >= 0) Console.WriteLine($"{sellersChoice}. Visit an equipment seller (Market and workshops, one watch)");
            var claims = view.Rathaus.CanInquire ? view.Rathaus.Petitions.Where(p => p.CanClaim).ToArray() : [];
            int firstClaimChoice = lastChoice + 1;
            foreach (var claim in claims)
                Console.WriteLine($"{++lastChoice}. {RathausClaimLabel(claim.Petition)} (one watch)");
            var services = ServiceMenu.Choices(view).ToArray();
            int firstServiceChoice = lastChoice + 1;
            foreach (var service in services)
                Console.WriteLine($"{++lastChoice}. {service.Label}");
            int noticesChoice = ++lastChoice;
            Console.WriteLine($"{noticesChoice}. Read keeper notices ({view.Notices.Length})");
            int talkChoice = PersonaMenu.Visible(view) ? ++lastChoice : -1;
            if (talkChoice >= 0) Console.WriteLine($"{talkChoice}. Conversations · Talk, spend a watch or read history");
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
                        bargaining = await Recruit(game, view);
                        break;
                    case 3 when view.Rathaus.CanInquire:
                        await Commit(game, new FinishTownVisit(view.Time.Tick) { RathausAction = new RathausInquiry() });
                        break;
                    case 3 when seller != null:
                        if (ChoosePurchase(view, seller) is { } purchase) await Commit(game, purchase);
                        break;
                    case 3:
                        if (await OpenPreparation(game, view))
                            (draft, destinationId, briefing) = await Prepare(game, game.GetView(), draft, destinationId, briefing);
                        break;
                    case 4:
                        if (seller == null) await Commit(game, new Pass(view.Time.Tick));
                        else if (ChooseCollection(view, seller) is { } collection) await Commit(game, collection);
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
                            draft = NewDraft(game.GetView());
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
                            (draft, destinationId, briefing) = (NewDraft(view), null, null);
                        break;
                    case var _ when choice == gatherChoice:
                        await Commit(game, new GatherRumours(view.Time.Tick));
                        break;
                    case var _ when choice == rathausChoice:
                        await Commit(game, openRathaus);
                        break;
                    case var _ when choice == sellersChoice:
                        if (SelectOption(view.EquipmentSellers, s => MarketMenu.SellerName(view, s.SiteId)) is { } selected)
                            await Commit(game, new StartTownVisit(view.Time.Tick, selected.SiteId));
                        break;
                    case var _ when choice == noticesChoice:
                        foreach (var line in NoticeLines(view)) Console.WriteLine(line);
                        break;
                    case var _ when choice == talkChoice:
                        await Conversations(game, view);
                        break;
                    case var _ when choice >= firstServiceChoice:
                        await Commit(game, services[choice - firstServiceChoice].Command);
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

    internal static string NoticeLine(KeeperNotice notice)
    {
        string when = notice.Pending ? "Pending" : $"Tick {notice.Tick}";
        return $"{(notice.Important ? "! " : "")}{when} · {notice.Title} — {notice.Text}";
    }

    internal static IEnumerable<string> NoticeLines(TavernView view) =>
        view.Notices.Select(NoticeLine).DefaultIfEmpty("No keeper notices yet.");

    internal static IEnumerable<string> ContractLines(TavernView view)
    {
        yield return "Resolve each contract before continuing. No watch passes.";
        foreach (var due in view.ContractsDue)
        {
            string terms = due.Overrun ? "for late work, even on release" : "to renew";
            yield return $"{due.Name} · paid through tick {due.PaidThroughTick} · {FromSechser(due.PriceSilver)} {terms}";
        }
    }

    internal static string ReleaseLabel(ContractDue due) => due.Overrun
        ? $"Pay {FromSechser(due.PriceSilver)} and release {due.Name}" : $"Release {due.Name}";

    private static async Task<bool> KeeperDecision(GameSession game, TavernView view)
    {
        Console.WriteLine($"\nTick {view.Time.Tick} · {Funds(view)}");
        if (view.GameOverReason is { } reason)
            Console.WriteLine($"Game over — {reason}");
        else
        {
            foreach (var line in ContractLines(view)) Console.WriteLine(line);
            var due = view.ContractsDue[0];
            Console.WriteLine($"3. Renew {due.Name} for {FromSechser(due.PriceSilver)}\n4. {ReleaseLabel(due)}");
        }
        Console.WriteLine("1. Read keeper notices\n2. Read expedition journals and receipts");
        int last = view.GameOverReason == null ? 4 : 2;
        if (!view.SceneHistory.IsEmpty) Console.WriteLine($"{++last}. {PersonaMenu.History}");
        Console.WriteLine("0. Quit");
        int choice = ReadChoice(last);
        if (choice == 0) return false;
        if (choice == 1)
            foreach (var line in NoticeLines(view)) Console.WriteLine(line);
        else if (choice == 2) ShowJournal(Console.Out, view);
        else if (!view.SceneHistory.IsEmpty && choice == last) ReadConversation(view);
        else await Commit(game, new ResolveContract(view.Time.Tick, view.ContractsDue[0].MemberId, choice == 3));
        return true;
    }

    private static async Task Conversations(GameSession game, TavernView view)
    {
        int count = view.Personas.Length;
        for (int i = 0; i < count; i++)
            Console.WriteLine($"{i + 1}. {PersonaMenu.Label(view.Personas[i])}");
        Console.WriteLine($"{count + 1}. {PersonaMenu.History} ({view.SceneHistory.Length})\n0. Back");
        int selection = ReadChoice(count + 1);
        if (selection == 0) return;
        if (selection > count)
        {
            ReadConversation(view);
            return;
        }

        var person = view.Personas[selection - 1];
        Console.WriteLine($"{PersonaMenu.Label(person)}\n{PersonaMenu.Benefit(person)}");
        Console.WriteLine($"1. {PersonaMenu.Talk}{(person.CanTalk ? "" : " (unavailable)")}");
        Console.WriteLine($"2. {PersonaMenu.Spend(person)}{(person.CanSpendWatch ? "" : " (unavailable)")}\n0. Back");
        int action = ReadChoice(2);
        if (action == 0) return;
        var preview = action == 1 ? person.Talk : person.Watch;
        if (preview == null)
        {
            Console.WriteLine("Unavailable. No watch passed.");
            return;
        }
        if (preview.Choices.IsEmpty)
        {
            await Commit(game, preview.Command());
            return;
        }

        foreach (var line in preview.Lines) Console.WriteLine(PersonaMenu.Line(line));
        Console.WriteLine(action == 1 ? "Elsbeth’s reply · free" : "Elsbeth’s reply · 1 watch");
        for (int i = 0; i < preview.Choices.Length; i++)
            Console.WriteLine($"{i + 1}. {TerminalFrame.Clean(preview.Choices[i])}");
        Console.WriteLine("0. Cancel");
        int reply = ReadChoice(preview.Choices.Length);
        if (reply > 0) await Commit(game, preview.Command(preview.Choices[reply - 1]), preview);
    }

    private static void ReadConversation(TavernView view)
    {
        if (view.SceneHistory.IsEmpty) Console.WriteLine("No conversations yet.");
        else if (SelectOption(view.SceneHistory, s => $"{PersonaMenu.Title(s)} · {PersonaMenu.Speakers(s)}") is { } scene)
            foreach (string line in PersonaMenu.Lines(scene)) Console.WriteLine(line);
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

    private static T? SelectOption<T>(ImmutableArray<T> options, Func<T, string> label) where T : class
    {
        for (int i = 0; i < options.Length; i++) Console.WriteLine($"{i + 1}. {label(options[i])}");
        Console.WriteLine("0. Back");
        int choice = ReadChoice(options.Length);
        return choice == 0 ? null : options[choice - 1];
    }

    private static FinishTownVisit? ChoosePurchase(TavernView view, EquipmentSellerView seller)
    {
        foreach (var offer in seller.Offers)
            Console.WriteLine($"  {offer.Equipment.Id} · {MarketMenu.Quote(offer)}");
        Console.Write("Enter an item ID (blank to cancel)> ");
        string? id = Console.ReadLine()?.Trim();
        if (string.IsNullOrEmpty(id)) return null;
        var quote = seller.Offers.FirstOrDefault(q => q.Equipment.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (quote == null)
        {
            Console.WriteLine("This seller does not offer that item.");
            return null;
        }
        Console.WriteLine($"Quantity · {quote.AffordableQuantity} affordable, 0 to cancel");
        int quantity = ReadChoice(quote.AffordableQuantity);
        if (quantity == 0) return null;
        string? wearer = null;
        if (MarketMenu.RequiresWearer(quote.Equipment))
        {
            Console.WriteLine("Choose an available wearer.");
            wearer = SelectOption(MarketMenu.Wearers(view).ToImmutableArray(), h => h.Person.Name)?.Person.Id;
            if (wearer == null) return null;
        }
        long cost = (long)quote.Equipment.CityPriceKreuzer * quantity;
        Console.WriteLine($"1. Confirm {quote.Equipment.Name} ×{quantity} · {FromKreuzer(cost)} (one watch)\n0. Cancel");
        return ReadChoice(1) == 1 ? MarketMenu.Buy(view, quote, quantity, wearer) : null;
    }

    private static FinishTownVisit? ChooseCollection(TavernView view, EquipmentSellerView seller)
    {
        var receipt = SelectOption(MarketMenu.Ready(view, seller).ToImmutableArray(),
            r => $"{MarketMenu.CollectionLabel(view, r)} (one watch)");
        return receipt == null ? null : MarketMenu.Collect(view, receipt.PurchaseTick);
    }

    internal static string Items(IEnumerable<Item> items) =>
        string.Join(", ", items.Select(item => item.Name).DefaultIfEmpty("none"));

    internal static string Funds(TavernView view, bool compact = false)
    {
        string treasury = $"Treasury {FromKreuzer(view.TreasuryKreuzer, compact)}";
        return view.SpendableKreuzer > view.TreasuryKreuzer
            ? $"{treasury} · Spendable with credit {FromKreuzer(view.SpendableKreuzer, compact)}"
            : treasury;
    }

    internal static string RathausClaimLabel(RathausPetition petition) => $"Claim {FromSechser(petition.RewardSilver)} · {petition.Title}";

    internal static IEnumerable<string> RathausDetails(RathausView rathaus)
    {
        if (rathaus.Petitions.IsEmpty && !rathaus.HasNewPetitions) yield break;
        yield return "Rathaus petitions";
        if (rathaus.HasNewPetitions) yield return "  New petitions may be available. Ask at the Rathaus.";
        foreach (var entry in rathaus.Petitions)
        {
            string progress = entry.Reward is { } receipt ? $"{FromSechser(receipt.Silver)} paid at tick {entry.ClaimedTick}"
                : entry.CanClaim ? $"{FromSechser(entry.Petition.RewardSilver)} ready to claim"
                : $"Requirement pending · {FromSechser(entry.Petition.RewardSilver)} reward";
            yield return $"  {entry.Petition.Title} · {entry.Status} · {progress}";
            yield return $"    Learned at tick {entry.LearnedTick}";
            yield return $"    {entry.Petition.Requirement}";
        }
    }

    internal static string RathausOutcome(RathausVisitResult outcome) =>
        outcome.Claimed is { } claimed ? $"Claimed {FromSechser(claimed.RewardSilver)} for {claimed.Title}. One watch passed."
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

    internal sealed record DraftSupply(Item Item, string Label, MarketOffer? Market = null, int? Owned = null)
    {
        internal bool CanSetQuantity => Market != null || Owned != null;
        internal int Limit => Market == null ? Owned ?? 0 : int.MaxValue;
        internal int Quantity(PartyDraft draft) => draft.SupplyQuantities.FirstOrDefault(q => q.SupplyId == Item.SupplyId)?.Quantity ?? 0;
        internal string DraftLabel(PartyDraft draft)
        {
            int quantity = Quantity(draft);
            if (Owned is int owned)
                return $"{Item.Name} ×{quantity} · {owned} in stock" +
                    (Market == null ? "" : $" · {FromKreuzer(Market.PriceKreuzer)} per extra");
            return Market != null && quantity > 0 ? $"{Item.Name} ×{quantity} to pack (market · {FromKreuzer(Market.PriceKreuzer)} each)" : Label;
        }
        internal bool Selected(PartyDraft draft) => draft.SupplyIds.Contains(Item.Id) || CanSetQuantity && Quantity(draft) > 0;
    }

    internal static IEnumerable<DraftSupply> DraftSupplies(TavernView view)
    {
        bool stockOnly = HasMarket(view);
        // Keep fitted gear and distinct finds individually selectable.
        var pooled = view.MarketSupplies.Where(o => stockOnly || o.SupplyId is "lantern" or "lamp-oil")
            .ToDictionary(o => o.SupplyId, o => view.Stock.Count(i => i.SupplyId == o.SupplyId));
        var shown = new HashSet<string>();
        foreach (var item in view.Stock)
        {
            if (pooled.TryGetValue(item.SupplyId, out int count))
            {
                if (stockOnly && shown.Add(item.SupplyId)) yield return new(item, item.Name, Owned: count);
                continue;
            }
            bool recoveredSword = view.CommonProperty.Any(loot => loot.Id == item.Id && loot.Kind == LootKind.MagicSword);
            if (view.MarketInventory.FirstOrDefault(unit => unit.Item.Id == item.Id)?.FittedFor is string wearer)
                yield return new(item, $"{item.Name} (fitted for {MemberLabel(view, wearer)})");
            else yield return new(item, recoveredSword || item.Id != item.SupplyId ? $"{item.Name} ({item.Id})" : item.Name);
        }
        if (stockOnly) yield break;
        foreach (var offer in view.MarketSupplies)
            yield return new(offer.Item, $"{offer.Item.Name} (market · {FromKreuzer(offer.PriceKreuzer)})", offer,
                pooled.TryGetValue(offer.SupplyId, out int owned) ? owned : null);
    }

    internal static PartyDraft ToggleDraftSupply(PartyDraft draft, DraftSupply supply) =>
        supply.Owned != null ? SetSupplyQuantity(draft, supply.Item.SupplyId, supply.Selected(draft) ? 0 : 1) :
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
            yield return $"Buy {SupplyName(view, purchase.SupplyId)}{count} · {FromKreuzer(purchase.CostKreuzer)}";
        }
    }

    internal static string LightSummary(PreparedParty party, DestinationView destination)
    {
        var packed = party.PackedSupplies;
        bool lantern = packed.Any(q => q.SupplyId == "lantern");
        int oil = packed.FirstOrDefault(q => q.SupplyId == "lamp-oil")?.Quantity ?? 0;
        bool beneath = destination.Megadungeon != null;
        int reserve = beneath ? party.LightWatches : party.LightTurns;
        string unit = beneath ? (reserve == 1 ? "watch" : "watches") : (reserve == 1 ? "turn" : "turns");
        string source = (lantern, oil) switch
        {
            (true, 0) => "Empty lantern · pack lamp oil separately",
            (true, _) => $"Reusable lantern · lamp oil ×{oil}",
            (false, > 0) => "Oil alone gives no light",
            _ => "Pack a lantern with lamp oil or torches"
        };
        if (packed.Any(q => q.SupplyId == "torch")) source = lantern || oil > 0 ? $"{source} · torches included" : "Torches";
        return $"Mundane light · {reserve} {unit} · {source}";
    }

    internal static IEnumerable<string> PreparationCosts(TavernView view, PartyPreview preview)
    {
        foreach (var loss in preview.ResearchInterruptions)
        {
            string spent = loss.SilverAlreadySpent > 0 ? $" and {FromSechser(loss.SilverAlreadySpent)} already paid" : "";
            yield return $"{MemberLabel(view, loss.WizardId)} would lose {loss.WatchesLost} watches of research on {loss.Subject}{spent}.";
        }
        foreach (string purchase in PurchaseLines(view, preview.SupplyPurchases)) yield return purchase;
        foreach (var extension in preview.ContractExtensions)
            yield return $"Extend {MemberLabel(view, extension.MemberId)} for one week · {FromSechser(extension.PriceSechser)}";
        if (preview.Party != null)
            foreach (var carrier in preview.Party.Formation)
            {
                if (carrier.Armour.Worn is { } body) yield return $"{carrier.Member.Name} wears {body.Name}";
                if (carrier.Armour.Target is { } target) yield return $"{carrier.Member.Name} readies {target.Name}";
            }
        if (!preview.SupplyPurchases.IsEmpty || !preview.ContractExtensions.IsEmpty)
            yield return $"Due on dispatch · {FromKreuzer(preview.CostKreuzer)}";
    }

    internal static IEnumerable<string> SupplySummary(TavernView view)
    {
        yield return $"Town supplies — {Items(view.Stock)}";
        if (HasMarket(view))
            yield return "Visit Market to buy supplies before preparing a party.";
        else if (!view.MarketSupplies.IsEmpty)
            yield return $"Market supplies — {string.Join(", ", view.MarketSupplies.Select(offer => $"{offer.Item.Name} ({FromKreuzer(offer.PriceKreuzer)})"))}";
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
        if (Retainers.IsRetainer(person)) return $"{person.Name} — {person.Kind}, equipped with {Items(person.Equipped)}";
        string description = $"{person.Name} — level {person.Level} {person.Class}, {person.Role}, equipped with {Items(person.Equipped)}";
        if (person.SkillIncreases.IsEmpty) return description;

        return $"{description}. {DescribeIncreases(person.SkillIncreases)}";
    }

    private static string DescribeIncreases(ImmutableSortedDictionary<SpecialistSkill, int> increases) =>
        "Skill increases — " + string.Join(", ", increases.Select(pair => $"{SkillName(pair.Key)} +{pair.Value}"));

    internal static string Describe(ApplicantView applicant)
    {
        string description = Describe(applicant.Person);
        if (applicant.StartingCondition is { } health) description += $" · {Health(health)}";
        if (applicant.LastRefusedTerms is { } terms) description += $" (refused {terms})";
        if (applicant.OfferClosed) description += " · no further offers this watch";
        return description;
    }

    internal static string TreasureShare(HirePay pay) => pay.Shares switch
    {
        0 => "no treasure share",
        1 => "1 full treasure share",
        _ => $"{pay.Shares} treasure shares"
    };

    private static string? OfferPayment(HiringQuote quote, Adventurer person)
    {
        if (quote.PrepaidWeekSechser is int cost)
            return !Retainers.IsRetainer(person) ? $"{FromSechser(cost)} prepaid lodging for one week"
                : $"{FromSechser(cost)} in prepaid wages for one week";
        return quote.Pay.DailyWageSilver > 0 ? $"{FromSechser(quote.Pay.DailyWageSilver)} per day" : null;
    }

    internal static string DescribeOffer(OfferTerms terms, HiringQuote quote, Adventurer person) =>
        OfferPayment(quote, person) is string payment
        ? $"Offer {terms} · {payment} · {TreasureShare(quote.Pay)}"
        : $"Offer {terms} · {TreasureShare(quote.Pay)}";

    private static void Inspect(TavernView view)
    {
        foreach (string line in RathausDetails(view.Rathaus)) Console.WriteLine(line);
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
            if (view.Personas.FirstOrDefault(p => p.MemberId == hire.Person.Id) is { } person)
                Console.WriteLine($"    {PersonaMenu.Relationship(person)}");
            if (hire.Condition is { } health)
                Console.WriteLine($"    {Health(health)} · {TreasureShare(hire.Pay)}");
            if (hire.EmployerId is string employer)
                Console.WriteLine($"    Employer — {MemberLabel(view, employer)}");
            if (hire.Volunteer) Console.WriteLine("    Volunteer · No upkeep");
            if (hire.PaidThroughTick is int paidThrough)
                Console.WriteLine($"    Paid through tick {paidThrough}");
            if (hire.PersonalSilver is long balance)
                Console.WriteLine($"    Personal purse — {FromSechser(balance)}");
            if (hire.Pay.DailyWageSilver > 0)
                Console.WriteLine($"    Daily wage — {FromSechser(hire.Pay.DailyWageSilver)}. Wages paid — {FromSechser(hire.WagesPaid)}.");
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
                Console.WriteLine($"    {plan.Subject} — waiting for funds, {StudyDays(plan.CommittedDays)} planned, total cost {FromSechser(plan.CostSilver)}");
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
                string fee = period.CostSilver == 0 ? "free research" : $"{FromSechser(period.CostSilver)} paid at start";
                Console.WriteLine($"    {period.Subject} — {status}, {StudyDays(period.CommittedDays)} starting at tick {period.StartTick}{end}, {fee}");
            }
        }
        foreach (string line in SupplySummary(view)) Console.WriteLine(line);
        foreach (string line in MarketMenu.TownDetails(view)) Console.WriteLine(line);
        Console.WriteLine($"Treasury after payroll — {FromKreuzer(view.TreasuryKreuzer)}");
        ShowProperty(Console.Out, "Common property", view.CommonProperty);
        ShowProperty(Console.Out, "Library catalogue", view.LibraryBooks);
        Console.WriteLine($"Research library value — {FromSechser(view.ResearchLibrarySilver)}");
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
                LootKind.Book => item.LibraryCreditSilver is int credit ? $", library credit {FromSechser(credit)}" : "",
                LootKind.MagicSword => $", {item.TreasureXp} treasure XP on recovery",
                _ => ""
            };
            output.WriteLine($"  {item.Id} ({item.Kind}) — treasure value {FromSechser(item.SilverValue)}{detail}");
        }
    }

    internal static string MemberLabel(TavernView view, string id) =>
        view.HireName(id) ?? id;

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
        var entrances = view.Destinations.Where(d => d.Megadungeon != null).ToArray();
        if (entrances.Length > 0)
        {
            output.WriteLine("Beneath Sterzing · Entrances and reported routes");
            foreach (var entrance in entrances)
            {
                output.WriteLine($"  {BeneathMenu.Entrance(entrance)}");
                output.WriteLine($"  {BeneathMenu.Targets(entrance)}");
            }
            foreach (string line in BeneathMenu.Routes(entrances[0].Megadungeon!, view.Time.Tick)) output.WriteLine($"  {line}");
        }
        foreach (var destination in view.Destinations.Where(d => d.Megadungeon == null))
        {
            if (CastleMenu.Applies(destination)) output.WriteLine($"{destination.Name} · {CastleMenu.Route}");
            else output.WriteLine($"{destination.Name} · Known destination tags: {string.Join(", ", destination.KnownTags.DefaultIfEmpty("none"))}");
            foreach (string line in DungeonKnowledgeLines(view, destination)) output.WriteLine($"  {line}");
        }
        ShowRumours(output, view.Rumours);

        foreach (var entry in view.Library)
        {
            var destination = Destination(view, entry.Destination);
            output.WriteLine($"Departure tick {entry.DepartureTick} — {destination.Name} · {BriefingMenu.OrderLabel(destination, entry.Order, entry.Briefing)} · estimated return tick {entry.ExpectedReturnTick}");
            if (CastleMenu.Applies(destination)) output.WriteLine($"  {CastleMenu.Order(entry.Briefing)}");
            foreach (string line in BriefingMenu.Summary(destination.RecordedBriefings, entry.Briefing)) output.WriteLine($"  {line}");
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

    internal static IEnumerable<string> DungeonKnowledgeLines(TavernView view, DestinationView destination)
    {
        foreach (var line in CastleMenu.Opportunities(destination)) yield return line;
        if (destination.DungeonKnowledge is not { } knowledge) yield break;

        string RoomName(string id) => knowledge.Rooms.FirstOrDefault(room => room.Id == id)?.Name ??
            (id == knowledge.EntranceId ? knowledge.EntranceName : destination.Name);

        string Location(string id)
        {
            var passage = knowledge.Passages.FirstOrDefault(p => p.Id == id);
            return passage == null ? RoomName(id) : $"Passage between {RoomName(passage.From)} and {RoomName(passage.To)}";
        }

        string FactText(DungeonKnownFact fact)
        {
            if (!fact.Text.Contains('{')) return fact.Text;
            var entry = view.Library.First(e => e.DepartureTick == fact.Report.DepartureTick);
            var witness = entry.Reports[fact.Report.ReportIndex].Log.LastOrDefault(o =>
                o.Tick == fact.ObservedTick && o.Subject == fact.Id && o.Location == fact.Location && o.DungeonText == fact.Text);
            return fact.Text.Replace("{actor}", view.HireName(witness?.Actor) ?? "One of us")
                .Replace("{person}", view.HireName(witness?.Subject) ?? "one of the missing");
        }

        yield return $"Known entrance — {knowledge.EntranceName}";
        if (knowledge.Rooms.IsEmpty && knowledge.Passages.IsEmpty && knowledge.CueIds.IsEmpty && knowledge.UnresolvedExits.IsEmpty &&
            knowledge.Facts.IsEmpty && knowledge.Finds.IsEmpty && knowledge.Rescues.IsEmpty)
            yield return "No underground discoveries reported.";
        if (!knowledge.Rooms.IsEmpty)
            yield return $"Mapped rooms — {string.Join(", ", knowledge.Rooms.Select(room => room.Name))}";
        foreach (var passage in knowledge.Passages)
            yield return $"Surveyed passage — {RoomName(passage.From)} {(passage.OneWay ? "→" : "↔")} {RoomName(passage.To)} · {passage.Feet} feet";
        foreach (var exit in knowledge.UnresolvedExits)
            yield return $"Unsurveyed exit at {RoomName(exit.OriginRoom)} — {exit.Text}";
        foreach (var fact in knowledge.Facts)
        {
            string kind = fact.Kind switch
            {
                DungeonFactKind.Obstacle => "Obstacle at ",
                DungeonFactKind.TreasureLead => "Treasure lead at ",
                _ => ""
            };
            yield return $"{kind}{Location(fact.Location)} — {FactText(fact)}{(fact.Cleared ? " (cleared)" : "")}";
        }
        foreach (var find in knowledge.Finds)
        {
            string status = find.Spent ? "spent" : find.Collected ? "collected" : "seen";
            string value = find.Silver > 0 ? $" · {FromSechser(find.Silver)}" : "";
            yield return $"Find — {find.Name} at {RoomName(find.Room)} · {status}{value}";
        }
        foreach (var rescue in knowledge.Rescues)
            yield return $"Missing hire witnessed — {MemberLabel(view, rescue.PersonId)} at {RoomName(rescue.WitnessLocation)} · departure {rescue.OriginDepartureTick}";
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
            for (int i = 0; i < entry.Reports.Length; i++)
            {
                var report = entry.Reports[i];
                if (deliveryTick.HasValue && report.ReturnTick != deliveryTick.Value) continue;
                var account = JournalProse.Render(view, new ReportReference(entry.DepartureTick, i));
                if (account == null) continue;
                shown = true;
                string arrival = account.Recovery == null ? "Returned" : "Delivered";
                output.WriteLine($"{account.Heading} · {account.Destination} · departure tick {entry.DepartureTick}");
                if (entry.Destination == CastleForecast.SiteId) output.WriteLine(CastleMenu.Order(entry.Briefing));
                output.WriteLine($"{arrival} {JournalProse.Date(account.Arrival)} (tick {account.Arrival.Tick})");
                if (account.Recovery is { } recovery)
                {
                    output.WriteLine($"  Last bearer — {recovery.LastBearerName ?? "Unknown"}");
                    output.WriteLine($"  Finder — {recovery.FinderName ?? "Unknown"}, departed {JournalProse.Date(recovery.FinderDeparture)} (tick {recovery.FinderDeparture.Tick})");
                }
                foreach (var day in account.Days)
                {
                    output.WriteLine($"Day {day.Number}");
                    foreach (var watch in day.Watches)
                    {
                        output.WriteLine($"  {watch.Time.Watch}");
                        foreach (string line in watch.Lines) output.WriteLine($"    {line}");
                    }
                }
                var reportedTags = report.Log.Select(o => o.BriefingTag).OfType<string>();
                if (reportedTags.Any()) output.WriteLine($"Reported tags · {string.Join(", ", reportedTags)}");
                if (account.Recovery != null) continue;
                var receipt = report.Settlement;
                output.WriteLine("Settlement");
                foreach (var member in report.Returned)
                    output.WriteLine($"  Returned — {MemberLabel(view, member.Id)} — {Health(member.Health)}");
                var lighting = PlaytestEconomy.CountSupplies(report.Returned.SelectMany(member => member.Supplies)
                    .Where(id => PlaytestEconomy.SupplyKind(id) is "lantern" or "lamp-oil" or "torch"));
                if (!lighting.IsEmpty) output.WriteLine($"  Lighting supplies returned — {PackedSummary(view, lighting)}");
                if (!report.Missing.IsEmpty)
                    output.WriteLine($"  Missing at return — {string.Join(", ", report.Missing.Select(id => MemberLabel(view, id)))}");
                foreach (var load in TreasureLoad.From(report))
                    output.WriteLine($"  {load.Label} · {MemberLabel(view, load.CarrierId)}");
                if (report.TreasureSilver > 0) output.WriteLine($"Cash to divide — {FromSechser(report.TreasureSilver)}");
                foreach (var award in receipt.Awards)
                {
                    var name = MemberLabel(view, award.Id);
                    output.WriteLine($"  {name} — {award.TreasureXp} treasure XP, {award.CombatXp} combat XP, {FromSechser(award.Silver)} paid");
                    if (!award.SkillIncreases.IsEmpty)
                        output.WriteLine($"    {DescribeIncreases(award.SkillIncreases)}");
                    if (award.ResearchSubject is string subject)
                        output.WriteLine($"    Research subject granted — {subject}");
                }
                output.WriteLine($"Tavern cash share — {FromSechser(receipt.TavernSilver)}");
                ShowProperty(output, "Returned common property", receipt.CommonProperty);
            }
        }
        return shown;
    }

    private static async Task<bool> Recruit(GameSession game, TavernView town)
    {
        int tick = town.Time.Tick;
        if (town.Recruitment != RecruitmentPhase.Bargaining)
        {
            var call = new StartRecruitment(tick);
            if (town.TargetedRecruitment)
            {
                Console.WriteLine("1. Characters\n2. Mercenaries\n0. Back");
                int category = ReadChoice(2);
                if (category == 0) return false;
                if (category == 2)
                {
                    var employers = Employers(town).ToImmutableArray();
                    if (employers.IsEmpty)
                    {
                        Console.WriteLine("You need a character in town with a free retainer place.");
                        return false;
                    }
                    Console.WriteLine("Choose an employer");
                    var employer = SelectOption(employers, h => $"{h.Person.Name} · {h.Person.Class}");
                    if (employer == null) return false;
                    call = call with { EmployerId = employer.Person.Id };
                }
                ImmutableArray<string> roles = category == 2
                    ? [GeneratedRecruitment.AnyOccupation, .. GeneratedRecruitment.Occupations]
                    : [GeneratedRecruitment.AnyClass, .. GeneratedRecruitment.CharacterClasses];
                string? target = SelectOption(roles, name => name);
                if (target == null) return false;
                bool opening = town.OpeningRecruitment && target == GeneratedRecruitment.AnyClass;
                Console.WriteLine($"1. Ordinary search · {FromSechser(town.RecruitmentFeeSilver)} · 1 watch");
                Console.WriteLine(opening ? "Four adventurers answer the first general call." :
                    $"2. Improved search · {FromSechser(Hiring.ImprovedSearchFee)} · 1 watch");
                Console.WriteLine("0. Back");
                int price = ReadChoice(opening ? 1 : 2);
                if (price == 0) return false;
                call = call with { Target = target, Advertise = price == 2 };
            }
            return await Commit(game, call);
        }
        // Return to the input loop after every offer so a notice can interrupt bargaining.
        if (town.EmptySearch)
            Console.WriteLine("Nobody answered the call this watch.");
        else
        {
            Console.WriteLine("1. Bargain with an applicant\n0. Finish the search");
            if (ReadChoice(1) == 1)
            {
                if (ChooseOffer(game, town, town.Applicants) is Offer offer) await Commit(game, offer);
                return true;
            }
        }
        await Commit(game, new FinishRecruitment(tick));
        return false;
    }

    internal static IEnumerable<HireView> Employers(TavernView view) =>
        view.Roster.Where(hire => hire.Status == Whereabouts.InTown && !Retainers.IsRetainer(hire.Person) &&
            hire.RetainerAllowance > view.Roster.Count(r => r.EmployerId == hire.Person.Id && r.Status != Whereabouts.ConfirmedDead));

    private static Offer? ChooseOffer(GameSession game, TavernView view, ImmutableArray<ApplicantView> applicants)
    {
        if (applicants.IsEmpty)
        {
            Console.WriteLine("There are no applicants in town.");
            return null;
        }
        Console.WriteLine("Choose an applicant");
        var selected = SelectOption(applicants, Describe);
        if (selected == null) return null;
        if (selected.OfferClosed)
        {
            Console.WriteLine($"{selected.Person.Name} will take no further offers this watch.");
            return null;
        }
        Console.WriteLine($"1. {DescribeOffer(OfferTerms.Standard, selected.StandardOffer, selected.Person)}");
        Console.WriteLine($"2. {DescribeOffer(OfferTerms.Improved, selected.ImprovedOffer, selected.Person)}");
        Console.WriteLine("0. Back");
        var id = selected.Person.Id;
        var offer = ReadChoice(2) switch
        {
            1 => new Offer(view.Time.Tick, id, OfferTerms.Standard),
            2 => new Offer(view.Time.Tick, id, OfferTerms.Improved),
            _ => null
        };
        if (offer == null || view.RecruitmentEmployerId != null || !Retainers.IsMercenary(selected.Person)) return offer;
        var employers = Employers(view).ToImmutableArray();
        if (employers.IsEmpty)
        {
            Console.WriteLine(game.Validate(offer));
            return null;
        }
        Console.WriteLine("Choose the applicant's employer in the hired roster.");
        var employer = SelectOption(employers, hire => hire.Person.Name);
        return employer == null ? null : offer with { EmployerId = employer.Person.Id };
    }

    private static async Task<bool> Commit(GameSession game, TownCommand command, PersonaPreview? opening = null)
    {
        CommandResult result;
        try
        {
            result = await game.CommitAsync(command);
            if (!result.Committed && result.Confirmation is { } warning)
            {
                Console.WriteLine($"{warning}\n1. Proceed\n0. Cancel");
                if (ReadChoice(1) == 0) return false;
                result = await game.CommitAsync(command with { Confirmed = true });
            }
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            Console.WriteLine("Could not write the town save. Check the file path and permissions.");
            return false;
        }
        Console.WriteLine(result.Outcome switch
        {
            TownOutcome.SearchStarted => result.View.EmptySearch ? "The call went out." : "The applicants are ready to bargain.",
            TownOutcome.SearchFinished => "Search finished. One watch passed.",
            TownOutcome.InnWorked => $"Inn work · {FromSechser(TownServices.WorkSilver)} at dawn.",
            TownOutcome.Passed => "Watch passed.",
            TownOutcome.Talked => "Free conversation. No watch passed.",
            TownOutcome.SpentWatchTogether => "Spent one watch together.",
            TownOutcome.VisitStarted => $"{result.View.ActiveTownVisit!.Name} visit opened. The watch has not advanced.",
            TownOutcome.VisitFinished when result.RathausVisit is { } rathaus => RathausOutcome(rathaus),
            TownOutcome.VisitFinished when result.MarketReceipt is { } receipt => MarketMenu.Receipt(result.View, receipt),
            TownOutcome.VisitFinished => "Town visit finished. One watch passed.",
            TownOutcome.RumoursGathered => RumourNotice(result.View),
            TownOutcome.Refused => "Offer refused.",
            TownOutcome.Hired when command is AnswerIntroduction guest => $"{result.View.HireName(guest.Id)} joined the company.",
            TownOutcome.IntroductionDeclined => "Invitation declined.",
            TownOutcome.Hired => "Applicant hired.",
            TownOutcome.PreparationStarted => "Expedition preparation opened. The watch has not advanced.",
            TownOutcome.PreparationFinished => PreparationCancelled,
            TownOutcome.Dispatched => DepartureNotice(command, result.View),
            TownOutcome.ContractRenewed => "Contract renewed.",
            TownOutcome.ContractEnded => "Hire released.",
            _ => result.Error
        });
        if (result.RathausVisit is { } visit)
            foreach (var petition in visit.Learned)
                Console.WriteLine($"  {petition.Title} · {petition.Requirement}");
        if (result.Outcome == TownOutcome.RumoursGathered)
            ShowRumours(Console.Out, result.View.Rumours.Where(rumour => rumour.Hearing.Tick == result.View.Time.Tick));
        if (!result.Arrivals.IsEmpty) ShowLibrary(Console.Out, result.View, result.View.Time.Tick);
        foreach (var scene in PersonaMenu.Delivered(result, opening))
            foreach (string line in PersonaMenu.Lines(scene)) Console.WriteLine(line);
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
        if (target != view.PreparingSearchFor && !await Commit(game, new SetSearchTarget(view.Time.Tick, target))) return false;
        return await ReviewDeparture(game, game.GetView(), draft, new SearchExpedition(view.Time.Tick, target, draft),
            SearchDestination(view, target), fromTown: true);
    }

    private static async Task<bool> ReviewDeparture(GameSession game, TavernView view, PartyDraft draft, TownCommand command,
        DestinationView destination, bool fromTown = false)
    {
        if (game.Validate(command) is { } error)
        {
            Console.WriteLine(error);
            return false;
        }

        var dispatch = command as Dispatch;
        string review = command is SearchExpedition search
            ? $"Review search — {destination.Name} · {SearchTargetLabel(view, search.DepartureTick)}"
            : $"Review dispatch — {destination.Name} · {BriefingMenu.OrderLabel(destination, dispatch!.Order, dispatch.Briefing)} (tick {view.Time.Tick})";
        Console.WriteLine(review);
        Console.WriteLine(PreparationTerms(view));
        if (destination.Megadungeon != null) Console.WriteLine(BeneathMenu.Entrance(destination));
        ShowPartyPreview(game, draft, view, destination, dispatch?.Briefing);
        Console.WriteLine(command is SearchExpedition ? "1. Confirm search (one watch)" : "1. Confirm dispatch (one watch)");
        Console.WriteLine(fromTown ? "0. Back to town (keep draft)" : "0. Back to draft");
        return ReadChoice(1) == 1 && await Commit(game, command);
    }

    private static async Task<(PartyDraft Draft, string? DestinationId, BriefingMenu.Choice? Briefing)> Prepare(
        GameSession game, TavernView view, PartyDraft draft, string? destinationId, BriefingMenu.Choice? briefing)
    {
        var available = view.Roster.Where(h => h.Status == Whereabouts.InTown && h.Condition is { Mobile: true }).ToImmutableArray();
        var supplies = DraftSupplies(view).ToArray();
        int? rescue = view.PreparingSearchFor;
        if (rescue != null) briefing = null;
        var destination = rescue is int target ? SearchDestination(view, target) : Destination(view, destinationId);
        int sendChoice = available.Length + supplies.Length + 1;
        int finishChoice = sendChoice + 1;
        int destinationChoice = rescue == null && view.Destinations.Length > 1 ? finishChoice + 1 : 0;
        int lastFixedChoice = Math.Max(finishChoice, destinationChoice);
        var quantities = supplies.Where(s => s.CanSetQuantity).ToArray();
        int quantityChoice = quantities.Length == 0 ? 0 : lastFixedChoice + 1;
        while (true)
        {
            int lastChoice = Math.Max(lastFixedChoice, quantityChoice);
            int clearSearchChoice = rescue != null ? ++lastChoice : 0;
            int briefingChoice = rescue != null || destination.Briefings.Goals.IsEmpty ? 0 : ++lastChoice;
            Console.WriteLine($"\nExpedition preparation · tick {view.Time.Tick}");
            Console.WriteLine(PreparationTerms(view));
            Console.WriteLine(Funds(view));
            Console.WriteLine(rescue is int search ? $"Search — {SearchTargetLabel(view, search)}"
                : $"Destination — {destination.Name} · {BriefingMenu.OrderLabel(destination, briefing?.Order ?? destination.DefaultOrder, briefing?.Value)}");
            if (destination.Megadungeon != null) Console.WriteLine(BeneathMenu.Entrance(destination));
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
            string send = rescue != null ? "Review search" : SendLabel(destination);
            Console.WriteLine($"{sendChoice}. {send}\n{finishChoice}. {CancelPreparation}");
            if (destinationChoice != 0) Console.WriteLine($"{destinationChoice}. Choose destination");
            if (quantityChoice != 0) Console.WriteLine($"{quantityChoice}. Set supply quantity");
            if (clearSearchChoice != 0) Console.WriteLine($"{clearSearchChoice}. Return to ordinary expedition");
            if (briefingChoice != 0) Console.WriteLine($"{briefingChoice}. {BriefingMenu.ActionLabel(destination)}");
            Console.WriteLine("0. Back to menu (keep draft)");
            ShowPartyPreview(game, draft, view, destination, briefing?.Value);

            int choice = ReadChoice(lastChoice);
            if (choice == 0) return (draft, destination.Id, briefing);
            if (choice == sendChoice)
            {
                TownCommand dispatch = rescue is int origin ? new SearchExpedition(view.Time.Tick, origin, draft)
                    : new Dispatch(view.Time.Tick, draft, destination.Id, briefing?.Order ?? destination.DefaultOrder) { Briefing = briefing?.Value };
                if (await ReviewDeparture(game, view, draft, dispatch, destination)) return (NewDraft(view), null, null);
            }
            else if (choice == finishChoice)
            {
                if (await Commit(game, new FinishExpeditionPreparation(view.Time.Tick))) return (NewDraft(view), null, null);
            }
            else if (choice == clearSearchChoice)
            {
                if (await Commit(game, new SetSearchTarget(view.Time.Tick, null))) return (draft, destination.Id, null);
            }
            else if (choice == destinationChoice)
            {
                for (int i = 0; i < view.Destinations.Length; i++)
                {
                    var option = view.Destinations[i];
                    var current = option.Id == destination.Id ? briefing : null;
                    string label = option.Megadungeon == null ? $"{option.Name} · {BriefingMenu.OrderLabel(option, current?.Order ?? option.DefaultOrder, current?.Value)}"
                        : $"Beneath Sterzing · {BeneathMenu.Entrance(option)}";
                    Console.WriteLine($"{i + 1}. {label}");
                    foreach (var line in CastleMenu.Forecast(option, view.Time.Tick, current?.Value))
                        Console.WriteLine($"  {line}");
                }
                Console.WriteLine("0. Back to draft");
                int selected = ReadChoice(view.Destinations.Length);
                if (selected > 0 && view.Destinations[selected - 1].Id != destination.Id)
                {
                    destination = view.Destinations[selected - 1];
                    briefing = null;
                }
            }
            else if (choice == quantityChoice)
                draft = ReadSupplyQuantity(view, draft, quantities);
            else if (choice == briefingChoice)
                briefing = ReadBriefing(destination, briefing, view.Time.Tick);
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

    private static PartyDraft ReadSupplyQuantity(TavernView view, PartyDraft draft, DraftSupply[] supplies)
    {
        for (int i = 0; i < supplies.Length; i++)
        {
            var row = supplies[i];
            string availability = row.Market is { } offer
                ? $"{FromKreuzer(offer.PriceKreuzer)} each · {QuantityAvailability(view, offer)}"
                : $"{row.Owned} in stock";
            Console.WriteLine($"{i + 1}. {row.Item.Name} · {availability}");
        }
        Console.WriteLine("0. Back to draft");
        int choice = ReadChoice(supplies.Length);
        if (choice == 0) return draft;

        var supply = supplies[choice - 1];
        string source = supply.Market == null ? $"up to {supply.Limit} in stock" : "using stock first";
        Console.WriteLine($"Total {supply.Item.Name} to pack, {source} (0 to clear, blank to cancel)");
        while (true)
        {
            Console.Write("> ");
            string? line = Console.ReadLine();
            if (string.IsNullOrWhiteSpace(line)) return draft;
            if (int.TryParse(line, out int quantity) && quantity >= 0 && quantity <= supply.Limit)
                return SetSupplyQuantity(draft, supply.Item.SupplyId, quantity);
            Console.WriteLine(supply.Market == null ? $"Enter a whole number from 0 to {supply.Limit}." : "Enter a nonnegative whole number.");
        }
    }

    private static BriefingMenu.Choice? ReadBriefing(DestinationView destination, BriefingMenu.Choice? briefing, int tick)
    {
        foreach (string line in CastleMenu.Forecast(destination, tick, briefing?.Value)) Console.WriteLine(line);
        foreach (string line in CastleMenu.Opportunities(destination)) Console.WriteLine(line);
        if (destination.Megadungeon is { } map)
        {
            Console.WriteLine(BeneathMenu.Entrance(destination));
            foreach (string line in BeneathMenu.Guidance(destination)) Console.WriteLine(line);
            foreach (string line in BeneathMenu.Routes(map, tick)) Console.WriteLine(line);
            Console.WriteLine(BeneathMenu.Targets(destination));
        }
        var fields = BriefingMenu.Fields(destination, briefing);
        for (int i = 0; i < fields.Count; i++) Console.WriteLine($"{i + 1}. {fields[i].Label}");
        Console.WriteLine("0. Back to draft");
        int field = ReadChoice(fields.Count);
        if (field == 0) return briefing;

        var choices = fields[field - 1].Choices;
        for (int i = 0; i < choices.Count; i++) Console.WriteLine($"{i + 1}. {choices[i].Label}");
        Console.WriteLine("0. Cancel change");
        int choice = ReadChoice(choices.Count);
        return choice == 0 ? briefing : choices[choice - 1];
    }

    private static void ShowPartyPreview(GameSession game, PartyDraft draft, TavernView view, DestinationView destination,
        ExpeditionBriefing? briefing)
    {
        var preview = game.PreviewParty(draft, destination.Id, briefing);
        foreach (string line in BriefingMenu.Summary(destination.Briefings, briefing)) Console.WriteLine(line);
        foreach (string line in CastleMenu.Forecast(destination, view.Time.Tick, briefing)) Console.WriteLine(line);
        foreach (string line in BeneathMenu.Preview(destination, preview)) Console.WriteLine(line);
        if (preview.Party is not { } party)
        {
            Console.WriteLine(preview.Error);
            return;
        }

        Console.WriteLine($"Party pace — {party.FeetPerTurn} feet per exploration turn");
        Console.WriteLine(LightSummary(party, destination));
        for (int i = 0; i < party.Formation.Length; i++)
        {
            var carrier = party.Formation[i];
            Console.WriteLine($"{i + 1} in formation — {carrier.Member.Name}, equipped with {Items(carrier.EquippedKit)}");
            Console.WriteLine($"  Supplies — {PackedItems(carrier.PackedOnly)}. Load {carrier.LoadPoints}, pace {carrier.FeetPerTurn} feet per turn.");
        }
        if (!party.PackedSupplies.IsEmpty) Console.WriteLine($"Packed · {PackedSummary(view, party.PackedSupplies)}");
        if (!CastleMenu.Applies(destination))
            Console.WriteLine(BeneathMenu.Estimate(destination, view.Time.Tick, preview.ExpectedReturnTick));
        foreach (string cost in PreparationCosts(view, preview)) Console.WriteLine(cost);
        if (preview.Error is { } error) Console.WriteLine(error);
    }

    private static void ShowOption(int number, string name, bool selected) =>
        Console.WriteLine($"{number}. [{(selected ? "x" : " ")}] {name}");

    internal static ImmutableArray<string> Toggle(ImmutableArray<string> selected, string id) =>
        selected.Contains(id) ? selected.Remove(id) : selected.Add(id);
}
