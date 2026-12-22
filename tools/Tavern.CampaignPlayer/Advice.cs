using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Tavern.Application;

namespace Tavern.CampaignPlayer;

internal sealed class Advice(Options options)
{
    internal int Requests { get; private set; }
    internal int Accepted { get; private set; }

    internal async Task<TripChoice> Choose(IReadOnlyList<TripChoice> choices, TavernView view, int trip)
    {
        TripChoice selected = choices[0];
        string source = "policy";
        if (options.AdviceDirectory != null && Requests < options.AdviceLimit)
        {
            Requests++;
            Directory.CreateDirectory(options.AdviceDirectory);
            string identity = $"{options.Seed}:{options.PolicySeed}:{trip}:{view.Time.Tick}:{string.Join("|", choices.Select(c => c.Id))}";
            string requestId = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)))[..16];
            string requestPath = Path.Combine(options.AdviceDirectory, $"request-{requestId}.json");
            string responsePath = Path.Combine(options.AdviceDirectory, $"response-{requestId}.json");
            var request = new
            {
                request_id = requestId, tick = view.Time.Tick, trip, treasury_kreuzer = view.TreasuryKreuzer,
                crew = CampaignPlayer.Ready(view).Select(h => new { h.Person.Id, h.Person.Name, h.Person.Class, h.Condition }),
                known_destinations = view.Destinations.Select(d => new { d.Id, d.Name, d.KnownTags,
                    d.SiteKnowledge, d.DungeonKnowledge }),
                overdue_departures = view.SearchableDepartures,
                policy_choice = selected.Id,
                actions = choices.Select(Summary)
            };
            // Publish atomically so a local advisor never consumes a partially written request.
            string temporary = requestPath + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(request, Program.Json));
            File.Move(temporary, requestPath, overwrite: true);
            Program.Emit("advice_request", new { request_id = requestId, request_path = requestPath, response_path = responsePath });
            var timer = Stopwatch.StartNew();
            do
            {
                if (File.Exists(responsePath))
                {
                    try
                    {
                        using var response = JsonDocument.Parse(File.ReadAllText(responsePath));
                        var root = response.RootElement;
                        if (root.ValueKind == JsonValueKind.Object &&
                            root.TryGetProperty("request_id", out var id) && id.ValueKind == JsonValueKind.String &&
                            id.GetString() == requestId &&
                            root.TryGetProperty("action_id", out var action) && action.ValueKind == JsonValueKind.String &&
                            choices.FirstOrDefault(c => c.Id == action.GetString()) is { } advised)
                        {
                            selected = advised;
                            source = "file_advice";
                            Accepted++;
                        }
                        else source = "policy_invalid_advice";
                        break;
                    }
                    catch (JsonException)
                    {
                        source = "policy_invalid_advice";
                    }
                    catch (IOException)
                    {
                        source = "policy_unreadable_advice";
                    }
                }
                long remaining = options.AdviceWaitMs - timer.ElapsedMilliseconds;
                if (remaining <= 0) break;
                await Task.Delay((int)Math.Min(remaining, 100));
            } while (true);
        }
        Program.Emit("decision", new { tick = view.Time.Tick, trip, source, selected = selected.Id,
            candidates = choices.Select(Summary) });
        return selected;
    }

    private static object Summary(TripChoice choice) => new
    {
        choice.Id, choice.Destination, action = choice.Command.GetType().Name, choice.Draft,
        search_departure_tick = (choice.Command as SearchExpedition)?.DepartureTick,
        choice.Briefing, choice.Pace, choice.CostKreuzer, choice.Score, choice.Reason
    };
}
