using System;
using System.Collections.Generic;
using System.Globalization;
using Tavern.Core.Town;

namespace Tavern.Application;

public static class MoneyText
{
    public static string FromKreuzer(long value, bool compact = false) =>
        Format(value / PlaytestEconomy.KreuzerPerSechser, value % PlaytestEconomy.KreuzerPerSechser, compact);

    public static string FromSechser(long value, bool compact = false) => Format(value, 0, compact);

    private static string Format(long sechser, long kreuzer, bool compact)
    {
        // Split before taking magnitudes so even long.MinValue works in either unit.
        var parts = new List<string>(3);
        Add(sechser / PlaytestEconomy.SechserPerGulden, compact ? "G" : "Gulden");
        Add(sechser % PlaytestEconomy.SechserPerGulden, compact ? "S" : "Sechser");
        Add(kreuzer, compact ? "kr" : "Kreuzer", includeZero: parts.Count == 0);
        return (sechser < 0 || kreuzer < 0 ? "−" : "") + string.Join(" ", parts);

        void Add(long amount, string unit, bool includeZero = false)
        {
            if (amount != 0 || includeZero)
                parts.Add(Math.Abs(amount).ToString(CultureInfo.InvariantCulture) + " " + unit);
        }
    }
}
