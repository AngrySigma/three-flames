using Tavern.Application;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class MoneyTextTests
{
    [Theory]
    [InlineData(0, "0 Kreuzer", "0 kr")]
    [InlineData(-1, "−1 Kreuzer", "−1 kr")]
    [InlineData(60, "1 Sechser", "1 S")]
    [InlineData(599, "9 Sechser 59 Kreuzer", "9 S 59 kr")]
    [InlineData(600, "1 Gulden", "1 G")]
    [InlineData(-601, "−1 Gulden 1 Kreuzer", "−1 G 1 kr")]
    [InlineData(10000, "16 Gulden 6 Sechser 40 Kreuzer", "16 G 6 S 40 kr")]
    [InlineData(-10000, "−16 Gulden 6 Sechser 40 Kreuzer", "−16 G 6 S 40 kr")]
    [InlineData(long.MinValue, "−15372286728091293 Gulden 8 Kreuzer", "−15372286728091293 G 8 kr")]
    [InlineData(long.MaxValue, "15372286728091293 Gulden 7 Kreuzer", "15372286728091293 G 7 kr")]
    public void KreuzerUseOneSignAndOmitEmptyUnits(long value, string full, string compact)
    {
        Assert.Equal(full, MoneyText.FromKreuzer(value));
        Assert.Equal(compact, MoneyText.FromKreuzer(value, compact: true));
    }

    [Theory]
    [InlineData(0, "0 Kreuzer", "0 kr")]
    [InlineData(-500, "−50 Gulden", "−50 G")]
    [InlineData(21, "2 Gulden 1 Sechser", "2 G 1 S")]
    [InlineData(long.MinValue, "−922337203685477580 Gulden 8 Sechser", "−922337203685477580 G 8 S")]
    [InlineData(long.MaxValue, "922337203685477580 Gulden 7 Sechser", "922337203685477580 G 7 S")]
    public void SechserDoNotOverflowWhenConverted(long value, string full, string compact)
    {
        Assert.Equal(full, MoneyText.FromSechser(value));
        Assert.Equal(compact, MoneyText.FromSechser(value, compact: true));
    }
}
