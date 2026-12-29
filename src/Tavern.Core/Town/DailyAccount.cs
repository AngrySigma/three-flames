using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Tavern.Core.Town;

public sealed record DailyNotice(string Id, string Title, string Text, bool AcknowledgeTogether);

public sealed record DailyAccount(int Day, long OpeningKreuzer, long IncomeKreuzer, long InnWorkKreuzer,
    long ExpensesKreuzer, long ClosingKreuzer, bool Partial, bool Pending, ImmutableArray<DailyNotice> MandatoryNotices)
{
    [JsonIgnore]
    public long MovementKreuzer => IncomeKreuzer - ExpensesKreuzer;
}

// Cumulative receipts and payments from the same books as the spendable balance.
// Take a snapshot before the day's first action, including zero-time payments.
public readonly record struct TreasuryTotals(long Balance, long Income, long InnWork, long Expenses);
public sealed record DayOpening(long Income, long InnWork, long Expenses, bool Partial);
