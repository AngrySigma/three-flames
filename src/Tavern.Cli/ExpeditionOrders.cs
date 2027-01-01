using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Tavern.Application;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;
using Tavern.Core.Town;

namespace Tavern.Cli;

internal static class ExpeditionOrders
{
    private sealed record Request
    {
        public required int ExpectedTick { get; init; }
        public required string Destination { get; init; }
        public required PartyDraft Draft { get; init; }
        public ExpeditionOrder? Order { get; init; }
        public ExpeditionBriefing? Briefing { get; init; }
        public bool ConfirmWarnings { get; init; }
    }

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    private static int Print(object result)
    {
        Console.WriteLine(JsonSerializer.Serialize(result, Json));
        return 0;
    }

    private static int Reject(string message)
    {
        Console.Error.WriteLine(message);
        return 1;
    }

    private static object? Journey(string destination, long departure, ExpeditionBriefing? briefing) =>
        destination == CastleForecast.SiteId ? new
        {
            Route = new[] { "Sterzing", "Parish", "Reifenstein foot", "Castle" },
            Entry = briefing?.EntryWatch?.ToString() ?? "On arrival",
            DepartureTick = departure,
            Forecast = CastleForecast.For(departure, briefing?.EntryWatch)
        } : null;

    internal static int List(TavernView view) => Print(new
    {
        view.Time.Tick, view.Time.Watch, view.Activity, view.GameOverReason, view.SpendableKreuzer,
        Notice = view.BlockingNotice?.Id,
        Roster = view.Roster.Select(h => new { h.Person.Id, h.Person.Name, h.Status }),
        Stock = view.Stock.Select(item => new { item.Id, item.SupplyId, item.Name }),
        view.StockQuantities,
        Market = view.MarketSupplies.Select(m => new { m.SupplyId, m.Item.Name, m.PriceKreuzer, m.AffordableQuantity }),
        Destinations = view.Destinations.Select(d => new
        {
            d.Id, d.Name, d.DefaultOrder, d.ExpectedReturnTick,
            d.Briefings.Goals, d.Briefings.Caution, d.Briefings.ConditionalReturns, d.Briefings.IndividualInstructions,
            EntryWatches = d.Briefings.CanChooseEntry ? Enum.GetNames<Watch>() : null,
            CanAuthorizeRelease = d.CanAuthorizeRelease ? true : (bool?)null,
            Journey = Journey(d.Id, (long)view.Time.Tick + 1, null),
            MappedRooms = d.DungeonKnowledge?.Rooms.Select(room => room.Name)
        }),
        Expeditions = view.Library.Select(e => new
        {
            e.DepartureTick, e.Destination, e.Order, e.Briefing, e.ExpectedReturnTick, e.Roster, e.PackedSupplies, e.SupplyPurchases,
            Journey = Journey(e.Destination, e.DepartureTick, e.Briefing),
            Reports = e.Reports.Select((_, i) => JournalProse.Render(view, new(e.DepartureTick, i)))
        })
    });

    internal static async Task<int> Run(string save, string orders, string? output)
    {
        Request? request;
        try { request = JsonSerializer.Deserialize<Request>(File.ReadAllText(orders), Json); }
        catch (JsonException error)
        {
            Console.Error.WriteLine($"Invalid orders at {error.Path}. Use snake_case keys and named choices.");
            return 2;
        }
        if (request?.Draft == null || string.IsNullOrWhiteSpace(request.Destination))
            return Reject("Provide a destination and party draft.");
        if (output != null && File.Exists(output)) return Reject("Choose a new save path.");

        // Even entering preparation autosaves. Keep every intermediate boundary private.
        var scratch = Directory.CreateTempSubdirectory("tavern-orders-");
        try
        {
            string path = Path.Combine(scratch.FullName, "town.json");
            File.Copy(save, path);
            var game = GameSession.Load(path);
            var view = game.GetView();
            if (request.ExpectedTick != view.Time.Tick) return Reject("This order belongs to a different watch.");
            if (view.BlockingNotice != null) return Reject("Read the pending notice in town first.");
            var site = view.Destinations.FirstOrDefault(d => d.Id == request.Destination);
            if (site == null) return Reject("Unknown destination.");
            if (view.Activity != TownActivity.ExpeditionPreparation)
            {
                var start = await game.CommitAsync(new StartExpeditionPreparation(request.ExpectedTick));
                if (!start.Committed) return Reject(start.Error ?? "Cannot start preparation.");
            }

            var command = new Dispatch(request.ExpectedTick, request.Draft, site.Id, request.Order ?? site.DefaultOrder)
            {
                Briefing = request.Briefing, Confirmed = request.ConfirmWarnings
            };
            if (game.Validate(command) is string error) return Reject(error);
            var preview = game.PreviewParty(request.Draft, site.Id, request.Briefing);
            if (preview.Party is not { } party) return Reject(preview.Error ?? "Cannot form this party.");
            if (output != null)
            {
                var result = await game.CommitAsync(command);
                if (!result.Committed) return Reject(result.Error ?? "Cannot dispatch.");
                File.Copy(path, output, overwrite: false);
            }
            return Print(new
            {
                Dispatched = output != null, command.ExpectedTick, command.Destination, command.Order, command.Briefing,
                Journey = Journey(site.Id, (long)request.ExpectedTick + 1, command.Briefing),
                preview.ExpectedReturnTick, preview.CostKreuzer, preview.SupplyPurchases,
                preview.ContractExtensions, preview.ResearchInterruptions,
                party.FeetPerTurn, party.PackedSupplies, party.LightTurns, party.LightWatches,
                Formation = party.Formation.Select(c => new { c.Member.Id, c.Member.Name, c.LoadPoints, c.FeetPerTurn })
            });
        }
        finally { scratch.Delete(recursive: true); }
    }
}
