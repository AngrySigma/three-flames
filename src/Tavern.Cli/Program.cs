using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Tavern.Application;
using Tavern.Cli;

if (args is ["check-content"])
{
    try
    {
        var check = GameSession.CheckBundledContent();
        Console.WriteLine($"Campaign loaded with {check.Conversations} conversations, " +
            $"{check.Equipment} equipment entries and {check.JournalActions} journal actions.");
        Console.WriteLine($"Starting purse: {check.StartingSilver} Sechser.");
        return 0;
    }
    catch (Exception error)
    {
        Console.Error.WriteLine("Could not load campaign content.");
        for (Exception? detail = error; detail != null; detail = detail.InnerException)
            Console.Error.WriteLine(detail.Message);
        return 1;
    }
}

try
{
    if (args is ["orders", var town]) return ExpeditionOrders.List(GameSession.Load(town).GetView());
    if (args is ["preview", var source, var draft]) return await ExpeditionOrders.Run(source, draft, null);
    if (args is ["dispatch", var input, var request, var output]) return await ExpeditionOrders.Run(input, request, output);
    if (args is not ["decisions", var savePath, var departure] ||
        !int.TryParse(departure, out int tick) || tick < 0)
    {
        Console.Error.WriteLine("""
            Usage: Tavern.Cli decisions <town save> <departure tick>
                   Tavern.Cli check-content
                   Tavern.Cli orders <town save>
                   Tavern.Cli preview <town save> <orders.json>
                   Tavern.Cli dispatch <town save> <orders.json> <new save>
            """);
        return 2;
    }

    var session = GameSession.Load(savePath);
    if (!session.GetView().Library.Any(entry => entry.DepartureTick == tick))
    {
        Console.Error.WriteLine($"No expedition departed at tick {tick}.");
        return 1;
    }

    Console.WriteLine(JsonSerializer.Serialize(new
    {
        DepartureTick = tick,
        Decisions = session.GetDeveloperDecisions(tick),
        DungeonDelve = session.GetDeveloperDungeonDelve(tick)
    }, new JsonSerializerOptions
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new JsonStringEnumConverter() }
    }));
    return 0;
}
catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException
    or ArgumentException or JsonException or NotSupportedException)
{
    Console.Error.WriteLine("Could not process town files. Check paths, permissions and save version.");
    return 1;
}
