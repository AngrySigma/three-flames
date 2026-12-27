using System;
using System.Text.Json.Serialization;
using Tavern.Core.Simulation;

namespace Tavern.Core.Expeditions;

public enum StatueEnchantment { None, Regeneration, Fire, Haste, Mirror, Invulnerability, Reassembly }

internal enum StatueAttack
{
    Ordinary, Guard, Knight, Archer, Executioner, Priest, Astrologer, Witch,
    Hound, Goose, Charge, Venom, Roar, Raven, Headless, Scream,
    Hollow, Crush, Grapple, Reflect, Stair, Mimic, Grow
}

internal sealed record StatueSubject(string Name, string Weapon, int Die, StatueAttack Attack = StatueAttack.Ordinary,
    int Blows = 1, int Defence = 0);
internal sealed record StatueStone(string Name, int Armour, bool Splinters = false);

// Store the actual table results, including the wound roll. A room has its own dice stream.
public sealed record LivingStatue(int SubjectRoll, int DetailRoll, int MaterialRoll, int PreciousRoll,
    int SizeRoll, int Wounds, StatueEnchantment Enchantment, int TreasureRoll, int SpellRoll)
{
    private static readonly StatueSubject[] Servants =
    [
        new("cook", "cleaver", 8), new("kitchen boy", "skewer", 4), new("maid", "broom", 4),
        new("butler", "cane", 6), new("cupbearer", "goblet", 4), new("laundress", "smoothing block", 8),
        new("barber", "razor", 6), new("tailor", "shears", 6), new("cobbler", "hammer", 6),
        new("musician", "lute", 4), new("stablemaster", "whip", 4), new("jester", "clubs", 4, Blows: 2)
    ];
    private static readonly StatueSubject[] Specialists =
    [
        new("guard", "spear", 8, StatueAttack.Guard), new("man-at-arms", "sword", 8, Defence: 2),
        new("knight", "greatsword", 10, StatueAttack.Knight), new("archer", "bow", 6, StatueAttack.Archer),
        new("executioner", "axe", 12, StatueAttack.Executioner), new("priest", "mace", 6, StatueAttack.Priest),
        new("astrologer", "staff", 6, StatueAttack.Astrologer), new("witch", "claws", 4, StatueAttack.Witch)
    ];
    private static readonly StatueSubject[] Animals =
    [
        new("hound", "teeth", 6, StatueAttack.Hound), new("cat", "claws", 4, Defence: 3),
        new("goose", "beak", 4, StatueAttack.Goose), new("boar", "tusks", 8, StatueAttack.Charge),
        new("horse", "hooves", 8, StatueAttack.Charge), new("stag", "antlers", 8, StatueAttack.Charge),
        new("serpent", "fangs", 4, StatueAttack.Venom), new("bear", "claws", 6, Blows: 2),
        new("lion", "jaws", 8, StatueAttack.Roar), new("raven", "beak", 4, StatueAttack.Raven, Defence: 2)
    ];
    private static readonly StatueSubject[] Grotesques =
    [
        new("two-headed servant", "fists", 6, Blows: 2), new("headless knight", "sword", 8, StatueAttack.Headless),
        new("six-armed woman", "knives", 4, Blows: 3), new("man walking on his hands", "heels", 6, Defence: 3),
        new("hound with a human face", "teeth", 6, StatueAttack.Roar),
        new("winged child", "darts", 4, StatueAttack.Archer, Defence: 2),
        new("choir of faces on one body", "mouths", 4, StatueAttack.Scream),
        new("hollow giant", "fists", 8, StatueAttack.Hollow)
    ];
    private static readonly StatueSubject[] Abominations =
    [
        new("malformed cube", "rolling face", 8, StatueAttack.Crush),
        new("knot of limbs", "grasping hands", 4, StatueAttack.Grapple, 2),
        new("perfect sphere", "smooth flank", 8, StatueAttack.Reflect),
        new("staircase leading into itself", "folding steps", 6, StatueAttack.Stair),
        new("copy of the whole party", "borrowed weapons", 6, StatueAttack.Mimic),
        new("unfinished creature", "new limbs", 4, StatueAttack.Grow)
    ];

    internal StatueSubject Subject => SubjectRoll switch
    {
        <= 8 => Servants[DetailRoll - 1], <= 16 => Specialists[SubjectRoll - 9],
        <= 18 => Animals[DetailRoll - 1], 19 => Grotesques[DetailRoll - 1], _ => Abominations[DetailRoll - 1]
    };

    private static readonly StatueStone[] Materials =
    [
        new("wax", 0), new("plaster", 0), new("wood", 0), new("terracotta", 1), new("limestone", 1),
        new("sandstone", 1), new("marble", 2), new("granite", 2), new("basalt", 3), new("obsidian", 1, Splinters: true),
        new("bronze", 3), new("iron", 4)
    ];
    private static readonly StatueStone[] Precious =
    [
        new("ivory", 1), new("silver", 2), new("jade", 2), new("rock crystal", 1),
        new("gold", 1), new("black metal", 4)
    ];
    internal StatueStone Material => MaterialRoll == 20 ? Precious[PreciousRoll - 1] :
        Materials[MaterialRoll switch
        {
            1 => 0, 2 => 1, <= 4 => 2, <= 6 => 3, <= 10 => 4, <= 12 => 5, <= 14 => 6, _ => MaterialRoll - 8
        }];

    private static (string Name, int Dice, int Damage) Size(int roll) => roll switch
    {
        <= 2 => ("miniature", 1, -1), <= 5 => ("half-sized", 2, 0), <= 16 => ("human-sized", 3, 0),
        <= 18 => ("oversized", 4, 1), 19 => ("enormous", 6, 2), _ => ("monumental", 8, 3)
    };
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
    private const int SwordValue = 240;
    private static readonly (int Max, int Value, string Name)[] Treasure =
    [
        (35, 10, "a pierced silver penny"), (55, 20, "a silver crescent clasp"),
        (75, 35, "a chain of silver rings"), (90, 60, "a gilt medallion"),
        (105, 100, "a brooch set with garnets"), (115, 160, "a golden reliquary"),
        (125, SwordValue, "an enchanted sword with a star in the blade"), (140, 400, "a ruby the size of a hen’s egg")
    ];
    [JsonIgnore] public int Silver => Array.Find(Treasure, t => TreasureRoll + 5 * HitDice <= t.Max).Value;
    internal LootKind Loot => Silver == SwordValue ? LootKind.MagicSword : LootKind.Valuable;
    public static bool IsSwordOffering(DungeonPickup find) => find.Silver == SwordValue &&
        DungeonFurnishing.IsFirstPassRoom(find.Room) && find.Id == DungeonFurnishing.SlotId(find.Room) + "-offering";
    internal static DungeonPickup? Offering(string room, int silver)
    {
        foreach (var t in Treasure)
            if (t.Value == silver)
            {
                string name = (t.Max, room) switch
                {
                    (140, "ktt-baths") => "the silver chariot of the bath races",
                    (140, "ktt-laundry") => "a coronation robe sewn with pearls",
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
            string detail = Subject.Attack switch
            {
                StatueAttack.Crush => "We counted seven faces. We counted them twice.",
                StatueAttack.Mimic => "Even the packs were ours.",
                StatueAttack.Stair => "The lowest step came out above the highest.",
                StatueAttack.Grow => "A row of sockets ran down its spine.",
                StatueAttack.Hollow => "Something rattled inside its chest.",
                StatueAttack.Goose => "The beak stood open as if to raise the alarm.",
                StatueAttack.Astrologer => "The stars on the staff formed a second, smaller sky.",
                StatueAttack.Priest => "The words of a blessing ran backwards around the base.",
                StatueAttack.Witch => "Its lips were parted over a row of pointed teeth.",
                StatueAttack.Archer => "The drawn bow pointed over our heads.",
                StatueAttack.Reflect => "We could see our backs in it.",
                _ when SubjectRoll <= 16 => $"The {Subject.Weapon} looked well used.",
                _ => "Deep scratches surrounded its base."
            };
            return $"We found {Indefinite(Size(SizeRoll).Name)} {Material.Name} statue of {Indefinite(Subject.Name)}. {detail}";
        }
    }

    internal string Inspection => SubjectRoll switch
    {
        <= 8 => "Under the dust we found the household mark on the tool.",
        <= 13 => "The pedestal was chipped along the reach of the weapon.",
        <= 16 => "The letters of a spell ran around the figure’s base.",
        <= 18 => "There were tracks in the dust matching the creature on the pedestal.",
        _ => "The joints ran deeper than the chisel marks. There was a hollow behind them."
    };
    internal string Sign => Enchantment switch
    {
        StatueEnchantment.Regeneration => "A crack closed as we watched.",
        StatueEnchantment.Fire => "The air shimmered with heat around it.",
        StatueEnchantment.Haste => "Its shadow made two movements for every flicker of the flame.",
        StatueEnchantment.Mirror => "Our reflections drew their bows against us.",
        StatueEnchantment.Invulnerability => "A broken blade lay at its feet. There was no mark on the statue.",
        StatueEnchantment.Reassembly => "Loose chips crept back into the joints.",
        _ => throw new InvalidOperationException("An ordinary statue has no enchantment.")
    };
}
