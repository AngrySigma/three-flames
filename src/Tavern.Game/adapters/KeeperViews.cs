using System;
using System.Linq;
using Godot;
using Tavern.Application;
using Tavern.Core.Town;

namespace Tavern.Game;

public partial class TownScreen
{
    private Button noticesButton = null!;
    private Control? noticesOverlay;
    private Control? confirmationOverlay;

    private void RefreshNotices()
    {
        // Pending items can disappear independently of the chronological history.
        var pending = view.Notices.FirstOrDefault(item => item.Pending);
        var unread = view.Notices.Where(item => !item.Pending).TakeWhile(item => item.Id != view.LastReadNotice).ToArray();
        var headline = unread.FirstOrDefault(item => item.Important) ?? pending;
        noticesButton.Disabled = false;
        noticesButton.Text = noticesOverlay != null ? "Close notices · N" :
            unread.Length > 0 ? $"Notices · {unread.Length} new" : pending != null ? "Notices · Due" : "Notices · N";
        noticesButton.TooltipText = (headline ?? unread.FirstOrDefault())?.Text ?? "Read notices · N";
        noticesButton.AddThemeColorOverride("font_color", headline == null && unread.Length == 0 ? Cream : Gold);
        notice.Text = headline == null ? status ?? "" : $"{status}  {headline.Title} · See notices (N)".Trim();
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
        if (busy || view == null) return;
        var previous = confirmationOverlay ?? townMapOverlay ?? dialogueOverlay ?? townChrome;
        if (noticesOverlay != null)
        {
            CloseKeeperSheet(ref noticesOverlay, previous);
            RefreshNotices();
            return;
        }

        var sheet = OpenKeeperSheet(previous, out noticesOverlay);
        ButtonFor(sheet, "‹  Close notices", ToggleNotices, paper: true).GrabFocus();
        Heading(sheet, "Keeper’s notices", "Most recent first · Reading costs no time.", paper: true);
        if (view.Notices.IsEmpty) Note(sheet, "No notices yet.", paper: true);
        foreach (var item in view.Notices)
        {
            string label = item.Pending ? "Current" : item.Important ? "Important" : "";
            Note(sheet, label.Length == 0 ? Date(item.Tick) : $"{Date(item.Tick)} · {label}", paper: true);
            RowTitle(sheet, item.Title, paper: true);
            sheet.AddChild(Text(item.Text, 18, Ink));
            sheet.AddChild(new HSeparator());
        }
        if (view.Notices.FirstOrDefault(n => !n.Pending)?.Id is string newest && newest != view.LastReadNotice)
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

    private void AskForConfirmation(TownCommand command, string warning, Action? after)
    {
        var sheet = OpenKeeperSheet(townChrome, out confirmationOverlay);
        bool departure = command is Dispatch or SearchExpedition;
        Heading(sheet, departure ? "Before departure" : "Confirm payment", paper: true);
        sheet.AddChild(Text(warning, 20, Ink));
        Gap(sheet);
        ButtonFor(sheet, "Cancel", CloseConfirmation, paper: true).GrabFocus();
        ButtonFor(sheet, departure ? "Proceed with departure" : "Authorize payment", async () =>
        {
            CloseConfirmation();
            await Submit(command with { Confirmed = true }, after);
        }, paper: true, emphasized: true);
    }

    private void CloseConfirmation() => CloseKeeperSheet(ref confirmationOverlay, townChrome);

    private void DrawContractsDue()
    {
        var sheet = Sheet("Contracts due", "Decide each contract before continuing. This costs no time.", close: false);
        long total = view.ContractsDue.Sum(due => (long)due.PriceSilver);
        long projected = view.TreasuryKreuzer - total * PlaytestEconomy.KreuzerPerSechser;
        string balance = projected % PlaytestEconomy.KreuzerPerSechser == 0
            ? $"{projected / PlaytestEconomy.KreuzerPerSechser} Sechser" : $"{projected} kr";
        RowTitle(sheet, $"Renewing all · {total} Sechser", paper: true);
        Note(sheet, FundsLabel, paper: true);
        Note(sheet, $"Projected balance · {balance}", paper: true);
        foreach (var due in view.ContractsDue)
        {
            sheet.AddChild(new HSeparator());
            RowTitle(sheet, due.Name, paper: true);
            Note(sheet, $"Paid through {Date(due.PaidThroughTick)} · {due.PriceSilver} Sechser a week", paper: true);
            if (due.Overrun)
                Note(sheet, "Late return. Pay for the extra week is owed even if the contract ends.", paper: true);
            var choices = new HBoxContainer();
            sheet.AddChild(choices);
            void Choice(string label, bool renew)
            {
                var command = new ResolveContract(view.Time.Tick, due.MemberId, renew);
                var button = ButtonFor(choices, label, async () => await Submit(command, () =>
                {
                    if (renew) return;
                    if (examinedPerson?.Id == due.MemberId) examinedPerson = null;
                    if (offerEmployer == due.MemberId) offerEmployer = null;
                }), paper: true);
                button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                button.TooltipText = $"{due.Name} · {label}";
            }
            Choice(due.Overrun ? "Pay and keep" : "Renew for a week", true);
            Choice(due.Overrun ? "Pay and release" : "Let contract end", false);
        }
    }
}
