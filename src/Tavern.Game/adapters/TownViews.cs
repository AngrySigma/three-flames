using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Godot;
using Tavern.Application;
using Tavern.Core.Expeditions;
using Tavern.Core.Town;

namespace Tavern.Game;

public partial class TownScreen
{
    private string FundsLabel => view.SpendableKreuzer == view.TreasuryKreuzer
        ? $"Available funds · {MoneyText.FromKreuzer(view.TreasuryKreuzer)}"
        : $"Balance · {MoneyText.FromKreuzer(view.TreasuryKreuzer)}\nAvailable with credit · {MoneyText.FromKreuzer(view.SpendableKreuzer)}";

    private void RenderTown()
    {
        if (decisionOverlay != null || busy) return;
        if (menuButton != null)
            menuButton.Visible = replyPreview == null && pendingScenes.Count == 0 && view.Visitor == null;
        if (replyPreview is { } preview)
        {
            DrawReplyPreview(preview);
            return;
        }
        // Finish the delivered exchanges before drawing the next mandatory decision.
        if (pendingScenes.TryPeek(out var scene))
        {
            DrawPersonaScene(scene);
            return;
        }
        var dawn = view.GameOverReason == null ? view.DailyAccounts.FirstOrDefault(a => a.Pending) : null;
        if (dawn == null && view.Visitor is { } visitor && dialogue == null)
        {
            CloseInspection();
            ResetVisit();
            selectedSite = null;
            place = Place.Tavern;
            room = Room.Hall;
            dialogueLine = 0;
            dialogue = new Dialogue(visitor.Name, Cast[visitor.Id].Portrait,
            [
                new(visitor.Name, visitor.Opening, [new(visitor.Question, 1)]),
                new(visitor.Name, visitor.Request)
            ]);
        }
        noticesButton.Visible = view.Visitor == null;
        if (dialogue is { } conversation && dialogueOverlay != null)
        {
            DrawDialogueLine(conversation);
            return;
        }
        Control[] panes = [left, center, right];
        var scrolling = panes.Select(pane => ScrollState(pane)).ToArray();
        var focused = GetViewport().GuiGetFocusOwner() as Button;
        var focusPane = focused == null ? null : panes.FirstOrDefault(pane => pane.IsAncestorOf(focused));
        string? focusedText = focused?.Text.TrimStart('✓', '+', '▾', '▸', ' ');
        string? focusedTooltip = focused?.TooltipText;
        CloseDialogueStage();
        foreach (var pane in panes) Clear(pane);
        center.ClipContents = true;
        bool departureReview = view.Activity == TownActivity.ExpeditionPreparation && showReview;
        left.Visible = !departureReview;
        right.Visible = !RegionalMapVisible;
        panorama.Texture = Landscape(place, view.Time.Watch);
        // Apply the panorama bounds before projecting the city pins.
        center.SizeFlagsStretchRatio = departureReview || RegionalMapVisible ? 7f : 4f;
        RefreshTownFrame(departureReview);
        var menu = Flow(left);

        if (view.GameOverReason is { } reason)
        {
            var sheet = Sheet("Campaign ended", Date(view.Time.Tick), close: false);
            sheet.AddChild(Text(reason, 19, Ink));
            return;
        }
        else if (dawn == null && view.Visitor == null && !view.ContractsDue.IsEmpty)
        {
            if (view.BlockingNotice is { } first) ShowBlockingNotice(first);
            else DrawContractsDue();
            return;
        }
        else if (view.Activity == TownActivity.ExpeditionPreparation) DrawPreparation(menu);
        else if (view.ActiveTownVisit is { } visit) DrawCityVisit(menu, visit);
        else if (place == Place.City) DrawCity(menu);
        else if (place == Place.Memorial) DrawMemorial(menu);
        else DrawTavern(menu);

        for (int i = 0; i < panes.Length; i++)
        {
            var pane = panes[i];
            var (scroll, title) = ScrollState(pane);
            if (scroll != null && scrolling[i].Title == title && scrolling[i].Scroll is { } previous)
                scroll.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, previous.ScrollVertical);
        }
        if (dialogue != null)
        {
            DrawDialogue(dialogue);
        }
        else if (focusPane != null)
        {
            var replacement = focusPane.FindChildren("*", "Button", owned: false).OfType<Button>()
                .FirstOrDefault(button => !button.Disabled && button.FocusMode != FocusModeEnum.None &&
                    button.Text.TrimStart('✓', '+', '▾', '▸', ' ') == focusedText && button.TooltipText == focusedTooltip);
            replacement?.GrabFocus();
        }
        if (dawn != null) ShowDailyAccount(dawn);
        else if (view.BlockingNotice is { } item) ShowBlockingNotice(item);
    }

    private static (ScrollContainer? Scroll, string? Title) ScrollState(Control pane)
    {
        var scroll = pane.GetChildren().OfType<MarginContainer>().FirstOrDefault()?.GetChildOrNull<ScrollContainer>(0);
        var body = scroll?.GetChild<MarginContainer>(0).GetChild<VBoxContainer>(0);
        var title = body?.GetChildren().OfType<Label>().FirstOrDefault()?.Text;
        return (scroll, title);
    }

    private void DrawCity(VBoxContainer menu)
    {
        MapPins(center, panorama);
        Heading(menu, "Sterzing");
        foreach (var site in view.CitySites)
            ButtonFor(menu, WithWatchCost(site.Name, site), () => ChooseSite(site), selectedSite == site);

        Gap(menu);
        ButtonFor(menu, "Full town map · M", OpenTownMap);

        if (selectedSite is not { } choice) return;

        var details = Flow(right);
        Heading(details, CatalogueHeading(choice.Name), SiteArtwork.GetValueOrDefault(choice.Id)?.Description);
        ButtonFor(details, WithWatchCost("Visit", choice), async () =>
            await Submit(new StartTownVisit(view.Time.Tick, choice.Id), () =>
            {
                ResetVisit();
                CloseInspection();
            }), emphasized: true);
        ContactGrade(details, choice.Id);
        DrawServices(details, choice, visiting: false);
        if (choice.Id == Rathaus.SiteId) DrawRathausPetitions(details, visiting: false);
        if (MarketSeller(choice) is { } seller) DrawSellerCatalogue(details, seller, visiting: false);
        else if (choice.Id == "market") DrawMarketCatalogue(details);
    }

    private void DrawVisitBackdrop(CitySite site)
    {
        DrawTownContactPortrait(site.Id);
        Plaque(center, site.Name);
    }

    private void DrawCityVisit(VBoxContainer menu, CitySite site)
    {
        DrawVisitBackdrop(site);
        Heading(menu, site.Name, WithWatchCost("Visit in progress", site));
        ContactGrade(menu, site.Id);
        ButtonFor(menu, "Talk", () => OpenDialogue(ContactDialogue(site.Id)), conversationHeld);
        if (site.Id == Rathaus.SiteId)
        {
            DrawRathausVisit(menu, site);
            return;
        }
        var seller = MarketSeller(site);
        bool hasServices = view.Services?.Offers.Any(q => q.Offer.SiteId == site.Id) == true;
        if (hasServices && (seller != null || site.Id == "market"))
            ButtonFor(menu, site.Id == "market" ? "Better ale" : "Tavern improvements", () => Change(() =>
            {
                siteBusiness = false;
                marketOrdersOpen = false;
                selectedMarketItem = null;
            }), !siteBusiness);
        string? service = SiteArtwork.GetValueOrDefault(site.Id)?.Service ?? (seller == null ? null : "Browse offers");
        if (service != null && (seller != null || site.Id == "market"))
            ButtonFor(menu, service, () => Change(() =>
            {
                siteBusiness = true;
                marketOrdersOpen = false;
            }), siteBusiness && !marketOrdersOpen);
        if (seller != null && MarketOrders(seller).Any())
            ButtonFor(menu, "Outstanding orders", () => Change(() =>
            {
                ResetMarket();
                siteBusiness = true;
                marketOrdersOpen = true;
            }), marketOrdersOpen);
        Gap(menu);
        ButtonFor(menu, "Finish visit", async () =>
            await Submit(new FinishTownVisit(view.Time.Tick) { Conversation = conversationHeld }, () => Navigate(Place.City)), emphasized: true);
        if (!siteBusiness)
        {
            if (hasServices) DrawServices(Flow(right), site, visiting: true);
            return;
        }

        var details = Flow(right);
        Heading(details, CatalogueHeading(site.Name));
        if (seller != null)
        {
            if (marketOrdersOpen) DrawMarketOrders(details, seller);
            else DrawSellerCatalogue(details, seller, visiting: true);
        }
        else if (site.Id == "market") DrawMarketCatalogue(details);
    }

    private void DrawMarketCatalogue(Control details)
    {
        if (view.MarketSupplies.IsEmpty)
        {
            Note(details, "There are no supplies for sale.");
            return;
        }
        Gap(details);
        Note(details, FundsLabel);
        Note(details, "Buy and pack supplies during expedition preparation.");
        Gap(details);
        var stock = view.StockQuantities.ToDictionary(supply => supply.SupplyId, supply => supply.Quantity);
        DrawSupplySearch(details, marketSearch, text => marketSearch = text, (rows, query) =>
        {
            var matching = view.MarketSupplies.Where(offer => MatchesSupply(offer.Item, query)).ToArray();
            if (matching.Length == 0) Note(rows, "No supplies match your search.");
            foreach (var offer in matching)
            {
                RowTitle(rows, offer.Item.Name);
                Note(rows, SupplyAvailability(offer, stock.GetValueOrDefault(offer.SupplyId)));
                Gap(rows, 5);
            }
        });
    }

    private void DrawRathausVisit(Control menu, CitySite site)
    {
        if (view.Rathaus.CanInquire)
            ButtonFor(menu, "Ask about new petitions", () => Change(() => pendingRathausAction = new RathausInquiry()),
                pendingRathausAction is RathausInquiry);
        if (pendingRathausAction != null)
        {
            string selection = pendingRathausAction is ClaimRathausReward claim
                ? view.Rathaus.Petitions.Single(petition => petition.Petition.Id == claim.PetitionId).Petition.Title
                : "Inquiry";
            Note(menu, $"Selected · {selection}");
            ButtonFor(menu, "Clear selection", () => Change(() => pendingRathausAction = null));
        }
        Gap(menu);
        ButtonFor(menu, "Finish visit", async () =>
            await Submit(new FinishTownVisit(view.Time.Tick) { RathausAction = pendingRathausAction, Conversation = conversationHeld },
                () => Navigate(Place.City, inspectSite: site)), emphasized: true);

        DrawRathausPetitions(Flow(right), visiting: true);
    }

    private void DrawRathausPetitions(Control panel, bool visiting)
    {
        Gap(panel);
        RowTitle(panel, "Petitions");
        if (view.Rathaus.HasNewPetitions)
            panel.AddChild(Text("New petitions available.", 17, Gold, true));
        else if (view.Rathaus.Petitions.IsEmpty)
            Note(panel, "No petitions on record.");
        foreach (var group in view.Rathaus.Petitions.GroupBy(petition => petition.Status).OrderBy(group => group.Key))
        {
            panel.AddChild(new HSeparator());
            panel.AddChild(Text(Words(group.Key), 17, Gold, true));
            foreach (var petition in group) DrawRathausPetition(panel, petition, visiting);
        }
    }

    private void DrawRathausPetition(Control panel, RathausPetitionView record, bool visiting)
    {
        var petition = record.Petition;
        RowTitle(panel, petition.Title);
        Note(panel, petition.Requirement);
        Note(panel, $"Learned {Date(record.LearnedTick)}");
        if (record.Reward is { } paid && record.ClaimedTick is int claimed)
        {
            Note(panel, $"Paid {MoneyText.FromSechser(paid.Silver)} · {Date(claimed)}");
            return;
        }

        Note(panel, $"{MoneyText.FromSechser(petition.RewardSilver)} · {(record.CanClaim ? "Ready to claim" : "Requirement pending")}");
        if (visiting && record.CanClaim)
        {
            var action = new ClaimRathausReward(petition.Id);
            var choice = ButtonFor(panel, "Claim reward", () => Change(() => pendingRathausAction = action),
                pendingRathausAction == action);
            choice.TooltipText = petition.Title;
        }
    }

    private static string RathausVisitNotice(RathausVisitResult visit)
    {
        if (visit.Claimed is { } claimed) return $"Rathaus reward collected · {MoneyText.FromSechser(claimed.RewardSilver)}.";
        if (visit.NoNewPetitions) return "No new petitions at the Rathaus.";
        return visit.Learned.Length == 1 ? "A new petition is on record." : $"{visit.Learned.Length} new petitions are on record.";
    }

    private void DrawMemorial(VBoxContainer menu)
    {
        Heading(menu, "Graveyard");
        ButtonFor(menu, "Talk to the gravedigger", () => OpenDialogue(ContactDialogue("graveyard")));
        ButtonFor(menu, "Back to Sterzing", () => Navigate(Place.City));
        Plaque(center, "Parish graveyard");
        var memorial = Flow(right);
        Heading(memorial, "Memorial");
        if (view.Memorial.IsEmpty) Note(memorial, "No deaths have been confirmed.");
        foreach (var entry in view.Memorial)
            ButtonFor(memorial, NameOf(entry.AdventurerId), () => Change(() =>
            {
                examinedMemorial = entry;
                readingMemorialAccount = false;
            }), examinedMemorial == entry);

        if (examinedMemorial is not { } selected)
        {
            DrawTownContactPortrait("graveyard");
            return;
        }
        var departure = view.Library.First(entry => entry.DepartureTick == selected.Report.DepartureTick);
        if (readingMemorialAccount) DrawReport(departure, selected.Report.ReportIndex);
        else DrawCharacter(selected.Person, departure: departure, memorial: selected);
    }

    private void DrawTavern(VBoxContainer menu)
    {
        if (RegionalMapVisible)
        {
            DrawRegionalMap(menu);
            return;
        }
        Heading(menu, "The Tavern");
        if (view.Activity == TownActivity.Recruitment)
        {
            DrawRecruitment(menu);
            return;
        }

        ButtonFor(menu, "Great hall", () => ChooseRoom(Room.Hall), room == Room.Hall);
        ButtonFor(menu, "Rooms", () => ChooseRoom(Room.Rooms), room == Room.Rooms);
        ButtonFor(menu, "Armory", () => ChooseRoom(Room.Armory), room == Room.Armory);
        ButtonFor(menu, "Library", () => ChooseRoom(Room.Library), ReadingLibrary);
        ButtonFor(menu, "Hire retainers", () => ChooseRoom(Room.Retainers), room == Room.Retainers);
        Gap(menu);
        ButtonFor(menu, "Prepare expedition · 1 watch", async () => await OpenDraft(), emphasized: true);
        Gap(menu);
        ButtonFor(menu, "Back to Sterzing", () => Navigate(Place.City));

        switch (room)
        {
            case Room.Hall:
                var hall = Flow(right);
                Heading(hall, "Great hall");
                if (view.Services is { } inn)
                {
                    Note(hall, $"{inn.Beds} beds · {inn.WatchesWorkedToday} watches worked today");
                    Note(hall, $"Each watch worked pays {MoneyText.FromSechser(TownServices.WorkSilver)} at dawn.");
                    foreach (var order in inn.Offers.Where(q => q.OrderedTick != null && q.Offer.DailyIncome > 0))
                        Note(hall, order.CompletionTick > view.Time.Tick
                            ? $"{order.Offer.Name} · Due {Date(order.CompletionTick.Value)}"
                            : $"{order.Offer.Name} · +{MoneyText.FromSechser(order.Offer.DailyIncome - order.Offer.DailyCost)} per day");
                }
                if (session.Validate(new GatherRumours(view.Time.Tick)) == null)
                {
                    ButtonFor(hall, "Gather rumours · 1 watch", async () => await Submit(new GatherRumours(view.Time.Tick)));
                    if (view.Rumours.LastOrDefault() is { } latest)
                        foreach (var rumour in view.Rumours.Where(r => r.Hearing.Tick == latest.Hearing.Tick))
                            Note(hall, rumour.Text);
                }
                if (view.Services != null)
                    DrawInnWork(hall);
                ButtonFor(hall, "Pass watch", async () => await Submit(new Pass(view.Time.Tick)));
                break;
            case Room.Rooms:
                DrawRoster();
                break;
            case Room.Armory:
                DrawArmory();
                break;
            case Room.Journal:
                DrawJournal();
                break;
            case Room.Conversations:
                DrawConversationHistory();
                break;
            case Room.Library:
                DrawLibrary();
                break;
            case Room.Retainers:
                DrawHiring();
                break;
        }
    }

    private VBoxContainer Sheet(string title, string? subtitle = null, bool close = true, Control? icon = null)
    {
        Clear(center);
        center.ClipContents = true;
        Surface(center, Paper, false);
        var sheet = Flow(center, 31);
        if (close) ButtonFor(sheet, "‹  Close", () => Change(CloseSheet), paper: true);
        Heading(sheet, title, subtitle, paper: true, icon: icon);
        return sheet;
    }

    private sealed record StoreInspection(string Id, string Name, string Source, string Detail, string? Weapon = null);

    private string GearLabel(Item item) =>
        view.MarketInventory.FirstOrDefault(unit => unit.Item.Id == item.Id)?.FittedFor is string wearer
            ? $"{item.Name} · fitted for {NameOf(wearer)}" : item.Name;

    private void DrawArmory()
    {
        var stock = Flow(right);
        Heading(stock, "Tavern armory");
        if (view.Stock.IsEmpty && view.CommonProperty.IsEmpty && view.MarketInventory.IsEmpty)
            Note(stock, "The tavern has no supplies in storage.");
        foreach (var item in view.Stock)
            StoreButton(stock, new(item.Id, GearLabel(item), "Tavern stores", $"Load · {Words(item.Load)}",
                item.MeleeWeapon == MeleeWeapon.None ? null : $"Melee weapon · {Words(item.MeleeWeapon)}"));
        var otherMarketUnits = view.MarketInventory.Where(unit => !unit.CanPack || !unit.AvailableInTown).ToArray();
        if (otherMarketUnits.Length > 0)
        {
            Gap(stock);
            RowTitle(stock, "Other purchases");
            foreach (var unit in otherMarketUnits)
                StoreButton(stock, new(unit.Item.Id, GearLabel(unit.Item), "Market inventory",
                    unit.AvailableInTown ? "Town asset" : "Unavailable"));
        }
        if (!view.OtherRecoveredProperty.IsEmpty)
        {
            Gap(stock);
            RowTitle(stock, "Recovery records");
            foreach (var item in view.OtherRecoveredProperty)
                StoreButton(stock, new(item.Id, item.Name, "Recovery record", $"Type · {Words(item.Kind)}"));
        }

        if (examinedItem is not { } examined) return;
        var sheet = Sheet(examined.Name, examined.Source, icon: ItemIcon(examined.Id, 150));
        Note(sheet, examined.Detail, true);
        if (examined.Weapon != null) Note(sheet, examined.Weapon, true);
    }

    private void StoreButton(Control stock, StoreInspection item) =>
        ButtonFor(stock, item.Name, () => Change(() => examinedItem = item), examinedItem == item);

    private void DrawJournal()
    {
        var journal = Flow(right);
        Heading(journal, journalDestination == null ? "All journals" : DestinationName(journalDestination));
        ButtonFor(journal, "Back to Library", () => BackToLibrary(journalDestination));
        if (journalDestination != null) ButtonFor(journal, "All journals", () => OpenJournal());
        else if (!view.SceneHistory.IsEmpty)
            ButtonFor(journal, $"Conversations · {view.SceneHistory.Length}", () =>
            {
                historyIndex = view.SceneHistory.Length - 1;
                ChooseRoom(Room.Conversations);
            });
        var entries = view.Library.Reverse().Where(entry => journalDestination == null ||
            entry.Destination == journalDestination).ToArray();
        foreach (var entry in entries)
        {
            string label = $"{DestinationName(entry.Destination)} · {Date(entry.DepartureTick)}";
            if (view.SearchableDepartures.Contains(entry.DepartureTick)) label += " · Overdue";
            ButtonFor(journal, label, () => Change(() => examinedDeparture = entry.DepartureTick),
                examinedDeparture == entry.DepartureTick);
        }
        if (!view.Rumours.IsEmpty)
        {
            RowTitle(journal, "Rumours");
            foreach (var watch in view.Rumours.GroupBy(r => r.Hearing.Tick).Reverse())
            {
                Note(journal, Date(watch.Key));
                foreach (var rumour in watch) Note(journal, rumour.Text);
            }
        }
        var departure = entries.FirstOrDefault(e => e.DepartureTick == examinedDeparture);
        if (departure == null)
        {
            var sheet = Sheet("Expedition journal", close: false);
            Note(sheet, entries.Length > 0 ? "Choose a departure to read its accounts." :
                journalDestination == null ? "No expeditions have departed." :
                $"No expeditions have departed for {DestinationName(journalDestination)}.", true);
            return;
        }
        DrawReport(departure);
    }

    private string DestinationName(string id)
    {
        var destination = view.Destinations.FirstOrDefault(item => item.Id == id);
        if (destination == null) return Words(id);
        if (destination.DungeonKnowledge == null && view.Destinations.Any(item => item.DungeonKnowledge != null &&
            string.Equals(item.Name, destination.Name, StringComparison.OrdinalIgnoreCase)))
            return $"{destination.Name} · original route";
        return destination.Name;
    }

    private void DrawReport(LibraryEntry entry, int? reportIndex = null)
    {
        var sheet = Sheet(DestinationName(entry.Destination), $"Departed {Date(entry.DepartureTick)}");
        Note(sheet, string.Join(" · ", entry.Roster.Select(NameOf)), true);
        if (entry.Destination == CastleId)
            DrawCastlePlan(sheet, entry.DepartureTick, entry.Briefing, entry.ExpectedReturnTick);
        if (entry.Briefing is { } briefing) DrawBriefingSummary(sheet, entry.Destination, briefing, paper: true);
        else Note(sheet, $"Orders · {Words(entry.Order)}", true);
        DrawSupplyTotals(sheet, entry.PackedSupplies, entry.SupplyPurchases, receipt: true);
        foreach (var packing in entry.DispatchPacking.Where(member => !member.SupplyIds.IsEmpty))
            Note(sheet, $"{NameOf(packing.MemberId)} carried · {SupplyList(PlaytestEconomy.CountSupplies(packing.SupplyIds))}", true);
        foreach (var group in entry.EmployerGroups.Where(group => !group.RetainerIds.IsEmpty))
            Note(sheet, $"{NameOf(group.EmployerId)}’s retainers · {string.Join(", ", group.RetainerIds.Select(NameOf))}", true);
        if (reportIndex == null && view.SearchableDepartures.Contains(entry.DepartureTick))
        {
            Note(sheet, "Overdue", true);
            ButtonFor(sheet, "Prepare search party · 1 watch", async () => await OpenDraft(entry.DepartureTick),
                paper: true, emphasized: true);
        }
        if (entry.Reports.IsEmpty) Note(sheet, "No account has reached the tavern.", true);
        else if (reportIndex == null && (IsRegionEntrance(entry.Destination) || entry.Destination == CastleId))
            ButtonFor(sheet, "View routes in Library", () => Change(() =>
            {
                CloseInspection();
                room = Room.Library;
                SelectLibraryLocation(entry.Destination);
            }), paper: true);
        if (!entry.Disappeared.IsEmpty)
            Note(sheet, $"Disappeared · {string.Join(", ", entry.Disappeared.Select(NameOf))}", true);

        for (int i = 0; i < entry.Reports.Length; i++)
        {
            if (reportIndex is int selected && i != selected) continue;
            var account = entry.Reports[i];
            var reference = new ReportReference(entry.DepartureTick, i);
            var prose = JournalProse.Render(view, reference, reviewCast ? NameOf : null);
            if (prose == null) continue;
            bool recoveredFromDead = account.JournalDelivery is { } delivery && !account.Log.IsDefaultOrEmpty &&
                account.Log[^1] is { Action: "Died" } last && last.Actor == delivery.BearerId;
            var (heading, handwriting) = fonts.ForJournal(reference, account.JournalDelivery != null, recoveredFromDead);
            Gap(sheet);
            DrawJournalHeading(sheet, prose, heading);
            Note(sheet, $"{prose.Destination} · Arrived {JournalProse.Date(prose.Arrival)}", true);
            if (prose.Recovery is { } recovery)
            {
                if (recovery.FinderName is { } finder)
                    Note(sheet, $"Found by {finder} · Finder departed {JournalProse.Date(recovery.FinderDeparture)}", true);
                if (recovery.LastBearerName is { } bearer)
                    Note(sheet, $"Last carried by {bearer}", true);
            }
            if (!account.Returned.IsEmpty)
            {
                Note(sheet, $"Returned · {string.Join(", ", account.Returned.Select(member => NameOf(member.Id)))}", true);
                var lighting = PlaytestEconomy.CountSupplies(account.Returned.SelectMany(member => member.Supplies)
                    .Where(id => SectionFor(PlaytestEconomy.SupplyKind(id)) == SupplySection.Light));
                if (!lighting.IsEmpty) Note(sheet, $"Light supplies brought back · {SupplyList(lighting)}", true);
            }
            if (!account.Missing.IsEmpty)
                Note(sheet, $"Reported missing · {string.Join(", ", account.Missing.Select(NameOf))}", true);
            DrawJournalDays(sheet, prose, handwriting);
            var discoveries = NewKnowledge(entry, i).ToArray();
            if (discoveries.Length > 0)
            {
                RowTitle(sheet, "New knowledge", true);
                Note(sheet, string.Join(" · ", discoveries), true);
            }
            if (account.JournalDelivery != null) continue;
            RowTitle(sheet, "Settlement", true);
            foreach (var load in TreasureLoad.From(account))
                EquipmentRow(sheet, TreasureLoad.ArtKey, $"{load.Label} · {NameOf(load.CarrierId)}");
            foreach (var award in account.Settlement.Awards)
                Note(sheet, $"{NameOf(award.Id)} · {MoneyText.FromSechser(award.Silver)} · {award.TreasureXp} treasure XP · {award.CombatXp} combat XP", true);
            Note(sheet, $"Tavern proceeds · {MoneyText.FromSechser(account.Settlement.TavernSilver)}", true);
            foreach (var property in account.Settlement.CommonProperty)
                Note(sheet, $"Recovered property · {Words(property.Id)}", true);
        }
    }

    private void DrawJournalHeading(Control sheet, JournalAccount account, Font? face)
    {
        var label = Text(account.Heading, 26, Ink, true);
        sheet.AddChild(label);
        if (face != null)
        {
            label.AddThemeFontOverride("font", face);
            return;
        }

        string art = account.Kind switch
        {
            JournalAccountKind.Side => "vinque-side",
            JournalAccountKind.Recovered => "vinque-recovered",
            _ => "vinque-main"
        };
        var texture = GD.Load<Texture2D>($"res://art/town/journal/{art}.png");
        var size = texture.GetSize() / 2f;
        label.CustomMinimumSize = new Vector2(0, size.Y);
        label.SelfModulate = Colors.Transparent;
        var lettering = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            Texture = texture,
            Modulate = Ink,
            MouseFilter = MouseFilterEnum.Ignore
        };
        label.AddChild(lettering);
        lettering.Size = size;
    }

    private void DrawJournalDays(Control sheet, JournalAccount account, Font? handwriting)
    {
        foreach (var day in account.Days)
        {
            Gap(sheet, 4);
            RowTitle(sheet, $"Day {day.Number}", true);
            foreach (var watch in day.Watches)
            {
                var passage = Column(4);
                sheet.AddChild(passage);
                passage.AddChild(Text(Words(watch.Time.Watch), 17, SoftInk, true));
                foreach (string line in watch.Lines)
                {
                    var paragraph = Text(line, handwriting == null ? 18 : 20, Ink);
                    if (handwriting != null) paragraph.AddThemeFontOverride("font", handwriting);
                    passage.AddChild(paragraph);
                }
            }
        }
    }

}
