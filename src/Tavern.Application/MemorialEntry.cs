using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Expeditions;
using Tavern.Core.Town;

namespace Tavern.Application;

public sealed record MemorialItem(string Id, string Name)
{
    public string ArtKey { get; init; } = Id;
}
public sealed record MemorialEquipment(ImmutableArray<MemorialItem> Equipped, ImmutableArray<MemorialItem> Carried,
    bool RecordedAtDeath);

public sealed record MemorialEntry(string AdventurerId, string Name, ReportReference Report, Adventurer Person,
    MemorialEquipment Equipment)
{
    public int EvidenceTick { get; init; }
    public string EvidenceLocation { get; init; } = "";
    public bool IdentifiedLater { get; init; }
    public int MaxWounds { get; init; }
    public int MaxStamina { get; init; }

    internal static MemorialEntry FromPublishedDeath(HireView hire, ImmutableArray<LibraryEntry> library,
        Condition lastTownCondition, SterzingMarketState? market, IEnumerable<DungeonSite> pointcrawls)
    {
        var catalogue = market?.Catalogue;
        var witness = (from entry in library.Reverse()
                       from indexedReport in entry.Reports.Select((report, index) => (report, index))
                       from observation in indexedReport.report.Log
                       where observation.Action == "Died" && observation.Actor == hire.Person.Id ||
                           observation.Action == "DungeonDeathIdentified" && observation.Subject == hire.Person.Id
                       select (entry, indexedReport.report, indexedReport.index, observation)).First();
        var equipment = witness.observation.Equipment ?? (witness.observation is { Action: "DungeonDeathIdentified", Value: int original }
            ? new WitnessedEquipment(library.First(e => e.DepartureTick == original).DispatchPacking
                .FirstOrDefault(p => p.MemberId == hire.Person.Id)?.SupplyIds ?? [], false, null)
            : Reconstruct(hire.Person.Id, witness.entry, witness.report));
        var equipped = hire.Person.Equipped.Where(item => equipment.ReadiedSwordId == null ||
            item.MeleeWeapon == MeleeWeapon.None).Select(item => new MemorialItem(item.Id, item.Name)).ToList();
        if (equipment.ShieldReadied && equipment.CarriedIds.FirstOrDefault(id =>
                PlaytestEconomy.SupplyKind(id) == TownFixtures.Shield.Id) is { } shield)
            equipped.Add(Label(shield, hire.Person, catalogue));
        if (equipment.ReadiedSwordId != null) equipped.Add(Label(equipment.ReadiedSwordId, hire.Person, catalogue));

        if (witness.observation.Equipment != null)
        {
            var armour = ArmourLoadout.For(hire.Person, equipment.CarriedIds, market);
            if (armour.Worn is { } body)
            {
                equipped.RemoveAll(slot => hire.Person.Equipped.Any(i => i.Id == slot.Id && i.Load == LoadKind.HeavyArmour));
                equipped.Add(new(body.Id, body.Name));
            }
            if (armour.Target is { } target) equipped.Add(new(target.Id, target.Name));
        }

        var dungeon = pointcrawls.FirstOrDefault(site => site.Id == witness.entry.Destination);
        var ids = equipment.CarriedIds.Concat(hire.Person.Equipped.Select(i => i.Id));
        var carried = ids.Distinct().Where(id => !equipped.Any(i => i.Id == id))
            .Select(id => FindLabel(id, hire.Person.Id, witness.report, dungeon) ?? Label(id, hire.Person, catalogue));
        return new(hire.Person.Id, hire.Person.Name, new(witness.entry.DepartureTick, witness.index), hire.Person,
            new([.. equipped], [.. carried], RecordedAtDeath: witness.observation.Equipment != null))
        {
            EvidenceTick = witness.observation.Tick,
            EvidenceLocation = witness.observation.Location,
            IdentifiedLater = witness.observation.Action == "DungeonDeathIdentified",
            MaxWounds = lastTownCondition.MaxWounds,
            MaxStamina = lastTownCondition.MaxStamina
        };
    }

    private static WitnessedEquipment Reconstruct(string actor, LibraryEntry entry, ReturnReport report)
    {
        var packing = entry.DispatchPacking.FirstOrDefault(p => p.MemberId == actor);
        var carried = new HashSet<string>(packing?.SupplyIds ?? []);
        bool shieldReadied = false;
        string? activeSword = null, issuedSword = null;
        foreach (var observation in report.Log.Where(o => o.Actor == actor))
        {
            if (observation.Action == "Died") break;
            if (observation is { Action: "RecoveredJournal", Value: int departure })
            {
                carried.Add(LostJournal.ItemId(departure));
                continue;
            }
            if (observation.Action == "RecoveredHoard")
            {
                carried.Add(RecoveredLoot.QuarryHoard.Id);
                continue;
            }
            if (observation.Subject is not { } item) continue;
            switch (observation.Action)
            {
                case "ReadiedShield":
                    shieldReadied = true;
                    carried.Add(item);
                    break;
                case "PackedShield":
                    shieldReadied = false;
                    carried.Add(item);
                    break;
                case "LitTorch":
                case "Used":
                case "Dropped":
                    carried.Remove(item);
                    if (item == activeSword) activeSword = null;
                    if (item == issuedSword) issuedSword = null;
                    if (PlaytestEconomy.SupplyKind(item) == TownFixtures.Shield.Id) shieldReadied = false;
                    break;
                case "EquippedIssuedSword":
                    issuedSword = activeSword = item;
                    carried.Add(item);
                    break;
                case "EquippedFoundSword":
                    activeSword = item;
                    carried.Add(item);
                    break;
                case "RepackedSword":
                    activeSword = issuedSword == item ? null : issuedSword;
                    carried.Add(item);
                    break;
                case "PackedFoundSword":
                case "RecoveredSmallSiteTreasure":
                case "PackedCoins":
                case "DungeonPickupTaken":
                    carried.Add(item);
                    break;
                case "DungeonPickupPlaced":
                case "DungeonPickupSpent":
                    carried.Remove(item);
                    break;
            }
        }
        return new([.. carried.Order()], shieldReadied, activeSword);
    }

    private static MemorialItem? FindLabel(string id, string actor, ReturnReport report, DungeonSite? dungeon)
    {
        MemorialItem Treasure(int silver) => new(id, new TreasureLoad(id, actor, silver).Label) { ArtKey = TreasureLoad.ArtKey };
        if (id == RecoveredLoot.QuarryHoard.Id) return Treasure(RecoveredLoot.QuarryHoard.SilverValue);
        if (id == RecoveredLoot.SmallSiteCoins.Id) return Treasure(RecoveredLoot.SmallSiteCoins.SilverValue);
        if (id == RecoveredLoot.SmallSiteCup.Id) return Treasure(RecoveredLoot.SmallSiteCup.SilverValue);

        // A death snapshot contains IDs only. Use its published account, never the private dungeon rolls.
        var taken = report.Log.LastOrDefault(o => o.Subject == id && o.Action is "PackedCoins" or "DungeonPickupTaken");
        if (taken is { Action: "PackedCoins", Value: int coins }) return Treasure(coins);
        if (dungeon == null || taken == null) return null;
        var find = dungeon.Pickups.FirstOrDefault(p => p.Id == id) ?? dungeon.ReportedFurnishingFind(taken);
        if (find == null) return null;
        if (LivingStatue.IsSwordOffering(find)) return new(id, find.Name) { ArtKey = "quarry-magic-sword" };
        if (find.Kind == "equipment") return new(id, find.Name);
        if (!dungeon.IsTaskItem(find)) return Treasure(taken.Value ?? find.Silver);

        // Named valuables retain their identity even when they share the treasure illustration.
        return new(id, find.Name)
        {
            ArtKey = id is "ktt-demo-blank" or "ktt-demo-silver-cuff" or "ktt-porter-belt" or "ktt-porter-sack"
                ? id : TreasureLoad.ArtKey
        };
    }

    private static MemorialItem Label(string id, Adventurer person, EquipmentCatalogue? catalogue)
    {
        var item = person.Equipped.FirstOrDefault(i => i.Id == id) ?? PlaytestEconomy.FindSupply(id);
        string? marketName = id.StartsWith("market-", System.StringComparison.Ordinal)
            ? catalogue?.Items.FirstOrDefault(offer => offer.Id == PlaytestEconomy.SupplyKind(id))?.Name : null;
        return new(id, item?.Name ?? marketName ?? (id switch
        {
            "quarry-magic-sword" => "Recovered magic sword",
            "holy-water" => "Holy water",
            _ when id.StartsWith("expedition-journal-", System.StringComparison.Ordinal) => "Expedition journal",
            _ => id
        }));
    }
}
