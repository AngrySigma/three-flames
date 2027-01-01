using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Tavern.Core.Content;
using Tavern.Core.Simulation;

namespace Tavern.Core.Expeditions;

public enum StatueEnchantment { None, Regeneration, Fire, Haste, Mirror, Invulnerability, Reassembly }

internal enum StatueAttack
{
    Ordinary, Guard, Knight, Archer, Executioner, Priest, Astrologer, Witch,
    Hound, Goose, Charge, Venom, Roar, Raven, Headless, Scream,
    Hollow, Crush, Grapple, Reflect, Stair, Mimic, Grow
}

internal sealed record StatueSubject(string Name, string Weapon, int Die, string Style = "Ordinary",
    int Blows = 1, int Defence = 0)
{
    internal StatueAttack Attack { get; } = Enum.TryParse<StatueAttack>(Style, out var attack) &&
        Enum.GetName(attack) == Style ? attack : throw new JsonException($"Unknown statue style '{Style}'.");
}

internal sealed record StatueStone(string Name, [property: JsonRequired] int Armour, bool Splinters = false);

// Store the actual table results, including the wound roll. A room has its own dice stream.
public sealed record LivingStatue(int SubjectRoll, int DetailRoll, int MaterialRoll, int PreciousRoll,
    int SizeRoll, int Wounds, StatueEnchantment Enchantment, int TreasureRoll, int SpellRoll)
{
    private sealed record Subjects(StatueSubject[] Servants, StatueSubject[] Specialists, StatueSubject[] Animals,
        StatueSubject[] Grotesques, StatueSubject[] Abominations);
    private sealed record Scale(string Name, int Dice, [property: JsonRequired] int Damage);
    private sealed record Stones(StatueStone[] Materials, StatueStone[] Precious, Scale[] Sizes);
    private sealed record Reward(int Max, int Silver, string Name, bool MagicSword = false,
        string? Baths = null, string? Laundry = null);
    private sealed record DescriptionTable(string Description, string WeaponDetail, string OtherDetail,
        string[] Inspections, string[] Signs, Dictionary<string, string> Details);

    private static readonly Subjects Figures = LoadSubjects();
    private static readonly Stones Stone = LoadStones();
    private static readonly Reward[] Treasure = LoadTreasure();
    private static readonly int SwordValue = Treasure.Single(t => t.MagicSword).Silver;
    private static readonly DescriptionTable Text = LoadText();

    private static Subjects LoadSubjects()
    {
        const string path = "monsters/statue-subjects.json";
        var rows = GameData.Read<Subjects>(path);
        var names = new HashSet<string>();
        void Check(string group, StatueSubject[] entries, int count)
        {
            QuarryTable.Rows(path, group, entries, count, row =>
                QuarryTable.Word(row.Name) && names.Add(row.Name) && QuarryTable.Word(row.Weapon) &&
                row.Die is 4 or 6 or 8 or 10 or 12 && row.Blows is >= 1 and <= 4 && row.Defence is >= 0 and <= 8);
        }
        Check("servants", rows.Servants, 12);
        Check("specialists", rows.Specialists, 8);
        Check("animals", rows.Animals, 10);
        Check("grotesques", rows.Grotesques, 8);
        Check("abominations", rows.Abominations, 6);
        // Only these saved faces roll a spell or replace a redundant mirror enchantment.
        var all = rows.Servants.Concat(rows.Specialists).Concat(rows.Animals).Concat(rows.Grotesques).Concat(rows.Abominations);
        if (rows.Specialists[6].Attack != StatueAttack.Astrologer || rows.Abominations[2].Attack != StatueAttack.Reflect ||
            all.Count(row => row.Attack == StatueAttack.Astrologer) != 1 || all.Count(row => row.Attack == StatueAttack.Reflect) != 1)
            throw new InvalidDataException($"{path} requires Astrologer only at specialist 7 and Reflect only at abomination 3.");
        return rows;
    }

    private static Stones LoadStones()
    {
        const string path = "monsters/statue-materials.json";
        var rows = GameData.Read<Stones>(path);
        var names = new HashSet<string>();
        bool Valid(StatueStone row) => QuarryTable.Word(row.Name) && names.Add(row.Name) && row.Armour is >= 0 and <= 5;
        QuarryTable.Rows(path, "materials", rows.Materials, 12, Valid);
        QuarryTable.Rows(path, "precious", rows.Precious, 6, Valid);
        QuarryTable.Rows(path, "sizes", rows.Sizes, 6, row => QuarryTable.Word(row.Name) &&
            row.Dice is >= 1 and <= 8 && row.Damage is >= -1 and <= 3);
        return rows;
    }

    private static Reward[] LoadTreasure()
    {
        const string path = "monsters/statue-offerings.json";
        var rows = GameData.Read<Reward[]>(path);
        // A returned report identifies an offering by silver alone.
        QuarryTable.Rows(path, "offerings", rows, 8, row => QuarryTable.Word(row.Name) && row.Silver > 0 &&
            row.Max >= 6 && (row.Max == 140 ? QuarryTable.Word(row.Baths) && QuarryTable.Word(row.Laundry) :
                row.Baths == null && row.Laundry == null));
        if (rows[^1].Max != 140 || rows.Count(t => t.MagicSword) != 1 ||
            rows.Select(t => t.Silver).Distinct().Count() != rows.Length ||
            rows.Zip(rows.Skip(1)).Any(pair => pair.First.Max >= pair.Second.Max))
            throw new InvalidDataException($"{path} needs increasing maxima through 140, unique prices and one magic sword.");
        return rows;
    }

    private static DescriptionTable LoadText()
    {
        const string path = "monsters/statue-text.json";
        var text = GameData.Read<DescriptionTable>(path);
        QuarryTable.Rows(path, "inspections", text.Inspections, 5, QuarryTable.Word);
        QuarryTable.Rows(path, "signs", text.Signs, 6, QuarryTable.Word);
        QuarryTable.Template(path, text.Description, "{size}", "{material}", "{subject}", "{detail}");
        QuarryTable.Template(path, text.WeaponDetail, "{weapon}");
        if (!QuarryTable.Word(text.OtherDetail) || text.Details == null ||
            text.Details.Any(pair => !Enum.TryParse<StatueAttack>(pair.Key, out var style) ||
                Enum.GetName(style) != pair.Key || !QuarryTable.Word(pair.Value)))
            throw new InvalidDataException($"{path} requires nonempty details keyed by statue style.");
        return text;
    }

    internal StatueSubject Subject => SubjectRoll switch
    {
        <= 8 => Figures.Servants[DetailRoll - 1], <= 16 => Figures.Specialists[SubjectRoll - 9],
        <= 18 => Figures.Animals[DetailRoll - 1], 19 => Figures.Grotesques[DetailRoll - 1],
        _ => Figures.Abominations[DetailRoll - 1]
    };

    internal StatueStone Material => MaterialRoll == 20 ? Stone.Precious[PreciousRoll - 1] :
        Stone.Materials[MaterialRoll switch
        {
            1 => 0, 2 => 1, <= 4 => 2, <= 6 => 3, <= 10 => 4, <= 12 => 5, <= 14 => 6, _ => MaterialRoll - 8
        }];

    private static Scale Size(int roll) => Stone.Sizes[roll switch
    {
        <= 2 => 0, <= 5 => 1, <= 16 => 2, <= 18 => 3, 19 => 4, _ => 5
    }];

    [JsonIgnore] public int HitDice => Size(SizeRoll).Dice;
    internal int DamageBonus => Size(SizeRoll).Damage;
    [JsonIgnore] public int MaxAttacks => (Subject.Attack switch
    {
        StatueAttack.Grow or StatueAttack.Mimic or StatueAttack.Crush => 4,
        _ => Subject.Blows
    }) + (Enchantment == StatueEnchantment.Haste ? 1 : 0);
    internal bool MagicOnly => Enchantment == StatueEnchantment.Invulnerability;
    internal bool Reflects => Enchantment == StatueEnchantment.Mirror || Subject.Attack == StatueAttack.Reflect;

    public static LivingStatue Roll(ref Dice dice)
    {
        int subject = dice.Roll(20);
        int detail = subject switch
        {
            <= 8 => dice.Roll(12), <= 16 => 0, <= 18 => dice.Roll(10), 19 => dice.Roll(8), _ => dice.Roll(6)
        };
        int material = dice.Roll(20), precious = material == 20 ? dice.Roll(6) : 0;
        int size = dice.Roll(20), hd = Size(size).Dice, wounds = 0;
        for (int i = 0; i < hd; i++) wounds += dice.Roll(hd == 1 ? 4 : 6);
        if (material == 2) wounds = Math.Max(1, wounds / 2);
        var enchantment = dice.Roll(6) == 1 ? (StatueEnchantment)dice.Roll(6) : StatueEnchantment.None;
        if (subject == 20 && detail == 3 && enchantment == StatueEnchantment.Mirror)
            enchantment = StatueEnchantment.Regeneration;
        return new(subject, detail, material, precious, size, wounds, enchantment, dice.Roll(100),
            subject == 15 ? dice.Roll(3) : 0);
    }

    // Bonus shifts the percentile, never the price. Leave room above 100 for exceptional finds.
    [JsonIgnore] public int Silver => Array.Find(Treasure, t => TreasureRoll + 5 * HitDice <= t.Max)?.Silver ?? 0;
    internal LootKind Loot => Silver == SwordValue ? LootKind.MagicSword : LootKind.Valuable;
    public static bool IsSwordOffering(DungeonPickup find) => find.Silver == SwordValue &&
        DungeonFurnishing.IsFirstPassRoom(find.Room) && find.Id == DungeonFurnishing.SlotId(find.Room) + "-offering";
    internal static DungeonPickup? Offering(string room, int silver)
    {
        foreach (var t in Treasure)
            if (t.Silver == silver)
            {
                string name = room switch
                {
                    "ktt-baths" => t.Baths ?? t.Name,
                    "ktt-laundry" => t.Laundry ?? t.Name,
                    _ => t.Name
                };
                return new(DungeonFurnishing.SlotId(room) + "-offering", name, room, silver, Hidden: true, Kind: "valuable");
            }
        return null;
    }

    internal DungeonOpponent Opponent(string id) => new(id, "the " + Material.Name + " " + Subject.Name, HitDice,
        0, Wounds, Subject.Defence + (PreciousRoll == 4 ? 2 : 0),
        Material.Armour + (Subject.Attack == StatueAttack.Knight ? 1 : 0), Subject.Die, 12) { Persistent = true };

    private static string Indefinite(string noun) => ("aeiou".Contains(noun[0]) ? "an " : "a ") + noun;
    internal string Description
    {
        get
        {
            if (!Text.Details.TryGetValue(Subject.Style, out string? detail))
                detail = SubjectRoll <= 16 ? Text.WeaponDetail.Replace("{weapon}", Subject.Weapon) : Text.OtherDetail;
            return Text.Description.Replace("{size}", Indefinite(Size(SizeRoll).Name))
                .Replace("{material}", Material.Name).Replace("{subject}", Indefinite(Subject.Name))
                .Replace("{detail}", detail);
        }
    }

    internal string Inspection => Text.Inspections[SubjectRoll switch
    {
        <= 8 => 0, <= 13 => 1, <= 16 => 2, <= 18 => 3, _ => 4
    }];

    internal string Sign => Enchantment is >= StatueEnchantment.Regeneration and <= StatueEnchantment.Reassembly
        ? Text.Signs[(int)Enchantment - 1]
        : throw new InvalidOperationException("An ordinary statue has no enchantment.");
}
