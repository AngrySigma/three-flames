using System;
using System.Linq;
using Godot;
using Tavern.Application;

namespace Tavern.Game;

public partial class TownScreen
{
    private enum WeaponType
    {
        MinorWeapons, SmallWeapons, MediumWeapons, GreatWeapons, Spears, Polearms,
        Pikes, Lances, Staves, WarFlails, Rapiers, MainGauches, Garrotes, Whips, Mancatchers, OtherWeapons
    }

    private WeaponType? smithyType;

    // Vogelfrei, Weapons/Melee Weapons.md, source rows 2–16 in the catalogue.
    // The player view carries stable IDs but not source rows. Silver changes
    // the material and price, not the type. Keep unfamiliar additions reachable.
    private static WeaponType SmithyType(string id) =>
        (id.StartsWith("silver-", StringComparison.Ordinal) ? id[7..] : id) switch
        {
            "belaying-pin" or "bollock-dagger" or "club" or "cudgel" or "dagger" or "hunting-knife" or
                "poniard" or "rondel" or "sap" or "stiletto" => WeaponType.MinorWeapons,
            "cutlass" or "falchion" or "hanger" or "hatchet" or "horsemans-axe" or "katzbalger" or
                "mace" or "messer" or "sailors-axe" or "short-sword" or "tomahawk" => WeaponType.SmallWeapons,
            "backsword" or "basket-hilt" or "bastard-sword" or "broadsword" or "estoc-or-tuck" or
                "horsemans-pick" or "morning-star" or "sabre" or "schiavona" or "sword" or "szabla" or
                "war-hammer" => WeaponType.MediumWeapons,
            "great-axe" or "maul" or "montante" or "sledge" or "two-handed-sword" or
                "zweihander" => WeaponType.GreatWeapons,
            "main-gauche" => WeaponType.MainGauches,
            "rapier" => WeaponType.Rapiers,
            "garrote-2h" => WeaponType.Garrotes,
            "whip" => WeaponType.Whips,
            "staff-2h" => WeaponType.Staves,
            "bear-spear" or "boar-spear" or "chauve-souris" or "corseque" or "half-pike" or "military-fork" or
                "partisan" or "ranseur" or "spear" or "spetum" or "spontoon" => WeaponType.Spears,
            "pike-2h" => WeaponType.Pikes,
            "bill" or "glaive" or "halberd" or "poleaxe" => WeaponType.Polearms,
            "lance-1-2h" => WeaponType.Lances,
            "war-flail-2h" => WeaponType.WarFlails,
            "mancatcher-2h" => WeaponType.Mancatchers,
            _ => WeaponType.OtherWeapons
        };

    private static string TypeName(WeaponType type) =>
        type == WeaponType.MainGauches ? "Main-gauches" : Words(type);

    private string CatalogueHeading(string seller) => smithyType is { } type ? TypeName(type) : seller;

    private EquipmentQuote[] DrawWeaponGroups(Control rows, EquipmentSellerView seller, EquipmentQuote[] matches)
    {
        // A search can narrow a group to one result without changing its navigation.
        var grouped = seller.Offers.GroupBy(q => SmithyType(q.Equipment.Id))
            .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet();
        var groups = matches.GroupBy(q => SmithyType(q.Equipment.Id))
            .Where(group => grouped.Contains(group.Key)).OrderBy(group => group.Key).ToArray();
        if (groups.Length == 0) return matches;

        RowTitle(rows, "Weapon types");
        var grid = new GridContainer { Columns = 2 };
        grid.AddThemeConstantOverride("h_separation", 8);
        grid.AddThemeConstantOverride("v_separation", 8);
        rows.AddChild(grid);
        foreach (var group in groups)
        {
            var name = TypeName(group.Key);
            var label = name.Replace(" Weapons", "", StringComparison.Ordinal);
            var button = ButtonFor(grid, $"{label} ({group.Count()})", () => Change(() =>
            {
                selectedMarketItem = null;
                smithyType = group.Key;
            }));
            button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            button.TooltipText = name;
            button.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        }
        var singles = matches.Where(q => !grouped.Contains(SmithyType(q.Equipment.Id))).ToArray();
        if (singles.Length > 0) RowTitle(rows, "Individual weapons");
        return singles;
    }
}
