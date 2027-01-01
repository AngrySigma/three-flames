using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Tavern.Application;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;
using Tavern.Core.Town;

namespace Tavern.Game;

public partial class TownScreen : Control
{
    private enum Place { City, Tavern, Memorial }
    private enum Room { Hall, Rooms, Armory, Journal, Conversations, Library, Rumours, Retainers }
    private enum DraftPage { Party, Supplies, Orders }

    private GameSession session = null!;
    private TavernView view = null!;
    private Place place;
    private Room room;
    private CitySite? selectedSite;
    private bool siteBusiness;
    private string marketSearch = "";
    private RathausVisitAction? pendingRathausAction;
    private Adventurer? examinedPerson;
    private string? offerEmployer;
    private StoreInspection? examinedItem;
    private int? examinedDeparture;
    private string? journalDestination;
    private bool ReadingLibrary => room is Room.Library or Room.Journal or Room.Conversations or Room.Rumours;
    private MemorialEntry? examinedMemorial;
    private bool readingMemorialAccount;
    private string? examinedLocation;
    private Dialogue? dialogue;
    private int dialogueLine;
    private bool showReview;
    private DraftPage draftPage;
    private int? searchTarget;
    private string? destinationId;
    private ExpeditionOrder order;
    private ExpeditionBriefing? draftBriefing;
    private string? status;
    private bool busy;
    private bool reviewCast;
    private bool desktopLaunch;

    private readonly HashSet<string> draftMembers = [];
    private readonly HashSet<string> draftSupplies = [];
    private readonly Dictionary<string, int> draftQuantities = [];

    public override async void _Ready()
    {
        string[] args = OS.GetCmdlineUserArgs();
        desktopLaunch = args.Length == 0;
        if (desktop == null) RestoreAudioLevels();
        if (desktopLaunch)
        {
            GetTree().AutoAcceptQuit = false;
            GetWindow().CloseRequested += QuitDesktop;
            if (desktop == null)
            {
                Full(this, Illustration("tavern", cover: true));
                StartTitleMusic();
                ShowMenu();
                return;
            }
        }
        BuildShell();
        reviewCast = args.Contains("--layout-fixture");
        try
        {
            string? loadPath = LaunchOption(args, "--load");
            string? savePath = LaunchOption(args, "--save");
            string? contentPath = LaunchOption(args, "--content");
            string? seedChoice = LaunchOption(args, "--seed");
            string? roadProfile = LaunchOption(args, "--road-profile");
            bool newsPreview = args.Contains("--world-news-preview");
            ulong seed = seedChoice == null ? 4 : ulong.Parse(seedChoice, CultureInfo.InvariantCulture);
            string? mapReviewPath = LaunchOption(args, "--regional-map-review");
            if (mapReviewPath != null) regionalMapReview = ReadMapReview(mapReviewPath);
            if (loadPath != null && (savePath != null || contentPath != null || seedChoice != null || roadProfile != null || newsPreview))
                throw new ArgumentException("Use --load on its own to resume a town.");
            if (newsPreview && (reviewCast || contentPath != null || roadProfile != null))
                throw new ArgumentException("Use --world-news-preview with the standard campaign start.");
            if (roadProfile != null && (contentPath != null || reviewCast))
                throw new ArgumentException("Use --road-profile with the standard campaign start.");
            if (savePath != null && System.IO.File.Exists(savePath))
                throw new ArgumentException("This save already exists. Use --load to resume it or choose a new --save path.");

            if (loadPath != null) session = GameSession.Load(loadPath);
            else if (newsPreview) session = GameSession.NewWorldNewsPreview(savePath, seed);
            else if (contentPath != null) session = GameSession.NewWithContent(contentPath, savePath, seed);
            else if (reviewCast) session = GameSession.New(savePath, seed: seedChoice == null ? 5UL : seed, firstPlayable: true);
            else if (desktop == null) session = GameSession.NewBundledCampaign(savePath, seed, roadProfile);
            view = session.GetView();

            if (reviewCast && loadPath == null)
            {
                await session.CommitAsync(new StartRecruitment(view.Time.Tick));
                foreach (string id in new[] { "fighter", "scholar", "specialist", "cleric", "linkboy" })
                    await session.CommitAsync(new Offer(view.Time.Tick, id, OfferTerms.Improved)
                    {
                        EmployerId = id == "linkboy" ? "cleric" : null
                    });
                view = (await session.CommitAsync(new FinishRecruitment(view.Time.Tick))).View;
            }

            if (view.Activity is TownActivity.Recruitment or TownActivity.ExpeditionPreparation)
                place = Place.Tavern;
            if (view.Activity == TownActivity.ExpeditionPreparation)
                SetDraftDestination(view.PreparingSearchFor);
            StartMusic();
            PrepareWatchEffects();
            RenderTown();
        }
        catch (Exception exception)
        {
            GD.PushError(exception.Message);
            var sheet = OpenDecision("Unable to open the town", null, "ink");
            sheet.AddChild(Text(exception.Message, 20, Ink));
            ButtonFor(sheet, "Close game", () => GetTree().Quit(), paper: true).GrabFocus();
        }
    }

    public override void _ExitTree()
    {
        if (desktopLaunch)
        {
            GetWindow().CloseRequested -= QuitDesktop;
            GetTree().AutoAcceptQuit = true;
        }
        desktop?.Dispose();
    }

    private static string? LaunchOption(string[] args, string name)
    {
        int position = Array.IndexOf(args, name);
        if (position < 0) return null;
        if (position == args.Length - 1 || args[position + 1].StartsWith("--", StringComparison.Ordinal))
            throw new ArgumentException($"Supply a value after {name}.");
        return args[position + 1];
    }

    private bool InTown => view.Activity == TownActivity.Town;

    private async Task Submit(TownCommand command, Action? after = null)
    {
        if (busy || pendingScenes.Count > 0) return;

        busy = true;
        try
        {
            var latest = view.Notices.FirstOrDefault(item => !item.Pending)?.Id;
            var result = await session.CommitAsync(command);
            // The watch animation still displays the old view for longer than a full fade.
            if (result.Committed && result.View.Activity != view.Activity)
                UpdateExpeditionMusic(result.View.Activity, result.Outcome == TownOutcome.Dispatched);
            if (result.Committed && result.View.Time.Tick > view.Time.Tick)
            {
                await AnimateWatch(command, result.View.Time);
                highlightEarnings = view.InnEarningsDueKreuzer != result.View.InnEarningsDueKreuzer;
            }
            view = result.View;
            if (!result.Committed && result.Confirmation is { } warning)
            {
                AskForConfirmation(command, warning, after);
                return;
            }
            status = result.Error ?? result.Outcome switch
            {
                TownOutcome.Hired when command is AnswerIntroduction accepted => $"{NameOf(accepted.Id)} joined the company.",
                TownOutcome.RetainerAssigned => "Retainer assigned.",
                TownOutcome.VisitFinished when result.RathausVisit is { } visit => RathausVisitNotice(visit),
                _ => null
            };
            if (result.Committed)
            {
                var minor = view.Notices.Where(item => !item.Pending).TakeWhile(item => item.Id != latest)
                    .FirstOrDefault(item => !item.Important);
                status ??= minor?.Title;
                foreach (var scene in result.Scenes) pendingScenes.Enqueue(scene);
                after?.Invoke();
            }
        }
        catch (Exception exception)
        {
            GD.PushError(exception.ToString());
            status = "The action could not be completed.";
        }
        finally
        {
            // A payment confirmation retains the same question and the original command.
            if (replyPreview != null && decisionOverlay == null) FinishReply();
            busy = false;
            RenderTown();
            highlightEarnings = false;
        }
    }

    // Consume presses and releases before Godot routes them to controls, shortcuts
    // or the focused button. Never queue another action behind a pending commit.
    public override void _Input(InputEvent input)
    {
        if (busy) GetViewport().SetInputAsHandled();
    }

    private void Navigate(Place next, Room nextRoom = Room.Hall, CitySite? inspectSite = null)
    {
        if (!InTown) return;
        ResetHiring();
        place = next;
        room = nextRoom;
        selectedSite = inspectSite;
        ResetVisit();
        CloseInspection();
        RenderTown();
    }

    private void ChooseSite(CitySite site)
    {
        if (!InTown) return;
        if (site.Id == "tavern") Navigate(Place.Tavern);
        else if (site.Id == "graveyard") Navigate(Place.Memorial);
        else
        {
            if (selectedSite?.Id != site.Id) ResetMarket();
            selectedSite = site;
            RenderTown();
        }
    }

    private void ChooseRoom(Room nextRoom)
    {
        ResetHiring();
        room = nextRoom;
        if (nextRoom is not (Room.Journal or Room.Conversations)) CloseInspection();
        RenderTown();
    }

    private void OpenJournal(string? destination = null, int? departure = null)
    {
        CloseInspection();
        journalDestination = destination;
        examinedDeparture = departure;
        ChooseRoom(Room.Journal);
    }

    private void BackToLibrary(string? destination) => Change(() =>
    {
        CloseInspection();
        room = Room.Library;
        if (destination != null) SelectLibraryLocation(destination);
    });

    private void CloseInspection()
    {
        examinedPerson = null;
        offerEmployer = null;
        examinedItem = null;
        examinedDeparture = null;
        journalDestination = null;
        examinedMemorial = null;
        readingMemorialAccount = false;
        examinedLocation = null;
        examinedDungeonRoom = null;
        regionalMapOpen = false;
        dialogue = null;
    }

    private void Change(Action change)
    {
        if (busy) return;
        change();
        RenderTown();
    }

    private Task OpenDraft(int? target = null, string? destination = null) =>
        Submit(new StartExpeditionPreparation(view.Time.Tick, target), () =>
        {
            ResetDraft();
            // A cancelled search returns to the same entry or map.
            if (!ReadingLibrary) CloseInspection();
            SetDraftDestination(view.PreparingSearchFor, destination);
        });

    private void SetDraftDestination(int? target, string? preferred = null)
    {
        searchTarget = target;
        var search = view.Library.FirstOrDefault(entry => entry.DepartureTick == target);
        var defaultDestination = view.Destinations.FirstOrDefault(site => site.Id == preferred)
            ?? view.Destinations.First();
        SelectDestination(search?.Destination ?? defaultDestination.Id,
            search == null ? defaultDestination.DefaultOrder : ExpeditionOrder.BringEveryoneBack);
    }

    private void SelectDestination(string id, ExpeditionOrder defaultOrder)
    {
        destinationId = id;
        order = defaultOrder;
        draftBriefing = null;
    }

    private void ResetDraft()
    {
        draftMembers.Clear();
        draftSupplies.Clear();
        draftQuantities.Clear();
        collapsedSupplySections.Clear();
        draftSupplySearch = "";
        draftBriefing = null;
        showReview = false;
        searchTarget = null;
        draftPage = DraftPage.Party;
    }

    private void FinishDraft()
    {
        bool wasReview = showReview;
        ResetDraft();
        if (!wasReview) return;
        CloseInspection();
        room = Room.Journal;
        examinedDeparture = view.Library.LastOrDefault()?.DepartureTick;
    }

    private PartyDraft Draft() => new(
        view.Roster.Select(hire => hire.Person.Id).Where(draftMembers.Contains).ToImmutableArray(),
        draftSupplies.ToImmutableArray())
    {
        StockOnly = true,
        SupplyQuantities = view.MarketSupplies.Where(offer => draftQuantities.ContainsKey(offer.SupplyId))
            .Select(offer => new SupplyQuantity(offer.SupplyId, draftQuantities[offer.SupplyId])).ToImmutableArray()
    };

    private TownCommand DepartureCommand() => searchTarget is int departure
        ? new SearchExpedition(view.Time.Tick, departure, Draft())
        : new Dispatch(view.Time.Tick, Draft(), destinationId!, draftBriefing == null ? order : ExpeditionOrder.Explore)
            { Briefing = draftBriefing };

    private IEnumerable<Adventurer> SelectedAdventurers() => view.Roster.Select(hire => hire.Person)
        .Where(person => draftMembers.Contains(person.Id) && !Retainers.IsRetainer(person));

    private IEnumerable<Adventurer> SelectedRetainers() => view.Roster.Select(hire => hire.Person)
        .Where(person => draftMembers.Contains(person.Id) && Retainers.IsRetainer(person));

    private void ToggleMember(Adventurer person)
    {
        Change(() =>
        {
            if (draftMembers.Remove(person.Id))
            {
                foreach (var retainer in view.Roster.Where(hire => hire.EmployerId == person.Id))
                    draftMembers.Remove(retainer.Person.Id);
            }
            else draftMembers.Add(person.Id);
        });
    }

    private void OpenDialogue(Dialogue conversation)
    {
        dialogue = conversation;
        dialogueLine = 0;
        RenderTown();
    }

    private void CloseSheet()
    {
        if (readingMemorialAccount) readingMemorialAccount = false;
        else if (room == Room.Journal) examinedDeparture = null;
        else CloseInspection();
    }

    private void NextDialogueLine() => Change(() =>
    {
        dialogueLine++;
        if (dialogueLine >= dialogue!.Lines.Length) dialogue = null;
    });

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.F11 })
        {
            var window = GetWindow();
            window.Mode = window.Mode is Window.ModeEnum.Fullscreen or Window.ModeEnum.ExclusiveFullscreen
                ? Window.ModeEnum.Windowed : Window.ModeEnum.Fullscreen;
            GetViewport().SetInputAsHandled();
            return;
        }
        if (@event is not InputEventKey { Pressed: true, Echo: false } key || busy) return;
        if (menuBody != null)
        {
            if (key.Keycode == Key.Escape) menuBack?.Invoke();
            GetViewport().SetInputAsHandled();
            return;
        }
        if (view == null) return;
        if (decisionOverlay != null)
        {
            if (key.Keycode == Key.Escape && canCancelDecision) CancelDecision();
            GetViewport().SetInputAsHandled();
            return;
        }
        if (replyPreview != null)
        {
            if (key.Keycode == Key.Escape) CancelReply();
            GetViewport().SetInputAsHandled();
            return;
        }
        if (view.Visitor != null || pendingScenes.Count > 0 || view.BlockingNotice != null) return;
        if (key.Keycode == Key.N || key.Keycode == Key.Escape && noticesOverlay != null)
        {
            ToggleNotices();
            GetViewport().SetInputAsHandled();
            return;
        }
        if (noticesOverlay != null) return;
        if (view.GameOverReason != null || !view.ContractsDue.IsEmpty)
        {
            if (desktop != null && key.Keycode == Key.Escape)
            {
                ShowMenu();
                GetViewport().SetInputAsHandled();
            }
            return;
        }
        if (InTown && place == Place.City && dialogue == null && view.ActiveTownVisit == null &&
            (key.Keycode == Key.M || key.Keycode == Key.Escape && townMapOverlay != null))
        {
            if (townMapOverlay == null) OpenTownMap();
            else CloseTownMap();
            GetViewport().SetInputAsHandled();
            return;
        }
        if (key.Keycode != Key.Escape) return;
        if (dialogue != null) Change(() => dialogue = null);
        else if (selectedMarketItem != null) Change(() => selectedMarketItem = null);
        else if (smithyType != null) Change(ResetMarket);
        else if (showReview) Change(() => showReview = false);
        else if (RegionalMapVisible) Change(() => regionalMapOpen = false);
        else if (place == Place.Tavern && InTown && room == Room.Rumours) BackToLibrary(rumourDestination);
        else if (place == Place.Tavern && InTown && room == Room.Conversations) ChooseRoom(Room.Journal);
        else if (place == Place.Tavern && InTown && room == Room.Journal && examinedDeparture == null)
            BackToLibrary(journalDestination);
        else if (examinedPerson != null || examinedItem != null || examinedMemorial != null ||
            InTown && (examinedDeparture != null || examinedLocation != null)) Change(CloseSheet);
        else if (place == Place.Tavern && InTown && room == Room.Retainers) ChooseRoom(Room.Hall);
        else if (desktop != null && selectedSite == null) ShowMenu();
        else if (place != Place.City && InTown) Navigate(Place.City);
        else if (selectedSite != null && place == Place.City && InTown) Change(() => selectedSite = null);
        else return;
        GetViewport().SetInputAsHandled();
    }

    private static string Date(int tick)
    {
        var clock = new TownClock(tick);
        return $"Day {clock.DayIndex + 1} · {clock.Watch}";
    }

    private static string Words(Enum value) => Words(value.ToString());

    private static string Words(string value) =>
        string.Concat(value.Replace('-', ' ').Select((character, index) =>
            char.IsUpper(character) && index > 0 && char.IsLower(value[index - 1]) ? $" {character}" : character.ToString()));

    private string? KnownName(string? id) =>
        reviewCast && view.Roster.FirstOrDefault(hire => hire.Person.Id == id) is { } hire
            ? DisplayName(hire.Person) : view.HireName(id);

    private string NameOf(string id) => KnownName(id) ?? Words(id);

    private string DisplayName(Adventurer person) =>
        reviewCast && FixturePersona(person) is { } fixture ? fixture.Name : person.Name;
}
