using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Godot;
using Tavern.Application;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;
using Tavern.Core.Town;

namespace Tavern.Game;

public partial class TownScreen : Control
{
    private GameSession session = null!;
    private TavernView view = null!;
    private Label clock = null!;
    private Label status = null!;
    private Label draftTitle = null!;
    private Label preview = null!;
    private Button pass = null!;
    private Button recruit = null!;
    private Button confirm = null!;
    private Button cancelSearch = null!;
    private Button search = null!;
    private TabContainer tabs = null!;
    private VBoxContainer roster = null!;
    private VBoxContainer members = null!;
    private VBoxContainer supplies = null!;
    private ItemList departures = null!;
    private RichTextLabel report = null!;

    private readonly HashSet<string> selectedMembers = [];
    private readonly HashSet<string> selectedSupplies = [];
    private int? selectedDeparture;
    private int? searchTarget;
    private bool busy;

    public override void _Ready()
    {
        clock = GetNode<Label>("%Clock");
        status = GetNode<Label>("%Status");
        draftTitle = GetNode<Label>("%DraftTitle");
        preview = GetNode<Label>("%Preview");
        pass = GetNode<Button>("%Pass");
        recruit = GetNode<Button>("%Recruit");
        confirm = GetNode<Button>("%Confirm");
        cancelSearch = GetNode<Button>("%CancelSearch");
        search = GetNode<Button>("%Search");
        tabs = GetNode<TabContainer>("%ExpeditionTabs");
        roster = GetNode<VBoxContainer>("%Roster");
        members = GetNode<VBoxContainer>("%Members");
        supplies = GetNode<VBoxContainer>("%Supplies");
        departures = GetNode<ItemList>("%Departures");
        report = GetNode<RichTextLabel>("%Report");

        bool rescueFixture = OS.GetCmdlineUserArgs().Contains("--rescue-fixture");
        session = rescueFixture
            ? GameSession.New(seed: 1555, quarrySurrender: new QuarrySurrender(6))
            : GameSession.New();
        view = session.GetView();
        if (rescueFixture) status.Text = "Quarry search fixture";

        pass.Pressed += async () => await SubmitAsync(new Pass(view.Time.Tick));
        recruit.Pressed += async () => await SubmitAsync(view.Recruitment == RecruitmentPhase.Bargaining
            ? new FinishRecruitment(view.Time.Tick)
            : new StartRecruitment(view.Time.Tick));
        confirm.Pressed += async () => await SubmitAsync(DraftCommand(Draft()));
        cancelSearch.Pressed += () =>
        {
            searchTarget = null;
            RenderDraftPreview();
        };
        departures.ItemSelected += index =>
        {
            selectedDeparture = view.Library[(int)index].DepartureTick;
            RenderReport();
        };
        search.Pressed += () =>
        {
            searchTarget = selectedDeparture;
            RenderDraftPreview();
            tabs.CurrentTab = 0;
            cancelSearch.CallDeferred(Control.MethodName.GrabFocus);
        };

        Render();
        recruit.GrabFocus();
    }

    private PartyDraft Draft() => new(
        [.. view.Roster.Select(hire => hire.Person.Id).Where(selectedMembers.Contains)],
        [.. view.Stock.Select(item => item.Id).Where(selectedSupplies.Contains)]);

    private TownCommand DraftCommand(PartyDraft draft) => searchTarget is int departure
        ? new SearchExpedition(view.Time.Tick, departure, draft)
        : new Dispatch(view.Time.Tick, draft);

    private async Task SubmitAsync(TownCommand command)
    {
        if (busy) return;
        busy = true;
        pass.Disabled = true;
        recruit.Disabled = true;
        confirm.Disabled = true;
        cancelSearch.Disabled = true;
        search.Disabled = true;

        try
        {
            var result = await session.CommitAsync(command);
            if (!IsInsideTree()) return;

            var newlyOverdue = result.View.SearchableDepartures.Except(view.SearchableDepartures).ToArray();
            view = result.View;
            if (result.Outcome == TownOutcome.Dispatched)
            {
                selectedMembers.Clear();
                selectedSupplies.Clear();
                searchTarget = null;
                selectedDeparture = view.Library.Last().DepartureTick;
                tabs.CurrentTab = 1;
            }

            status.Text = result.Error ?? DescribeOutcome(result.Outcome, command);
            if (!result.Arrivals.IsEmpty)
            {
                selectedDeparture = result.Arrivals[0].DepartureTick;
                tabs.CurrentTab = 1;
                status.Text = $"Returned to town · {People(result.Arrivals.SelectMany(arrival => arrival.MemberIds))}";
            }
            else if (result.Outcome == TownOutcome.Passed && newlyOverdue.Length > 0)
            {
                status.Text = $"Overdue departures · {string.Join(", ", newlyOverdue)}. See the Library.";
            }
        }
        catch (IOException error)
        {
            if (IsInsideTree()) status.Text = error.Message;
        }
        finally
        {
            busy = false;
            if (IsInsideTree()) Render();
        }
    }

    private string DescribeOutcome(TownOutcome outcome, TownCommand command) => outcome switch
    {
        TownOutcome.SearchStarted => "Bargain with the available applicants before finishing recruitment.",
        TownOutcome.SearchFinished => "Recruitment finished.",
        TownOutcome.Hired when command is Offer offer => $"{PersonName(offer.ApplicantId)} accepted the offer.",
        TownOutcome.Refused when command is Offer => "The applicant refused the offer.",
        TownOutcome.Dispatched when command is SearchExpedition => "The search party departed.",
        TownOutcome.Dispatched => "The quarry expedition departed.",
        _ => ""
    };

    private void Render()
    {
        clock.Text = $"{Date(view.Time.Tick)}   ·   Treasury {view.TreasurySilver} silver";
        bool bargaining = view.Recruitment == RecruitmentPhase.Bargaining;
        pass.Disabled = bargaining;
        recruit.Disabled = false;
        recruit.Text = bargaining ? "Finish recruitment" : "Recruit adventurers";
        cancelSearch.Disabled = false;
        RenderRoster(bargaining);
        RenderDraftChoices();
        RenderDraftPreview();
        RenderDepartures();
    }

    private void RenderRoster(bool bargaining)
    {
        Clear(roster);
        if (bargaining)
        {
            AddLabel(roster, "Applicants", 19);
            foreach (var applicant in view.Applicants)
            {
                AddLabel(roster, $"{applicant.Person.Name} · {applicant.Person.Class}");
                if (applicant.LastRefusedTerms is OfferTerms refused)
                    AddLabel(roster, $"Last refused offer · {refused}", 14);

                var offers = new HBoxContainer();
                roster.AddChild(offers);
                foreach (var terms in new[] { OfferTerms.Standard, OfferTerms.Improved })
                {
                    var offer = new Button { Text = terms.ToString(), SizeFlagsHorizontal = SizeFlags.ExpandFill };
                    offer.Pressed += async () =>
                        await SubmitAsync(new Offer(view.Time.Tick, applicant.Person.Id, terms));
                    offers.AddChild(offer);
                }
            }
            roster.AddChild(new HSeparator());
        }

        if (view.Roster.IsEmpty) AddLabel(roster, "No adventurers hired.");
        foreach (var hire in view.Roster)
        {
            AddLabel(roster, DisplayName(hire.Person), 18);
            string condition = hire.Condition == null ? "" : $" · {Health(hire.Condition)}";
            AddLabel(roster, $"{Words(hire.Status.ToString())}{condition}", 14);
        }
    }

    private void RenderDraftChoices()
    {
        Clear(members);
        Clear(supplies);
        AddLabel(members, "Adventurers", 18);
        AddLabel(supplies, "Supplies", 18);

        var available = view.Roster.Where(hire => hire.Status == Whereabouts.InTown).ToArray();
        selectedMembers.IntersectWith(available.Select(hire => hire.Person.Id));
        selectedSupplies.IntersectWith(view.Stock.Select(item => item.Id));
        if (available.Length == 0) AddLabel(members, "No adventurers in town.");
        if (view.Stock.IsEmpty) AddLabel(supplies, "No supplies in stock.");
        foreach (var hire in available)
            AddDraftChoice(members, hire.Person.Id, DisplayName(hire.Person), selectedMembers);
        foreach (var item in view.Stock)
            AddDraftChoice(supplies, item.Id, item.Name, selectedSupplies);
    }

    private void AddDraftChoice(VBoxContainer container, string id, string label, HashSet<string> choices)
    {
        var option = new CheckBox { Text = label, ButtonPressed = choices.Contains(id) };
        option.Toggled += selected =>
        {
            if (selected) choices.Add(id);
            else choices.Remove(id);
            RenderDraftPreview();
        };
        container.AddChild(option);
    }

    private void RenderDraftPreview()
    {
        draftTitle.Text = searchTarget is int target
            ? $"Search for departure {target}"
            : "Expedition to the old quarry";
        cancelSearch.Visible = searchTarget.HasValue;
        confirm.Text = searchTarget.HasValue ? "Confirm search" : "Confirm dispatch";

        var draft = Draft();
        var partyPreview = session.PreviewParty(draft);
        string? error = session.Validate(DraftCommand(draft));
        confirm.Disabled = busy || error != null || partyPreview.Party == null;
        var detail = new StringBuilder();
        if (partyPreview.Party is { } party)
        {
            detail.AppendLine($"Formation · {party.FeetPerTurn} feet per turn");
            foreach (var carrier in party.Formation)
            {
                string gear = string.Join(", ", carrier.Member.Equipped.Concat(carrier.Supplies).Select(item => item.Name));
                detail.AppendLine($"{DisplayName(carrier.Member)} · load {carrier.LoadPoints} · {gear}");
            }
            foreach (var interruption in partyPreview.ResearchInterruptions)
            {
                detail.AppendLine($"{PersonName(interruption.WizardId)} would interrupt {interruption.Subject}, "
                    + $"losing {interruption.WatchesLost} watches of work. Silver paid · {interruption.SilverAlreadySpent}.");
            }
        }
        if (error != null) detail.AppendLine(error);
        else if (partyPreview.Error != null) detail.AppendLine(partyPreview.Error);
        preview.Text = detail.ToString().TrimEnd();
    }

    private void RenderDepartures()
    {
        departures.Clear();
        for (int i = 0; i < view.Library.Length; i++)
        {
            int departure = view.Library[i].DepartureTick;
            string overdue = view.SearchableDepartures.Contains(departure) ? " · Overdue" : "";
            departures.AddItem($"Departure {departure}{overdue}");
            if (departure == selectedDeparture) departures.Select(i);
        }
        RenderReport();
    }

    private void RenderReport()
    {
        var entry = view.Library.FirstOrDefault(e => e.DepartureTick == selectedDeparture);
        bool overdue = entry != null && view.SearchableDepartures.Contains(entry.DepartureTick);
        search.Disabled = busy || !overdue;
        report.Clear();
        if (entry == null)
        {
            report.AddText(view.Library.IsEmpty ? "No expeditions have departed." : "Select a departure to read its accounts.");
            return;
        }

        ReportHeading($"Departure {entry.DepartureTick} · {Words(entry.Destination)}");
        report.AddText($"{Date(entry.DepartureTick)}\nParty · {People(entry.Roster)}\nOrders · {Words(entry.Order.ToString())}\n");
        if (overdue) report.AddText("Overdue · Some members have yet to return.\n");
        if (!entry.Disappeared.IsEmpty) report.AddText($"Disappeared · {People(entry.Disappeared)}\n");
        if (entry.Reports.IsEmpty) report.AddText("No account has reached the tavern.\n");

        foreach (var account in entry.Reports)
        {
            report.AddText("\n");
            if (account.JournalDelivery is { } journal)
            {
                ReportHeading($"Recovered journal · {Date(account.ReturnTick)}");
                report.AddText($"Last bearer · {PersonName(journal.BearerId)}\n"
                    + $"Finder · {PersonName(journal.FinderId)}, departure {journal.FinderDepartureTick}\n");
            }
            else
            {
                ReportHeading($"{(account.SideReport ? "Side account" : "Main account")} · {Date(account.ReturnTick)}");
                foreach (var traveller in account.Returned)
                    report.AddText($"Returned · {PersonName(traveller.Id)} · {Health(traveller.Health)}\n");
                if (!account.Missing.IsEmpty)
                    report.AddText($"Missing at return · {People(account.Missing)}\n");
                foreach (var award in account.Settlement.Awards)
                    report.AddText($"{PersonName(award.Id)} · {award.Silver} silver · {award.TreasureXp} treasure XP · {award.CombatXp} combat XP\n");
                report.AddText($"Tavern proceeds · {account.Settlement.TavernSilver} silver\n");
                if (!account.Settlement.CommonProperty.IsEmpty)
                    report.AddText($"Recovered property · {string.Join(", ", account.Settlement.CommonProperty.Select(item => Words(item.Id)))}\n");
            }
            foreach (var observation in account.Log)
                report.AddText(ObservationText(observation) + "\n");
        }
        report.ScrollToLine(0);
    }

    private void ReportHeading(string text)
    {
        report.PushColor(new Color(0.957f, 0.792f, 0.529f));
        report.PushFontSize(19);
        report.AddText(text + "\n");
        report.Pop();
        report.Pop();
    }

    private string ObservationText(Observation observation)
    {
        var parts = new List<string> { $"Tick {observation.Tick}", Words(observation.Action) };
        if (observation.Actor is string actor) parts.Add(PersonName(actor));
        if (observation.Subject is string subject) parts.Add(PersonName(subject));
        parts.Add(Words(observation.Location));
        if (observation.Value is int value) parts.Add(value.ToString());
        return string.Join(" · ", parts);
    }

    private string People(IEnumerable<string> ids) => string.Join(", ", ids.Select(PersonName));

    private string PersonName(string id) =>
        view.Roster.FirstOrDefault(hire => hire.Person.Id == id)?.Person is { } person ? DisplayName(person) : id;

    private static string DisplayName(Adventurer person) =>
        person.Id.Contains('@') ? $"{person.Name} ({person.Id})" : person.Name;

    private static string Health(Condition condition) =>
        $"{condition.Stamina}/{condition.MaxStamina} Stamina, {condition.Wounds}/{condition.MaxWounds} Wounds";

    private static string Date(int tick)
    {
        var time = new TownClock(tick);
        return $"Day {time.DayIndex + 1}, {time.Watch} · tick {tick}";
    }

    private static string Words(string value) =>
        Regex.Replace(value.Replace('-', ' '), "(?<=[a-z])(?=[A-Z])", " ");

    private static void AddLabel(Container container, string text, int size = 16)
    {
        var label = new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        label.AddThemeFontSizeOverride("font_size", size);
        container.AddChild(label);
    }

    private static void Clear(Container container)
    {
        foreach (var child in container.GetChildren())
        {
            container.RemoveChild(child);
            child.QueueFree();
        }
    }
}
