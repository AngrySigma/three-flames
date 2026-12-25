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
        return ReadCatalogue(stream);
    }

    internal static EquipmentCatalogue ReadCatalogue(Stream stream)
    {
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

    // Older market saves retained prices and loads but omitted the source protection values.
    private static readonly Lazy<EquipmentCatalogue> Bundled = new(() =>
    {
        using var stream = GameSession.BundledFile("equipment/vogelfrei.json");
        return ReadCatalogue(stream);
    });

    internal static SterzingMarketState RestoreArmour(SterzingMarketState market)
    {
        if (!market.Catalogue.Items.Any(i => i.IsFitted && i.MeleeSave == 0)) return market;
        var items = market.Catalogue.Items.Select(i => i.IsFitted && i.MeleeSave == 0
            ? i with { MeleeSave = Bundled.Value.Items.FirstOrDefault(def => def.Id == i.Id)?.MeleeSave ?? 0 }
            : i);
        return market with { Catalogue = market.Catalogue with { Items = [.. items] } };
    }

    private sealed record Tabletop(string? Melee);
    private sealed record CatalogueFile(int SchemaVersion, ImmutableArray<EquipmentFile> Items);
    private sealed record EquipmentFile(string Id, string Name, string Category, string PurchaseKind, string Unit,
        int CityPriceKreuzer, int? RuralPriceKreuzer, bool CityPriceIsMinimum, bool RuralPriceIsMinimum, string LoadKind, Tabletop? Tabletop)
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
        }) { MeleeSave = Category == "armour" && int.TryParse(Tabletop?.Melee, out int value) ? value : 0 };
    }
}
