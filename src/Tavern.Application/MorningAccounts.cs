using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Simulation;
using Tavern.Core.Town;

namespace Tavern.Application;

internal static class MorningAccounts
{
    // New types require an explicit decision before a ledger can dismiss them.
    // In particular, reports and illustrated world events keep their own presentation.
    private static bool Plain(string id) => id.Split(':', 3) is [_, "credit" or "deadline" or
        "shortfall" or "pay" or "split-block"] or [_, "study" or "late" or "death" or "missing" or
        "order" or "service", _] or [_, "review", "control"];

    private static ImmutableArray<DailyNotice> Outstanding(TownState town, TavernView view)
    {
        var notices = ImmutableArray.CreateBuilder<DailyNotice>();
        if (view.Visitor is { } guest)
            notices.Add(new($"visitor:{guest.Id}", "Morning visitor", $"{guest.Name} would like to speak with you.", false));
        foreach (var e in town.KeeperEvents.Where(e => e.AwaitingAcknowledgement))
            notices.Add(new(e.Id, e.Title, e.Text, Plain(e.Id)));
        // The standing debt balance is a status. Credit and deadline alerts already
        // appear in the queue, while expiring contracts still require a decision.
        foreach (var n in view.Notices.Where(n => n.Pending && n.Id.StartsWith("due:", System.StringComparison.Ordinal)))
            notices.Add(new(n.Id, n.Title, n.Text, false));
        return notices.ToImmutable();
    }

    public static TownState Record(TownState before, TownState town, TavernView view)
    {
        if (!town.FirstPlayable) return town;
        var history = town.DailyAccounts;
        // A non-graphical client may proceed without opening the sheet. Archive it
        // without acknowledging any event on the keeper's behalf.
        if (history is [{ Pending: true } previous, ..])
            history = history.SetItem(0, previous with { Pending = false });

        var opening = before.AccountOpening;
        if (opening == null)
        {
            var books = before.TreasuryBooks();
            opening = new(books.Income, books.InnWork, books.Expenses,
                before.Tick % 4 != 0 || before.Search == RecruitmentPhase.Bargaining);
        }
        if (town.Tick == before.Tick || town.Tick % 4 != 0)
            return town with { AccountOpening = opening, DailyAccounts = history };

        var end = town.TreasuryBooks();
        long income = end.Income - opening.Income;
        long expenses = end.Expenses - opening.Expenses;
        var sheet = new DailyAccount(town.Tick / 4, end.Balance - income + expenses, income,
            end.InnWork - opening.InnWork, expenses, end.Balance, opening.Partial,
            town.GameOverReason == null, Outstanding(town, view));
        return town with { AccountOpening = null, DailyAccounts = history.Insert(0, sheet) };
    }

    public static TownState Acknowledge(TownState town, int day)
    {
        if (town.DailyAccounts is not [{ Pending: true } sheet, ..] || sheet.Day != day) return town;
        var events = town.KeeperEvents.ToBuilder();
        for (int i = 0; i < events.Count; i++)
        {
            var e = events[i];
            if (e.AwaitingAcknowledgement && Plain(e.Id) && sheet.MandatoryNotices.Any(n =>
                n.AcknowledgeTogether && n.Id == e.Id && n.Title == e.Title && n.Text == e.Text))
                events[i] = e with { AwaitingAcknowledgement = false };
        }
        return town with
        {
            KeeperEvents = events.ToImmutable(),
            DailyAccounts = town.DailyAccounts.SetItem(0, sheet with { Pending = false })
        };
    }

    public static bool Valid(TownState town)
    {
        if (town.DailyAccounts.IsDefault || !town.FirstPlayable &&
            (!town.DailyAccounts.IsEmpty || town.AccountOpening != null)) return false;
        if (town.AccountOpening is { } start)
        {
            var current = town.TreasuryBooks();
            if (start.InnWork < 0 || start.InnWork > current.InnWork || start.Income < start.InnWork ||
                start.Income - start.InnWork > current.Income - current.InnWork ||
                start.Expenses < 0 || start.Expenses > current.Expenses) return false;
        }
        int expected = town.Tick / 4;
        foreach (var sheet in town.DailyAccounts)
        {
            if (sheet == null || sheet.Day <= 0 || sheet.Day != expected-- ||
                sheet.Pending && (sheet.Day * 4 != town.Tick || town.GameOverReason != null) ||
                sheet.InnWorkKreuzer < 0 || sheet.IncomeKreuzer < sheet.InnWorkKreuzer || sheet.ExpensesKreuzer < 0 ||
                (decimal)sheet.OpeningKreuzer + sheet.MovementKreuzer != sheet.ClosingKreuzer ||
                sheet.MandatoryNotices.IsDefault || sheet.MandatoryNotices.Any(n => n == null ||
                    string.IsNullOrEmpty(n.Id) || string.IsNullOrEmpty(n.Title) || n.Text == null ||
                    n.AcknowledgeTogether && !Plain(n.Id))) return false;
        }
        return true;
    }
}
