using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Tavern.Application;
using Tavern.Core.Expeditions;
using Tavern.Core.Town;

namespace Tavern.Game;

public partial class TownScreen
{
    private enum SupplySection { Light, Food, Tools, Miscellaneous }

    private readonly HashSet<SupplySection> collapsedSupplySections = [];
    private string draftSupplySearch = "";

    private void DrawPreparation(VBoxContainer menu)
    {
        var draft = Draft();
        var preview = session.PreviewParty(draft, destinationId!, draftBriefing);
        string? blocked = session.Validate(DepartureCommand()) ?? preview.Error;
        string title = searchTarget == null ? "Expedition" : "Search expedition";
        var details = Flow(right);
        DrawManifest(details, draft, preview);

        if (showReview)
        {
            DrawLineup();
            var card = new PanelContainer();
            card.AddThemeStyleboxOverride("panel", Frame(new Color("#211811eb"), Brass, 1, 4));
            AnchorBetween(center, card, 0.035f, 0.035f, 0.39f, 0.035f);
            var controls = Column(8);
            card.AddChild(controls);
            Heading(controls, "Departure");
            ButtonFor(controls, "Back to preparation", () => Change(() => showReview = false));
            ButtonFor(controls, "Confirm departure", async () => await Submit(DepartureCommand(), FinishDraft),
                emphasized: true, disabled: blocked != null);
            if (blocked != null) Note(controls, blocked);
            return;
        }

        Heading(menu, title);
        foreach (var page in new[] { DraftPage.Party, DraftPage.Supplies, DraftPage.Orders })
            ButtonFor(menu, Words(page), () => Change(() => draftPage = page), draftPage == page);
        Gap(menu);
        ButtonFor(menu, "Review departure", () => Change(() => showReview = true), emphasized: true, disabled: blocked != null);
        if (blocked != null) Note(menu, blocked);
        ButtonFor(menu, "Finish without dispatching", async () =>
            await Submit(new FinishExpeditionPreparation(view.Time.Tick), FinishDraft));

        switch (draftPage)
        {
            case DraftPage.Party:
                DrawDraftRoster();
                break;
            case DraftPage.Supplies:
                DrawDraftSupplies();
                break;
            case DraftPage.Orders:
                DrawDraftOrders();
                break;
        }
    }

    private void DrawDraftRoster()
    {
        var sheet = Sheet("Choose the party", close: false);
        var available = view.Roster.Where(hire => hire.Status == Whereabouts.InTown && hire.Condition is { Mobile: true })
            .ToArray();
        var leaders = available.Where(hire => !Retainers.IsRetainer(hire.Person)).ToArray();
        if (leaders.Length == 0) Note(sheet, "No adventurers are ready to depart.", true);
        int selectedLeaders = SelectedAdventurers().Count();
        var retainers = available.Where(hire => Retainers.IsRetainer(hire.Person)).ToArray();

        foreach (var leader in leaders)
        {
            var person = leader.Person;
            bool selected = draftMembers.Contains(person.Id);
            var choice = ButtonFor(sheet, $"{(selected ? "✓  " : "+  ")}{DisplayName(person)} · {person.Class}",
                () => ToggleMember(person), selected, paper: true, disabled: !selected && selectedLeaders >= 4);
            choice.Icon = PortraitHead(person, forExpedition: true);
            choice.ExpandIcon = true;
            choice.AddThemeConstantOverride("icon_max_width", 48);
            choice.AddThemeConstantOverride("h_separation", 12);
            choice.CustomMinimumSize = new Vector2(0, 62);
            var attached = retainers.Where(retainer => retainer.EmployerId == person.Id).ToArray();
            if (attached.Length == 0) continue;
            var nested = Indented(sheet);
            foreach (var retainer in attached) DraftRetainer(nested, retainer.Person, selected);
        }

        var unattached = retainers.Where(retainer => retainer.EmployerId == null).ToArray();
        if (unattached.Length == 0) return;
        Gap(sheet);
        RowTitle(sheet, "Unattached retainers", true);
        foreach (var retainer in unattached) DraftRetainer(sheet, retainer.Person, selectedLeaders > 0);
    }

    private void DraftRetainer(Control sheet, Adventurer person, bool canSelect)
    {
        bool selected = draftMembers.Contains(person.Id);
        var choice = ButtonFor(sheet, $"{(selected ? "✓  " : "+  ")}{DisplayName(person)}",
            () => ToggleMember(person), selected, paper: true, disabled: !selected && !canSelect);
        SetPortraitIcon(choice, person, forExpedition: true);
    }

    private void DrawDraftSupplies()
    {
        var sheet = Sheet("Supplies", close: false);
        if (view.Stock.IsEmpty && view.MarketSupplies.IsEmpty)
        {
            Note(sheet, "No supplies are available.", true);
            return;
        }

        var marketIds = view.MarketSupplies.Select(offer => offer.SupplyId).ToHashSet();
        var exactStock = view.Stock.Where(item => !marketIds.Contains(item.SupplyId)).ToArray();
        var stock = view.StockQuantities.ToDictionary(supply => supply.SupplyId, supply => supply.Quantity);
        if (!view.MarketSupplies.IsEmpty)
        {
            Note(sheet, "Pack from storage first. Buy the rest on departure.", true);
            Note(sheet, FundsLabel, true);
        }

        DrawSupplySearch(sheet, draftSupplySearch, text => draftSupplySearch = text, (rows, query) =>
        {
            var offers = view.MarketSupplies.Where(offer => MatchesSupply(offer.Item, query))
                .ToLookup(offer => SectionFor(offer.SupplyId));
            var items = exactStock.Where(item => MatchesSupply(item, query)).ToLookup(item => SectionFor(item.SupplyId));
            if (offers.Count == 0 && items.Count == 0) Note(rows, "No supplies match your search.", true);

            foreach (var section in Enum.GetValues<SupplySection>())
            {
                if (!offers.Contains(section) && !items.Contains(section)) continue;
                if (query.Length > 0) RowTitle(rows, Words(section), true);
                else
                {
                    bool collapsed = collapsedSupplySections.Contains(section);
                    var toggle = ButtonFor(rows, $"{(collapsed ? "▸" : "▾")}  {Words(section)}", () => Change(() =>
                    {
                        if (!collapsedSupplySections.Remove(section)) collapsedSupplySections.Add(section);
                    }), paper: true);
                    toggle.TooltipText = $"Toggle {Words(section)} supplies";
                    if (collapsed) continue;
                }

                var matching = Indented(rows);
                if (section == SupplySection.Light)
                {
                    string burn = IsRegionEntrance(destinationId!)
                        ? "One flask lasts 2 watches. A torch lasts 1 watch."
                        : "One flask lasts 24 turns. A torch lasts 6 turns.";
                    Note(matching, $"Lanterns are reusable and come empty. {burn}", true);
                    Note(matching, "Oil used on locks or thrown in a fight leaves less for light.", true);
                }
                foreach (var offer in offers[section])
                    SupplyQuantityRow(matching, offer, stock.GetValueOrDefault(offer.SupplyId));
                foreach (var item in items[section]) SupplyButton(matching, item);
            }
        }, paper: true);
    }

    private void DrawSupplySearch(Control panel, string current, Action<string> remember,
        Action<VBoxContainer, string> draw, bool paper = false, string placeholder = "Find supplies")
    {
        var field = new LineEdit
        {
            Text = current,
            PlaceholderText = placeholder,
            ClearButtonEnabled = true,
            CustomMinimumSize = new Vector2(0, 38)
        };
        field.AddThemeFontOverride("font", fonts.Body);
        field.AddThemeFontSizeOverride("font_size", 18);
        field.AddThemeColorOverride("font_color", paper ? Ink : Cream);
        field.AddThemeColorOverride("font_placeholder_color", paper ? SoftInk : Muted);
        field.AddThemeColorOverride("caret_color", paper ? Ink : Cream);
        field.AddThemeStyleboxOverride("normal",
            Frame(paper ? new Color("#e8d0a6") : new Color("#523728"), paper ? new Color("#b89362") : Brass, 1, 3));
        field.AddThemeStyleboxOverride("focus", Frame(Colors.Transparent, Gold, 2, 3));
        panel.AddChild(field);
        var rows = Column(8);
        panel.AddChild(rows);
        field.TextChanged += text =>
        {
            remember(text);
            Clear(rows);
            draw(rows, text.Trim());
        };
        draw(rows, current.Trim());
    }

    private static bool MatchesSupply(Item item, string query) =>
        item.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        item.SupplyId.Contains(query, StringComparison.OrdinalIgnoreCase);

    private static string SupplyAvailability(MarketOffer offer, int owned) =>
        $"{MoneyText.FromKreuzer(offer.PriceKreuzer)} each · {TavernStock(owned)} · Can buy {offer.AffordableQuantity}";

    private static SupplySection SectionFor(string id) => id switch
    {
        "torch" or "lantern" or "lamp-oil" => SupplySection.Light,
        "rations" => SupplySection.Food,
        "rope" or "pole" => SupplySection.Tools,
        _ => SupplySection.Miscellaneous
    };

    private void SupplyButton(Control sheet, Item item)
    {
        bool selected = draftSupplies.Contains(item.Id);
        ButtonFor(sheet, $"{(selected ? "✓  " : "+  ")}{GearLabel(item)}", () => Change(() =>
        {
            if (!draftSupplies.Remove(item.Id)) draftSupplies.Add(item.Id);
        }), selected, paper: true);
    }

    private void SupplyQuantityRow(Control sheet, MarketOffer offer, int owned)
    {
        int quantity = draftQuantities.GetValueOrDefault(offer.SupplyId);
        sheet.AddChild(new HSeparator());
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 8);
        sheet.AddChild(row);
        var details = Column(2);
        row.AddChild(details);
        RowTitle(details, offer.Item.Name, true);
        Note(details, SupplyAvailability(offer, owned), true);

        var remove = QuantityButton(row, "−", () => Change(() =>
        {
            if (quantity == 1) draftQuantities.Remove(offer.SupplyId);
            else draftQuantities[offer.SupplyId] = quantity - 1;
        }), quantity == 0);
        remove.TooltipText = $"Pack one less {offer.Item.Name}";
        var amount = Text(quantity.ToString(), 20, Ink, true, HorizontalAlignment.Center);
        amount.CustomMinimumSize = new Vector2(32, 0);
        row.AddChild(amount);
        var add = QuantityButton(row, "+", () => Change(() => draftQuantities[offer.SupplyId] = quantity + 1),
            quantity == int.MaxValue || quantity >= (long)owned + offer.AffordableQuantity);
        add.TooltipText = $"Pack one more {offer.Item.Name}";
    }

    private Button QuantityButton(Control panel, string caption, Action change, bool disabled)
    {
        var button = ButtonFor(panel, caption, change, paper: true, disabled: disabled);
        button.Alignment = HorizontalAlignment.Center;
        button.ClipText = false;
        button.TextOverrunBehavior = TextServer.OverrunBehavior.NoTrimming;
        button.CustomMinimumSize = new Vector2(42, 39);
        button.AddThemeFontSizeOverride("font_size", 23);
        return button;
    }

    private void DrawDraftOrders()
    {
        var sheet = Sheet("Orders", close: false);
        foreach (int departure in view.SearchableDepartures.Where(t => t != searchTarget))
            ButtonFor(sheet, $"Search for departure {Date(departure)}", async () =>
                await Submit(new SetSearchTarget(view.Time.Tick, departure), () => SetDraftDestination(view.PreparingSearchFor)),
                paper: true);
        if (searchTarget != null)
        {
            Note(sheet, $"Search for departure {Date(searchTarget.Value)} · {DestinationName(destinationId!)}", true);
            Note(sheet, "Bring everyone back", true);
            ButtonFor(sheet, "Switch to ordinary expedition", async () =>
                await Submit(new SetSearchTarget(view.Time.Tick, null), () => SetDraftDestination(null)), paper: true);
            if (view.Destinations.FirstOrDefault(destination => destination.Id == destinationId)?.DungeonKnowledge is { } knowledge)
            {
                foreach (var rescue in knowledge.Rescues.Where(rescue => rescue.OriginDepartureTick == searchTarget))
                {
                    string location = knowledge.Rooms.FirstOrDefault(room => room.Id == rescue.WitnessLocation)?.Name
                        ?? "Uncharted location";
                    Note(sheet, $"{NameOf(rescue.PersonId)} · last seen at {location}", true);
                }
            }
            return;
        }
        RowTitle(sheet, "Destination", true);
        foreach (var destination in view.Destinations)
            ButtonFor(sheet, DestinationName(destination.Id), () => Change(() =>
            {
                if (destination.Id != destinationId) SelectDestination(destination.Id, destination.DefaultOrder);
            }), destination.Id == destinationId, paper: true);
        Gap(sheet);
        var selected = view.Destinations.First(destination => destination.Id == destinationId);
        if (selected.Megadungeon is { } regions)
        {
            DrawRegionOrders(sheet, selected, regions);
            return;
        }
        if (selected.Briefings.CanChooseEntry) DrawCastleOrders(sheet, selected);
        else if (!selected.Briefings.Goals.IsEmpty) DrawBriefingChoices(sheet, selected.Briefings);
        else
        {
            RowTitle(sheet, "Objective", true);
            ButtonFor(sheet, "Bring everyone back", () => Change(() => order = ExpeditionOrder.BringEveryoneBack),
                order == ExpeditionOrder.BringEveryoneBack, paper: true);
            if (selected.DefaultOrder == ExpeditionOrder.Explore)
                ButtonFor(sheet, "Explore", () => Change(() => order = ExpeditionOrder.Explore),
                    order == ExpeditionOrder.Explore, paper: true);
        }
        if (selected.DungeonKnowledge is { } map)
        {
            Gap(sheet);
            RowTitle(sheet, "Reported dungeon knowledge", true);
            Note(sheet, $"{map.EntranceName} · {map.Passages.Length} surveyed passages · {map.UnresolvedExits.Length} unresolved exits", true);
            foreach (var find in map.Finds.Where(find => !find.Collected && !find.Spent))
                Note(sheet, $"{find.Name} · reported present", true);
        }
        else if (!selected.KnownTags.IsEmpty)
        {
            Gap(sheet);
            Note(sheet, $"Journal references · {string.Join(", ", selected.KnownTags.Select(tag => Words(tag)))}", true);
        }
    }

    private void DrawRegionOrders(Control sheet, DestinationView selected, MegadungeonView regions)
    {
        DrawRegionEntrance(sheet, regions);
        var defaults = BriefingRow(sheet);
        foreach (var (choice, label) in new[] { (ExpeditionOrder.Explore, "Explore"),
                     (ExpeditionOrder.BringEveryoneBack, "Bring everyone back") })
            ButtonFor(defaults, label, () => Change(() => SelectDestination(selected.Id, choice)),
                draftBriefing == null && order == choice, paper: true).SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var targets = regions.Targets.Where(region => selected.Briefings.Goals.Any(goal =>
            goal.Goal == ExpeditionGoal.RecoverKnownTarget && goal.TargetId == region.Id)).ToArray();
        if (targets.Length > 0) RowTitle(sheet, "Known targets from this entrance", true);
        foreach (var region in targets)
            ButtonFor(sheet, region.Name, () => Change(() =>
            {
                order = ExpeditionOrder.Explore;
                draftBriefing = new ExpeditionBriefing(ExpeditionGoal.RecoverKnownTarget, TargetId: region.Id);
            }), draftBriefing?.TargetId == region.Id, paper: true);
        DrawRegionRoutes(sheet, regions);
    }

    private void DrawManifest(Control details, PartyDraft draft, PartyPreview preview)
    {
        var leaders = SelectedAdventurers().ToArray();
        var support = SelectedRetainers().ToArray();
        string adventurers = leaders.Length == 1 ? "adventurer" : "adventurers";
        string retainers = support.Length == 1 ? "retainer" : "retainers";
        Heading(details, "Manifest", $"{leaders.Length + support.Length} travelling · {leaders.Length} {adventurers} · {support.Length} {retainers}");
        if (!preview.ResearchInterruptions.IsEmpty)
        {
            details.AddChild(Text("Work lost on departure", 20, Gold, true));
            foreach (var loss in preview.ResearchInterruptions)
            {
                string duration = loss.WatchesLost == 1 ? "1 watch" : $"{loss.WatchesLost} watches";
                string cost = loss.SilverAlreadySpent == 0 ? "" : $" · {MoneyText.FromSechser(loss.SilverAlreadySpent)} already spent";
                string work = loss.Subject == "Identify" ? "Identify" : $"Research on {loss.Subject}";
                details.AddChild(Text($"{NameOf(loss.WizardId)} · {work} · {duration} lost{cost}", 18, Cream));
            }
            details.AddChild(new HSeparator());
        }
        RowTitle(details, DestinationName(destinationId!));
        bool castle = destinationId == CastleId && searchTarget == null;
        if (castle) DrawCastlePlan(details, view.Time.Tick + 1, draftBriefing);
        if (preview.Briefing is { } briefing) DrawBriefingSummary(details, destinationId!, briefing);
        else Note(details, Words(order));
        if (preview.Party is not { } party)
        {
            if (view.Roster.Any(h => draft.MemberIds.Contains(h.Person.Id) && !h.Spells.IsEmpty))
                Note(details, "Casting preview unavailable until the party and supplies are valid.");
            return;
        }
        string speed = $"{party.FeetPerTurn} feet per turn";
        Note(details, castle ? speed : $"{speed} · Expected back {Date((int)preview.ExpectedReturnTick)}");
        if (preview.CostKreuzer != 0) Note(details, $"Departure cost · {MoneyText.FromKreuzer(preview.CostKreuzer)}");
        var packed = party.PackedSupplies;
        DrawLightReserve(details, party, packed);
        DrawSupplyTotals(details, packed, preview.SupplyPurchases);
        foreach (var extension in preview.ContractExtensions)
            Note(details, $"{NameOf(extension.MemberId)} · extra week {MoneyText.FromSechser(extension.PriceSechser)}");

        foreach (var group in party.EmployerGroups)
        {
            Gap(details);
            DrawCarrier(details, party.Formation.First(carrier => carrier.Member.Id == group.EmployerId));
            if (group.RetainerIds.IsEmpty) continue;
            var retainersList = Indented(details);
            foreach (string id in group.RetainerIds)
            {
                var carrier = party.Formation.First(candidate => candidate.Member.Id == id);
                Note(retainersList, $"{DisplayName(carrier.Member)} · {HireRole(carrier.Member)}");
                DrawPackedGear(retainersList, carrier);
            }
        }

        foreach (var carrier in party.Formation)
        {
            var hire = view.Roster.First(h => h.Person.Id == carrier.Member.Id);
            if (hire.Spells.IsEmpty && hire.Blessing == null && hire.BlessPoints is not > 0) continue;
            Gap(details);
            details.AddChild(new HSeparator());
            RowTitle(details, $"Casting · {DisplayName(hire.Person)}");
            var spells = session.PreviewSpells(draft, destinationId!, hire.Person.Id);
            DrawSpellStatus(details, hire, spells, paper: false);
        }
    }

    private void DrawLightReserve(Control panel, PreparedParty party, IReadOnlyCollection<SupplyQuantity> packed)
    {
        bool beneath = IsRegionEntrance(destinationId!);
        int reserve = beneath ? party.LightWatches : party.LightTurns;
        string unit = beneath ? (reserve == 1 ? "watch" : "watches") : "turns";
        RowTitle(panel, $"Light from supplies · {reserve} {unit}");

        bool lantern = packed.Any(item => item.SupplyId == "lantern");
        bool oil = packed.Any(item => item.SupplyId == "lamp-oil");
        if (lantern != oil)
            Note(panel, lantern ? "Empty lantern. Pack lamp oil to light it." : "Oil alone gives no light. Pack a lantern to burn it.");
        if (reserve == 0)
            Note(panel, "You can leave without light. Torches need no oil. This reserve excludes spells.");
        else if (packed.Any(item => item.SupplyId == "torch"))
            Note(panel, lantern && oil ? "Torches take over when the oil runs out." : "Torches provide all the packed light.");
    }

    private void DrawCarrier(Control panel, Carrier carrier)
    {
        RowTitle(panel, DisplayName(carrier.Member));
        string equipment = string.Join(", ", carrier.EquippedKit.Select(item => item.Name));
        Note(panel, $"{carrier.Member.Class} · Load {carrier.LoadPoints}");
        if (equipment.Length > 0) Note(panel, equipment);
        DrawPackedGear(panel, carrier);
    }

    private void DrawPackedGear(Control panel, Carrier carrier)
    {
        if (carrier.Armour.Worn is { } worn) Note(panel, $"Wears · {worn.Name}");
        if (carrier.Armour.Target is { } target) Note(panel, $"Readied · {target.Name}");
        var packed = PlaytestEconomy.CountSupplies(carrier.PackedOnly.Select(item => item.Id));
        if (!packed.IsEmpty) Note(panel, $"Carries · {SupplyList(packed)}");
    }

    private string SupplyList(IEnumerable<SupplyQuantity> supplies) => string.Join(" · ",
        supplies.Select(supply => $"{supply.Quantity} × {SupplyName(supply.SupplyId)}"));

    private string SupplyName(string id) => view.Stock.FirstOrDefault(item => item.SupplyId == id)?.Name ??
        PlaytestEconomy.FindSupply(id)?.Name ??
        view.EquipmentSellers.SelectMany(seller => seller.Offers)
            .FirstOrDefault(quote => quote.Equipment.Id == id)?.Equipment.Name ?? Words(id);

    private void DrawSupplyTotals(Control panel, IReadOnlyCollection<SupplyQuantity> packed,
        IReadOnlyCollection<SupplyPurchase> purchases, bool receipt = false)
    {
        if (packed.Count > 0) Note(panel, $"Packed · {SupplyList(packed)}", receipt);
        foreach (var purchase in purchases)
            Note(panel, $"{(receipt ? "Bought" : "Buy")} {purchase.Quantity} × {SupplyName(purchase.SupplyId)} · {MoneyText.FromKreuzer(purchase.CostKreuzer)}", receipt);
        if (purchases.Count > 1) Note(panel, $"Supply cost · {MoneyText.FromKreuzer(purchases.Sum(purchase => purchase.CostKreuzer))}", receipt);
    }

    private void DrawLineup()
    {
        var adventurers = SelectedAdventurers().ToArray();
        const float width = 0.375f;
        const float step = 0.205f;
        for (int i = 0; i < adventurers.Length; i++)
        {
            var person = adventurers[i];
            float leftEdge = (1 - width - (adventurers.Length - 1) * step) / 2 + i * step;
            float topEdge = i % 2 == 0 ? 0.1375f : 0.225f;
            PlaceSprite(center, PortraitFor(person, forExpedition: true), DisplayName(person), leftEdge, topEdge, leftEdge + width, 1f);
        }
    }
}
