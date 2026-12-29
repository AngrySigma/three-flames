using System;
using System.IO;
using Godot;
using Tavern.Application;
using Tavern.Core.Town;

namespace Tavern.Game;

public partial class TownScreen
{
    private bool highlightEarnings;

    private void DrawInnWork(Control hall)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 12);
        hall.AddChild(row);
        ButtonFor(row, "Run the inn · 1 watch", async () => await Submit(new RunInn(view.Time.Tick)))
            .SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var due = FrameText($"Due at dawn\n{MoneyText.FromKreuzer(view.InnEarningsDueKreuzer, compact: true)}", 18);
        due.CustomMinimumSize = new Vector2(114, 0);
        row.AddChild(due);
        if (!highlightEarnings) return;
        due.Modulate = new Color(1.45f, 1.24f, 0.6f);
        due.CreateTween().TweenProperty(due, "modulate", Colors.White, 0.85).SetDelay(0.35);
    }

    private void ShowDailyAccount(DailyAccount account)
    {
        var sheet = OpenDecisionCard(780);
        var title = $"Day {account.Day} · Tavern accounts";
        sheet.AddChild(Text(title, 36, Ink, true, HorizontalAlignment.Center));
        if (account.Partial) sheet.AddChild(Text("Since resuming", 19, SoftInk, align: HorizontalAlignment.Center));
        var ledger = DecisionBody(sheet, 580, out var scroll);
        scroll.FocusMode = FocusModeEnum.All;

        void Line(string caption, long amount, bool total = false)
        {
            var row = new HBoxContainer();
            ledger.AddChild(row);
            var name = Text(caption, 22, Ink, total);
            name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            row.AddChild(name);
            var value = Text(MoneyText.FromKreuzer(amount), 22, Ink, total, HorizontalAlignment.Right);
            value.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            row.AddChild(value);
        }

        Line("Opening balance", account.OpeningKreuzer);
        Line("Earnings", account.IncomeKreuzer);
        Line("     Inn work included", account.InnWorkKreuzer);
        Line("Expenses", account.ExpensesKreuzer);
        ledger.AddChild(new HSeparator());
        Line("Change in treasury", account.MovementKreuzer);
        Line("Closing balance", account.ClosingKreuzer, total: true);
        if (!account.MandatoryNotices.IsEmpty)
        {
            ledger.AddChild(new HSeparator());
            ledger.AddChild(Text("At dawn", 26, Ink, true));
            foreach (var item in account.MandatoryNotices)
            {
                var entry = Column(3);
                ledger.AddChild(entry);
                RowTitle(entry, item.Title, paper: true);
                entry.AddChild(Text(item.Text, 20, Ink));
                if (account.Pending && !item.AcknowledgeTogether)
                    Note(entry, "Follows separately", paper: true);
            }
        }

        if (!account.Pending)
        {
            var index = view.DailyAccounts.IndexOf(account);
            var nav = new HBoxContainer();
            sheet.AddChild(nav);
            void Page(int to)
            {
                CloseDecision();
                ShowDailyAccount(view.DailyAccounts[to]);
            }
            ButtonFor(nav, "‹  Earlier", () => Page(index + 1), paper: true,
                disabled: index + 1 == view.DailyAccounts.Length).SizeFlagsHorizontal = SizeFlags.ExpandFill;
            var close = ButtonFor(nav, "Close accounts", CloseDecision, paper: true, emphasized: true);
            close.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            close.GrabFocus();
            ButtonFor(nav, "Later  ›", () => Page(index - 1), paper: true,
                disabled: index == 0).SizeFlagsHorizontal = SizeFlags.ExpandFill;
            return;
        }

        var error = Text("", 18, Ink);
        error.Hide();
        sheet.AddChild(error);
        var bar = scroll.GetVScrollBar();
        bool MoreBelow() => bar.Visible && bar.Value + bar.Page < bar.MaxValue - 1;
        var proceed = ButtonFor(sheet, "Continue", async () =>
        {
            if (busy) return;
            if (MoreBelow())
            {
                scroll.ScrollVertical += Mathf.RoundToInt((float)bar.Page * 0.85f);
                return;
            }
            busy = true;
            try
            {
                view = await session.AcknowledgeDailyAccountsAsync(account.Day);
                CloseDecision();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                error.Text = "Could not save the accounts. " + ex.Message + " Press Continue to retry.";
                error.Show();
            }
            finally { busy = false; }
            RenderTown();
        }, paper: true, emphasized: true);
        proceed.Alignment = HorizontalAlignment.Center;
        proceed.CustomMinimumSize = new Vector2(180, 0);
        proceed.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        void Caption() => proceed.Text = MoreBelow() ? "Read on  ↓" : "Continue";
        bar.ValueChanged += _ => Caption();
        bar.Changed += Caption;
        bar.VisibilityChanged += Caption;
        proceed.GrabFocus();
    }
}
