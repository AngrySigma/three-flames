using System;
using System.IO;
using System.Text.Json;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class ContentCheckTests
{
    [Fact]
    public void Editorial_check_reads_the_same_campaign_as_the_loose_books()
    {
        var summary = GameSession.CheckBundledContent();
        Assert.Equal(Count("dialogue/personas.json", "dialogues"), summary.Conversations);
        Assert.Equal(Count("equipment/vogelfrei.json", "items"), summary.Equipment);
        Assert.True(summary.JournalActions > 0);
        Assert.Equal(PlaytestEconomy.StartingSechser, summary.StartingSilver);
    }

    private static int Count(string book, string field)
    {
        using var file = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "content", book));
        using var document = JsonDocument.Parse(file);
        return document.RootElement.GetProperty(field).GetArrayLength();
    }
}
