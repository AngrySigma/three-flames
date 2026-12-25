using System.Text.Json;
using System.Text.Json.Serialization;
using Tavern.Application;

namespace Tavern.CampaignPlayer;

internal static class Program
{
    internal static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new JsonStringEnumConverter() }
    };

    internal static void Emit(string type, object data) => Console.WriteLine(JsonSerializer.Serialize(new { type, data }, Json));

    private static async Task<int> Main(string[] args)
    {
        try
        {
            var options = Options.Parse(args);
            if (File.Exists(options.Save)) throw new ArgumentException("Use a new save path for each fresh campaign.");
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(options.Save))!);
            var player = new CampaignPlayer(GameSession.NewCampaign(options.ContentRoot, options.Save, options.Seed), options);
            return await player.Run();
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or InvalidDataException or
            UnauthorizedAccessException or InvalidOperationException or JsonException)
        {
            Emit("error", new { message = ex.Message });
            return 1;
        }
    }
}

internal sealed record Options(string ContentRoot, string Save, ulong Seed, ulong PolicySeed, int Trips,
    int MaxWatches, int StarterTrips, string? AdviceDirectory, int AdviceLimit, int AdviceWaitMs, bool ConfirmWarnings)
{
    internal static Options Parse(string[] args)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        string[] allowed = ["--content-root", "--save", "--seed", "--policy-seed", "--trips", "--max-watches",
            "--starter-trips", "--advice-dir", "--advice-limit", "--advice-wait-ms", "--confirm-warnings"];
        for (int i = 0; i < args.Length; i += 2)
        {
            if (i + 1 >= args.Length || !allowed.Contains(args[i]) || !values.TryAdd(args[i], args[i + 1]))
                throw new ArgumentException("Usage: Tavern.CampaignPlayer --save PATH [--content-root content] [--seed 4] [--policy-seed N] [--trips 6] [--starter-trips 1] [--max-watches 160] [--advice-dir DIR] [--advice-limit 2] [--advice-wait-ms 0] [--confirm-warnings yes|no]");
        }
        if (!values.TryGetValue("--save", out string? save)) throw new ArgumentException("Supply --save PATH.");
        int Number(string name, int fallback, int minimum, int maximum) => values.TryGetValue(name, out string? value)
            ? int.TryParse(value, out int number) && number >= minimum && number <= maximum ? number
                : throw new ArgumentException($"{name} must be between {minimum} and {maximum}.") : fallback;
        ulong Seed(string name, ulong fallback) => values.TryGetValue(name, out string? value)
            ? ulong.TryParse(value, out ulong seed) ? seed : throw new ArgumentException($"{name} must be an unsigned integer.") : fallback;
        ulong seed = Seed("--seed", 4);
        bool confirmWarnings = values.GetValueOrDefault("--confirm-warnings", "no") switch
        {
            "yes" => true,
            "no" => false,
            _ => throw new ArgumentException("--confirm-warnings must be yes or no.")
        };
        return new(values.GetValueOrDefault("--content-root", "content"), save, seed, Seed("--policy-seed", seed),
            Number("--trips", 6, 1, 100), Number("--max-watches", 160, 1, 2000), Number("--starter-trips", 1, 1, 100), values.GetValueOrDefault("--advice-dir"),
            Number("--advice-limit", 2, 0, 20), Number("--advice-wait-ms", 0, 0, 5000), confirmWarnings);
    }
}
