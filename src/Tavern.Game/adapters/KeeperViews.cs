using System;
using System.Linq;
using Godot;
using Tavern.Application;
using Tavern.Core.Town;

namespace Tavern.Game;

public partial class TownScreen
{
    private Button noticesButton = null!;
    private Button? mapLetter;
    private Texture2D sealedLetter = null!;
    private Texture2D openLetter = null!;
    private Control? noticesOverlay;
    private Control? decisionOverlay;
    private bool canCancelDecision;
    private Control? priorFocus;

    private Button NoticeLetter()
    {
        sealedLetter ??= GD.Load<Texture2D>("res://art/town/chrome/joinery/notice-new.png");
        openLetter ??= GD.Load<Texture2D>("res://art/town/chrome/joinery/notice-read.png");
        var letter = new Button
        {
            Name = "NoticeLetter", Flat = true, ExpandIcon = true, IconAlignment = HorizontalAlignment.Right,
            TextureFilter = TextureFilterEnum.LinearWithMipmaps, MouseDefaultCursorShape = CursorShape.PointingHand
        };
        var bare = new StyleBoxEmpty();
        foreach (var state in new[] { "normal", "hover", "pressed", "hover_pressed", "focus", "disabled" })
            letter.AddThemeStyleboxOverride(state, bare);
        letter.AddThemeColorOverride("icon_hover_color", new Color(1.25f, 1.2f, 1.1f));
        letter.AddThemeColorOverride("icon_focus_color", new Color(1.35f, 1.2f, 0.75f));
        letter.AddThemeColorOverride("icon_pressed_color", new Color(0.7f, 0.65f, 0.6f));
        letter.Pressed += ToggleNotices;
        return letter;
    }

    private void RefreshNotices()
    {
        var pending = view.Notices.FirstOrDefault(item => item.Pending);
        var unread = view.UnreadNotices;
        var first = unread.FirstOrDefault(item => item.Important) ?? unread.FirstOrDefault();
        string action = noticesOverlay == null ? "Notices" : "Close notices";
        string summary = $"{action} · N · {unread.Length} unread";
        if (pending != null) summary += $"\nDue · {pending.Title}\n{pending.Text}";
        if (first != null) summary += "\n" + (IsInnNotice(first) ? first.Title : first.Text);
        void UpdateLetter(Button letter)
        {
            letter.Icon = unread.IsEmpty && pending == null ? openLetter : sealedLetter;
            letter.AccessibilityName = action;
            letter.AccessibilityDescription = letter.TooltipText = summary;
        }
        UpdateLetter(noticesButton);
        if (mapLetter != null) UpdateLetter(mapLetter);
        notice.Text = status ?? "";
        notice.Visible = notice.Text.Length > 0;
    }

    // Hide the current controls so keyboard focus cannot reach them. Keeping them
    // in the tree also preserves scroll positions and the uncommitted draft.
    private VBoxContainer OpenKeeperSheet(Control previous, out Control overlay)
    {
        previous.Hide();
        overlay = new Control { ZIndex = ReadoutLayer + 1 };
        AnchorBetween(this, overlay, 0.27f, 0.14f, 0.73f, 0.92f);
        Surface(overlay, Paper, false);
        return Flow(overlay, 31);
    }

    private void CloseKeeperSheet(ref Control? overlay, Control previous)
    {
        if (overlay == null) return;
        RemoveChild(overlay);
        overlay.QueueFree();
        overlay = null;
        previous.Show();
    }

    private async void ToggleNotices()
    {
        if (busy || view == null || decisionOverlay != null) return;
        var previous = townMapOverlay ?? dialogueOverlay ?? townChrome;
        if (noticesOverlay != null)
        {
            CloseKeeperSheet(ref noticesOverlay, previous);
            RefreshNotices();
            return;
        }

        var sheet = OpenKeeperSheet(previous, out noticesOverlay);
        ButtonFor(sheet, "‹  Close notices", ToggleNotices, paper: true).GrabFocus();
        Heading(sheet, "Keeper’s notices", "Most recent first · Reading costs no time.", paper: true);
        if (!view.DailyAccounts.IsEmpty)
            ButtonFor(sheet, "Daily accounts", () => ShowDailyAccount(view.DailyAccounts[0]), paper: true);
        if (view.Notices.IsEmpty) Note(sheet, "No notices yet.", paper: true);
        foreach (var item in view.Notices)
        {
            string label = item.Pending ? "Current" : item.Important ? "Important" : "";
            Note(sheet, label.Length == 0 ? Date(item.Tick) : $"{Date(item.Tick)} · {label}", paper: true);
            RowTitle(sheet, item.Title, paper: true);
            sheet.AddChild(Text(item.Text, 18, Ink));
            sheet.AddChild(new HSeparator());
        }
        if (!view.UnreadNotices.IsEmpty && view.Notices.FirstOrDefault(n => !n.Pending)?.Id is string newest)
        {
            busy = true;
            try { view = await session.ReadNoticesThroughAsync(newest); }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
            {
                status = "Could not save reading position. " + ex.Message;
            }
            finally { busy = false; }
        }
        RefreshNotices();
    }

    private VBoxContainer OpenDecisionCard(int width)
    {
        // Keep the town visible, including any unfinished draft. Only the card
        // accepts pointer, keyboard focus and controller navigation.
        priorFocus = GetViewport().GuiGetFocusOwner();
        FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Disabled;
        MouseBehaviorRecursive = MouseBehaviorRecursiveEnum.Disabled;
        decisionOverlay = new ColorRect
        {
            Color = new Color("#130c08ac"), ZIndex = ReadoutLayer + 2,
            MouseFilter = MouseFilterEnum.Stop, MouseForcePassScrollEvents = false,
            FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Enabled,
            MouseBehaviorRecursive = MouseBehaviorRecursiveEnum.Enabled
        };
        Full(this, decisionOverlay);
        var centerCard = new CenterContainer();
        Full(decisionOverlay, centerCard);
        var card = new PanelContainer { CustomMinimumSize = new Vector2(width, 0) };
        card.AddThemeStyleboxOverride("panel", Frame(Wood, Gold, 2, 6));
        centerCard.AddChild(card);
        Surface(card, Paper, false);
        var margin = new MarginContainer();
        Insets(margin, 24, 16, 24, 22);
        card.AddChild(margin);
        var sheet = Column(12);
        margin.AddChild(sheet);
        return sheet;
    }

    private VBoxContainer OpenDecision(string title, string? detail, string icon)
    {
        var sheet = OpenDecisionCard(640);
        Heading(sheet, title, detail, paper: true, icon: ItemIcon(icon, 80));
        return DecisionBody(sheet, 510, out _);
    }

    private static VBoxContainer DecisionBody(VBoxContainer sheet, int maxHeight, out ScrollContainer viewport)
    {
        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true
        };
        sheet.AddChild(scroll);
        viewport = scroll;
        var body = ScrollBody(scroll, 12);
        body.Resized += () => scroll.CustomMinimumSize = new Vector2(0, Mathf.Min(body.Size.Y, maxHeight));
        return body;
    }

    private void CloseDecision()
    {
        if (decisionOverlay == null) return;
        RemoveChild(decisionOverlay);
        decisionOverlay.QueueFree();
        decisionOverlay = null;
        noticeMusic = null;
        canCancelDecision = false;
        FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Inherited;
        MouseBehaviorRecursive = MouseBehaviorRecursiveEnum.Inherited;
        if (IsInstanceValid(priorFocus) && priorFocus!.IsVisibleInTree()) priorFocus.GrabFocus();
        priorFocus = null;
    }

    private sealed record NewsPresentation(string Illustration, Cue? Music = null);

    private static NewsPresentation? WorldNews(KeeperNotice item) => item.Id.Split(':') switch
    {
        [_, "world", "inquisitor-pass"] => new("inquisitor-pass", Cue.OldMansion),
        [_, "world", "avalanche-keep"] => new("avalanche-keep", Cue.Ghost),
        _ => null
    };

    private static bool IsInnNotice(KeeperNotice item) => item.Id.Split(':') is
        [_, "inn", "inheritance" or "raber" or "paracelsus" or "play-one" or "play-two"];

    private VBoxContainer OpenDatedNotice(KeeperNotice item, int width, int titleSize)
    {
        var sheet = OpenDecisionCard(width);
        var heading = Column(0);
        sheet.AddChild(heading);
        heading.AddChild(Text(item.Title, titleSize, Ink, title: true, align: HorizontalAlignment.Center));
        heading.AddChild(Text(Date(item.Tick), 18, SoftInk, align: HorizontalAlignment.Center));
        return sheet;
    }

    private VBoxContainer OpenInnNotice(KeeperNotice item)
    {
        var sheet = OpenDatedNotice(item, item.Id.Contains(":inn:play-") ? 670 : 960, 34);
        sheet.AddChild(new HSeparator());
        // Keep the first line in view when OK receives focus. Only the text scrolls.
        var body = DecisionBody(sheet, 590, out _);
        body.AddChild(Text(item.Text, 22, Ink));
        return sheet;
    }

    private VBoxContainer OpenWorldNews(KeeperNotice item, NewsPresentation news)
    {
        // The card and paper margins leave 800 × 400 inside the picture frame.
        var sheet = OpenDatedNotice(item, 882, 40);

        var frame = new PanelContainer { CustomMinimumSize = new Vector2(0, 406) };
        var edge = Frame(Wood, Brass, 1);
        edge.SetContentMarginAll(3);
        frame.AddThemeStyleboxOverride("panel", edge);
        sheet.AddChild(frame);
        var picture = DisplayTexture(GD.Load<Texture2D>($"res://art/events/{news.Illustration}.png"));
        picture.TextureFilter = TextureFilterEnum.LinearWithMipmaps;
        frame.AddChild(picture);

        DecisionBody(sheet, 180, out _).AddChild(Text(item.Text, 23, Ink));
        if (news.Music is { } cue) PlayNoticeMusic(cue);
        return sheet;
    }

    private void ShowBlockingNotice(KeeperNotice item)
    {
        if (item.Id.Split(':') is [_, "inn", "raber"] && OpenRaberVisit(item)) return;
        VBoxContainer sheet;
        if (WorldNews(item) is { } news)
            sheet = OpenWorldNews(item, news);
        else if (IsInnNotice(item))
            sheet = OpenInnNotice(item);
        else
        {
            sheet = OpenDecision(item.Title, Date(item.Tick), "expedition-journal");
            sheet.AddChild(Text(item.Text, 22, Ink));
        }
        var error = Text("", 18, Ink);
        error.Hide();
        sheet.AddChild(error);
        var ok = ButtonFor(sheet, "OK", async () => await AcknowledgeNotice(item, error), paper: true, emphasized: true);
        ok.CustomMinimumSize = new Vector2(140, 0);
        ok.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        ok.Alignment = HorizontalAlignment.Center;
        ok.GrabFocus();
    }

    private async System.Threading.Tasks.Task AcknowledgeNotice(KeeperNotice item, Label error)
    {
        if (busy || !error.IsInsideTree() || view.BlockingNotice?.Id != item.Id) return;
        busy = true;
        try
        {
            view = await session.AcknowledgeNoticeAsync(item.Id);
            CloseDecision();
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            error.Text = $"Could not save this acknowledgement. {ex.Message} Please try again.";
            error.Show();
            return;
        }
        finally { busy = false; }
        RenderTown();
    }

    private bool OpenRaberVisit(KeeperNotice item)
    {
        // The saved transcript is authoritative. A differently formatted old
        // notice can still be read and acknowledged on the ordinary card.
        var lines = item.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length < 3 || lines.Length % 2 == 0) return false;
        for (int i = 0; i < lines.Length; i++)
        {
            string prefix = (i % 2 == 0 ? item.Title : "Elsbeth") + " — ";
            if (!lines[i].StartsWith(prefix, StringComparison.Ordinal)) return false;
            lines[i] = lines[i][prefix.Length..];
        }

        panorama.Texture = Landscape(Place.Tavern, view.Time.Watch);
        noticesButton.Hide();
        menuButton?.Hide();
        OpenDialogueStage("tavern_keeper", "Elsbeth");
        var body = dialogueText!;
        void Exchange(int i)
        {
            Clear(body);
            body.AddChild(Text($"{item.Title}    ·    {Date(item.Tick)}", 23, Gold, true));
            var line = Text(lines[i], 24, Cream, true);
            line.SizeFlagsVertical = SizeFlags.ExpandFill;
            body.AddChild(line);
            if (i + 1 < lines.Length)
            {
                var reply = ButtonFor(body, lines[i + 1], () => Exchange(i + 2));
                reply.Name = "RaberReply";
                reply.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                reply.ClipText = false;
                reply.GrabFocus();
                return;
            }
            var error = Text("", 18, Gold);
            error.Hide();
            body.AddChild(error);
            ButtonFor(body, "End conversation", async () => await AcknowledgeNotice(item, error), emphasized: true).GrabFocus();
        }
        Exchange(0);
        return true;
    }

    private void AskForConfirmation(TownCommand command, string warning, Action? after)
    {
        bool departure = command is Dispatch or SearchExpedition;
        var sheet = OpenDecision(departure ? "Before departure" : "Confirm payment", Date(view.Time.Tick),
            departure ? "expedition-journal" : "ktt-guest-purse");
        canCancelDecision = true;
        sheet.AddChild(Text(warning, 20, Ink));
        var choices = new HBoxContainer();
        sheet.AddChild(choices);
        var cancel = ButtonFor(choices, "Cancel", CancelDecision, paper: true);
        cancel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        cancel.GrabFocus();
        var confirm = ButtonFor(choices, departure ? "Proceed with departure" : "Authorize payment", async () =>
        {
            CloseDecision();
            await Submit(command with { Confirmed = true }, after);
        }, paper: true, emphasized: true);
        confirm.SizeFlagsHorizontal = SizeFlags.ExpandFill;
    }

    private void CancelDecision()
    {
        CloseDecision();
        if (!view.ContractsDue.IsEmpty) DrawContractsDue();
    }

    private void DrawContractsDue()
    {
        var sheet = OpenDecision("Contracts due", "Decide each contract before continuing. This costs no time.", "ink");
        if (status != null) Note(sheet, status, paper: true);
        long total = view.ContractsDue.Sum(due => (long)due.PriceSilver);
        long projected = view.TreasuryKreuzer - total * PlaytestEconomy.KreuzerPerSechser;
        RowTitle(sheet, $"Renewing all · {MoneyText.FromSechser(total)}", paper: true);
        Note(sheet, FundsLabel, paper: true);
        Note(sheet, $"Projected balance · {MoneyText.FromKreuzer(projected)}", paper: true);
        foreach (var due in view.ContractsDue)
        {
            sheet.AddChild(new HSeparator());
            RowTitle(sheet, due.Name, paper: true);
            Note(sheet, $"Paid through {Date(due.PaidThroughTick)} · {MoneyText.FromSechser(due.PriceSilver)} a week", paper: true);
            if (due.Overrun)
                Note(sheet, "Late return. Pay for the extra week is owed even if the contract ends.", paper: true);
            var choices = new HBoxContainer();
            sheet.AddChild(choices);
            void Choice(string label, bool renew)
            {
                var command = new ResolveContract(view.Time.Tick, due.MemberId, renew);
                var button = ButtonFor(choices, label, async () =>
                {
                    CloseDecision();
                    await Submit(command, () =>
                    {
                        if (renew) return;
                        if (examinedPerson?.Id == due.MemberId) examinedPerson = null;
                        if (offerEmployer == due.MemberId) offerEmployer = null;
                    });
                }, paper: true);
                button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                button.TooltipText = $"{due.Name} · {label}";
                if (renew && due == view.ContractsDue[0]) button.GrabFocus();
            }
            Choice(due.Overrun ? "Pay and keep" : "Renew for a week", true);
            Choice(due.Overrun ? "Pay and release" : "Let contract end", false);
        }
    }
}
