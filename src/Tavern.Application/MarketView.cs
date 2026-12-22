using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Json;
using Tavern.Core.Simulation;
using Tavern.Core.Town;

namespace Tavern.Application;

public sealed record EquipmentQuote(MarketEquipment Equipment, int AffordableQuantity);
public sealed record EquipmentSellerView(string SiteId, ImmutableArray<EquipmentQuote> Offers);

internal static class MarketView
{
    internal static ImmutableArray<EquipmentSellerView> Project(TownState state)
    {
        if (state.Market is not { } market) return [];
        long balance = Math.Max(0, state.TreasuryKreuzer());
        return [.. market.Catalogue.Items.GroupBy(item => item.SellerId).Select(group =>
            new EquipmentSellerView(group.Key, [.. group.Select(item => SterzingMarketState.Quote(state, item)).Select(item =>
                new EquipmentQuote(item, (int)Math.Min(int.MaxValue, balance / item.CityPriceKreuzer)))]))];
    }

    internal static EquipmentCatalogue ReadCatalogue(string path)
    {
        using var stream = File.OpenRead(path);
        try
        {
            var input = JsonSerializer.Deserialize<CatalogueFile>(stream,
                new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower });
            if (input == null || input.Items.IsDefault || input.Items.Any(item => item == null))
                throw new InvalidDataException("Invalid equipment catalogue.");
            var catalogue = new EquipmentCatalogue(input.SchemaVersion, [.. input.Items.Select(item => item.ToEquipment())]);
            return catalogue.IsValid() ? catalogue : throw new InvalidDataException("Invalid equipment catalogue.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("Invalid equipment catalogue file.", exception);
        }
    }

    private sealed record CatalogueFile(int SchemaVersion, ImmutableArray<EquipmentFile> Items);
    private sealed record EquipmentFile(string Id, string Name, string Category, string PurchaseKind, string Unit,
        int CityPriceKreuzer, int? RuralPriceKreuzer, bool CityPriceIsMinimum, bool RuralPriceIsMinimum, string LoadKind)
    {
        internal MarketEquipment ToEquipment() => new(Id, Name, Category, PurchaseKind switch
        {
            "stock" => MarketPurchaseKind.Stock,
            "commission" => MarketPurchaseKind.Commission,
            _ => throw new InvalidDataException("Unknown equipment purchase kind.")
        }, Unit, CityPriceKreuzer, RuralPriceKreuzer, CityPriceIsMinimum, RuralPriceIsMinimum, LoadKind switch
        {
            "ordinary" => Tavern.Core.Town.LoadKind.Ordinary,
            "oversized" => Tavern.Core.Town.LoadKind.Oversized,
            "metal-armour" => Tavern.Core.Town.LoadKind.MetalArmour,
            "heavy-armour" => Tavern.Core.Town.LoadKind.HeavyArmour,
            _ => throw new InvalidDataException("Unknown equipment load kind.")
        });
    }
}
