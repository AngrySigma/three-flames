using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Tavern.Application;

if (args is not ["decisions", var savePath, var departure] ||
    !int.TryParse(departure, out int tick) || tick < 0)
{
    Console.Error.WriteLine("Usage: Tavern.Cli decisions <town save> <departure tick>");
    return 2;
}

try
{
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
    Console.Error.WriteLine("Could not load this town. Check the file and save version.");
    return 1;
}
