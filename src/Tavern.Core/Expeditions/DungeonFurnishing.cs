using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using Tavern.Core.Content;
using Tavern.Core.Simulation;

namespace Tavern.Core.Expeditions;

// The assigned rows are private world state. The loop, pocket and claimant
// can change on subsequent visits without re-rolling the furnishing.
public sealed record DungeonFurnishing(string Room, int CategoryRoll, int A, int B, int RawC, int C,
    int RawD, int D, int E, int F, int SpecialRoll, int Special)
{
    public bool Open { get; init; }
    public bool Rang { get; init; }
    public bool PocketExposed { get; init; }
    public bool ReceiptExposed { get; init; }
    public int? Claim { get; init; }
    public string? Claimant { get; init; }
    // Absent for unclaimed finds, old claims and thefts with the wrist bound.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? StatueWounds { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LivingStatue? Living { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? BrokenAt { get; init; }

    private const int LegacyWounds = 6;
    internal bool GuardsFind => Statue && (!Occupied || Open) && Claim == null;
    internal DungeonOpponent StatueOpponent() => Living?.Opponent(Id) ?? new DungeonOpponent(Id, "the statue of the " + Words.Jobs[A - 1],
        HitDice: 1, Stamina: 0, Wounds: LegacyWounds, Defence: 0, Armour: 1, DamageDie: 6, Morale: 12)
        { Persistent = true };

    [JsonIgnore] public string Id => SlotId(Room);
    [JsonIgnore] public bool Picture => Living == null && CategoryRoll is >= 1 and <= 3;
    [JsonIgnore] public bool Statue => Living != null || CategoryRoll is 4 or 5;
    [JsonIgnore] public bool Occupied => Statue && C is 5 or 6;
    [JsonIgnore] public bool MovingLoop => Occupied || Special == 1;
    [JsonIgnore] public bool HasPocket => Special == 3 || Special == 0 && (F != 2 || D == 5);
    [JsonIgnore] public string DisplayId => Special is > 0 and < 6 ? SpecialId(Special) : Id;
    [JsonIgnore] public DungeonPickup? Find => Living != null ? LivingStatue.Offering(Room, Living.Silver) :
        Special == 3 ? MakeFind(SpecialId(3) + "-find", Room, 7) :
        Special == 0 && F >= 4 ? MakeFind(Id + "-find", Room, 7 * (F - 3)) : null;

    internal static bool IsFirstPassRoom(string room) => room is "ktt-cloakroom" or "ktt-baths" or "ktt-laundry";
    internal static string SlotId(string room) => "ktt-table-" + room[4..];

    private static string SpecialId(int special) => "ktt-special-" + (special switch
    {
        1 => "bell-tester", 2 => "last-heat", 3 => "spare-number", 4 => "rehearsal-strip", 5 => "missing-stitch",
        _ => throw new ArgumentOutOfRangeException(nameof(special))
    });

    private static int ResolveC(string room, bool statue, int material, int activity) =>
        statue && activity >= 5 && (material != 6 || room is not ("ktt-laundry" or "ktt-fitting-bench" or "ktt-wardrobe")) ? 2 : activity;

    private static int ResolveD(int material, int magic) => magic switch
    {
        4 when material is not (2 or 4) => 1,
        5 when material is not (3 or 5) => 1,
        _ => magic
    };

    // Each room has a private result. The chipped bell can occur only once.
    public static int RoomSpecial(string room, int roll, IEnumerable<int> reserved)
    {
        if (roll is < 1 or > 6) throw new ArgumentOutOfRangeException(nameof(roll));
        if (room == null || !Specials.Choices.TryGetValue(room, out var choices))
            throw new ArgumentOutOfRangeException(nameof(room));
        var available = choices.Except(reserved).ToArray();
        return available[(roll - 1) % available.Length];
    }

    private static int ResolveSpecial(string room, int roll, IEnumerable<int> reserved) =>
        reserved.Contains(roll) ? 6 : roll switch
        {
            1 when room is "ktt-laundry" or "ktt-fitting-bench" => 1,
            2 when room == "ktt-baths" => 2,
            3 when room == "ktt-cloakroom" => 3,
            4 when room == "ktt-wardrobe" => 4,
            5 when room is "ktt-laundry" or "ktt-fitting-bench" or "ktt-wardrobe" => 5,
            _ => 6
        };

    private static Dice RoomDice(string room, ulong campaignSeed) => new(campaignSeed ^ (room switch
    {
        "ktt-cloakroom" => 0xA0761D6478BD642FUL,
        "ktt-baths" => 0xE7037ED1A0B428DBUL,
        "ktt-laundry" => 0x8EBC6AF09C88C6E3UL,
        _ => throw new InvalidOperationException("Unknown quarry furnishing slot.")
    }));

    internal static DungeonFurnishing Roll(string room, ulong campaignSeed, IEnumerable<DungeonFurnishing> assigned, bool living, bool roomSpecials)
    {
        var dice = RoomDice(room, campaignSeed);
        int category = dice.Roll(6);
        if (category == 6)
        {
            int roll = dice.Roll(6);
            var reserved = assigned.Select(f => f.Special);
            int special = roomSpecials ? RoomSpecial(room, roll, reserved) : ResolveSpecial(room, roll, reserved);
            return new(room, category, 0, 0, 0, 0, 0, 0, 0, 0, roll, special);
        }
        if (living && category >= 3)
            return new(room, category, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0) { Living = LivingStatue.Roll(ref dice) };
        int a = dice.Roll(6), b = dice.Roll(6), rawC = dice.Roll(6), rawD = dice.Roll(6), e = dice.Roll(6), f = dice.Roll(6);
        int c = ResolveC(room, category >= 4, b, rawC), d = ResolveD(b, rawD);
        return new(room, category, a, b, rawC, c, rawD, d, e, f, 0, 0)
            { Open = category >= 4 && b == 6 && c != 5 };
    }

    internal bool IsValid(IEnumerable<int> reserved, int departureTick, bool living, ulong campaignSeed, bool roomSpecials)
    {
        if (CategoryRoll is < 1 or > 6) return false;
        // A saved slot must match the room roll used for contact before first illumination.
        var dice = RoomDice(Room, campaignSeed);
        if (living && dice.Roll(6) != CategoryRoll) return false;
        if (living && CategoryRoll is >= 3 and <= 5)
        {
            if (Living == null || Living != LivingStatue.Roll(ref dice) ||
                A != 0 || B != 0 || RawC != 0 || C != 0 || RawD != 0 || D != 0 || E != 0 || F != 0 ||
                SpecialRoll != 0 || Special != 0 || (StatueWounds == null) != (Claim == null) ||
                BrokenAt != null && (Living.Enchantment != StatueEnchantment.Reassembly || Claim == null) ||
                Living.Enchantment == StatueEnchantment.Reassembly && StatueWounds == 0 && BrokenAt == null ||
                BrokenAt < Claim) return false;
        }
        else if (Living != null || BrokenAt != null) return false;
        else if (CategoryRoll == 6)
        {
            if (A != 0 || B != 0 || RawC != 0 || C != 0 || RawD != 0 || D != 0 || E != 0 || F != 0 ||
                SpecialRoll is < 1 or > 6) return false;
            if (roomSpecials)
            {
                if (!living || SpecialRoll != dice.Roll(6) || Special != RoomSpecial(Room, SpecialRoll, reserved)) return false;
            }
            else if (Special != ResolveSpecial(Room, SpecialRoll, reserved)) return false;
        }
        else if (new[] { A, B, RawC, RawD, E, F }.Any(r => r is < 1 or > 6) || Special != 0 || SpecialRoll != 0 ||
            C != ResolveC(Room, Statue, B, RawC) || D != ResolveD(B, RawD)) return false;
        if (StatueWounds is { } wounds && (!Statue || Claim == null || wounds < 0 || wounds > (Living?.Wounds ?? LegacyWounds)) ||
            !MovingLoop && Open != (Statue && B == 6) || Rang && Special != 1 || Special == 1 && Open && !Rang ||
            PocketExposed && !HasPocket || ReceiptExposed && Special != 5 || (Claim == null) != (Claimant == null) ||
            Claim is { } claim && (claim <= 0 || claim > departureTick || Find == null || !PocketExposed || string.IsNullOrWhiteSpace(Claimant))) return false;
        return true;
    }

    internal static DungeonPickup? ReportedFind(Observation observation)
    {
        if (observation.Subject == SlotId(observation.Location) + "-offering" && observation.Value is int value)
            return LivingStatue.Offering(observation.Location, value);
        if (observation.Value is not (7 or 14 or 21) || observation.Subject == null) return null;
        string expected = SlotId(observation.Location) + "-find";
        if (observation.Subject == expected || observation.Location == "ktt-cloakroom" &&
            observation.Subject == SpecialId(3) + "-find" && observation.Value == 7)
            return MakeFind(observation.Subject, observation.Location, observation.Value.Value);
        return null;
    }

    private static DungeonPickup MakeFind(string id, string room, int silver) => new(id, silver switch
    {
        7 when id == SpecialId(3) + "-find" => Specials.Deposit,
        7 => Specials.Payment,
        14 => Specials.Clasp,
        _ => Specials.Pieces
    }, room, silver, Hidden: true, Kind: "valuable");

    internal string ArrivalText(bool first)
    {
        if (Living != null) return StatueWounds switch
        {
            0 => Words.LivingBroken.Replace("{subject}", Living.Subject.Name),
            > 0 => Words.LivingMoving.Replace("{material}", Living.Material.Name).Replace("{subject}", Living.Subject.Name),
            _ => Living.Description
        };
        if (StatueWounds == 0) return Words.Broken.Replace("{job}", Words.Jobs[A - 1]);
        if (StatueWounds > 0) return Words.Standing.Replace("{job}", Words.Jobs[A - 1]);
        if (Special != 0)
            return Special switch
            {
                1 => (Open ? Specials.BellOpen : Specials.BellClosed) + " " + Specials.SideCatch +
                    (Rang ? " " + Specials.Muffled : ""),
                2 => Specials.Horse,
                3 => Specials.Numbers + " " + (PocketExposed ? Specials.Lifted : Specials.Crooked),
                4 => Specials.Attendant,
                5 => Specials.Stitch + (ReceiptExposed ? " " + Specials.Receipt : ""),
                _ => Specials.Swatch
            };

        string activity = Picture ? Words.PictureActivity[C - 1] : Occupied ?
            (Open ? Words.Working : Words.Held) :
            (F >= 4 ? Words.Figure : Words.Practice) + " " + Words.StatueActivity[C - 1];
        string material = (Picture ? Words.PictureMaterial : Words.StatueMaterial)[B - 1];
        if (Statue && B == 6) material += " " + (Open ? Words.LoopOpen : Words.LoopClosed);
        if (Occupied) activity += " " + Words.Sweep;
        string reaction = Occupied ? OccupiedReaction(first) : first && E == 3 ? Words.FirstFlake : Words.EmptyReaction[E - 1];
        return (Picture ? Words.PictureSubject : Words.StatueSubject)[A - 1] + " " + material + " " + activity + " " + reaction;
    }

    private string OccupiedReaction(bool first) => E switch
    {
        1 when !Open => Words.ClosedReaction[0],
        2 when first => Open ? Words.FirstTick : Words.FirstClosedTick,
        2 when !Open => Words.ClosedReaction[1],
        3 when first => Words.FirstDryFlake,
        6 when !Open => Words.ClosedReaction[2],
        _ => Words.OccupiedReaction[E - 1]
    };

    internal string ExaminationText() => Living?.Inspection ?? Words.Examination[D is >= 2 and <= 6 ? D - 1 : 0];
    internal string LabelText() => Words.Label.Replace("{job}", Words.Jobs[A - 1]);
    internal string TallyText() => Words.Tally;

    internal string SpecialExaminationText() => Special switch
    {
        2 => Specials.HorseNote,
        4 => Specials.AttendantNote,
        5 => Specials.StitchNote,
        _ => Specials.SwatchNote
    };

    private sealed record FurnishingText(string[] Jobs, string[] PictureSubject, string[] StatueSubject,
        string[] PictureMaterial, string[] StatueMaterial, string[] PictureActivity, string[] StatueActivity,
        string[] Examination, string[] EmptyReaction, string FirstFlake, string[] OccupiedReaction,
        string[] ClosedReaction, string FirstTick, string FirstClosedTick, string FirstDryFlake,
        string Working, string Held, string Figure, string Practice, string LoopOpen, string LoopClosed,
        string Sweep, string Broken, string Standing, string LivingBroken, string LivingMoving, string Label, string Tally);

    private sealed record SpecialText(Dictionary<string, int[]> Choices,
        string BellOpen, string BellClosed, string SideCatch, string Muffled,
        string Horse, string Numbers, string Lifted, string Crooked, string Attendant, string Stitch, string Receipt,
        string Swatch, string HorseNote, string AttendantNote, string StitchNote, string SwatchNote,
        string Deposit, string Payment, string Clasp, string Pieces);

    private static readonly FurnishingText Words = LoadWords();
    private static readonly SpecialText Specials = LoadSpecials();

    private static FurnishingText LoadWords()
    {
        const string path = "encounters/quarry-furnishings.json";
        var text = GameData.Read<FurnishingText>(path);
        void Check(string field, string[] rows, int count = 6) => QuarryTable.Rows(path, field, rows, count, QuarryTable.Word);
        Check("jobs", text.Jobs);
        Check("picture_subject", text.PictureSubject);
        Check("statue_subject", text.StatueSubject);
        Check("picture_material", text.PictureMaterial);
        Check("statue_material", text.StatueMaterial);
        Check("picture_activity", text.PictureActivity);
        Check("statue_activity", text.StatueActivity, 4);
        Check("examination", text.Examination);
        Check("empty_reaction", text.EmptyReaction);
        Check("occupied_reaction", text.OccupiedReaction);
        Check("closed_reaction", text.ClosedReaction, 3);
        QuarryTable.Template(path, text.Broken, "{job}");
        QuarryTable.Template(path, text.Standing, "{job}");
        QuarryTable.Template(path, text.Label, "{job}");
        QuarryTable.Template(path, text.LivingBroken, "{subject}");
        QuarryTable.Template(path, text.LivingMoving, "{material}", "{subject}");
        QuarryTable.Lines(path, text.FirstFlake, text.FirstTick, text.FirstClosedTick, text.FirstDryFlake,
            text.Working, text.Held, text.Figure, text.Practice, text.LoopOpen, text.LoopClosed, text.Sweep, text.Tally);
        return text;
    }

    private static SpecialText LoadSpecials()
    {
        const string path = "encounters/quarry-specials.json";
        var text = GameData.Read<SpecialText>(path);
        // Each choice must have a matching room action. Only the bell can be shared.
        if (text.Choices == null || text.Choices.Count != 3 || text.Choices.Any(pair =>
                pair.Value is not { Length: 2 } || pair.Key switch
                {
                    "ktt-cloakroom" => pair.Value is not ([4, 3] or [3, 4]),
                    "ktt-baths" => pair.Value is not ([1, 2] or [2, 1]),
                    "ktt-laundry" => pair.Value is not ([1, 5] or [5, 1]),
                    _ => true
                }))
            throw new InvalidDataException($"{path} requires two compatible choices per quarry room.");
        QuarryTable.Lines(path, text.BellOpen, text.BellClosed, text.SideCatch, text.Muffled, text.Horse,
            text.Numbers, text.Lifted, text.Crooked, text.Attendant, text.Stitch, text.Receipt,
            text.Swatch, text.HorseNote, text.AttendantNote, text.StitchNote, text.SwatchNote,
            text.Deposit, text.Payment, text.Clasp, text.Pieces);
        return text;
    }
}

// Saved faces index these tables directly. Check them once when the resources load.
internal static class QuarryTable
{
    internal static bool Word(string? value) => !string.IsNullOrWhiteSpace(value) &&
        value == value.Trim() && value.IndexOfAny(['{', '}']) < 0;

    internal static void Lines(string path, params string[] lines)
    {
        if (!lines.All(Word)) throw new InvalidDataException($"{path} has missing or invalid text.");
    }

    internal static void Template(string path, string value, params string[] tokens)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Trim() != value)
            throw new InvalidDataException($"{path} has an empty or untrimmed template.");
        foreach (string token in tokens)
        {
            if (!value.Contains(token)) throw new InvalidDataException($"{path} lacks {token} in '{value}'.");
            value = value.Replace(token, "");
        }
        if (value.IndexOfAny(['{', '}']) >= 0)
            throw new InvalidDataException($"{path} has an unknown placeholder in '{value}'.");
    }

    internal static void Rows<T>(string path, string field, T[] rows, int count, Func<T, bool> valid)
    {
        if (rows == null || rows.Length != count)
            throw new InvalidDataException($"{path} requires {count} entries in {field}.");
        for (int i = 0; i < rows.Length; i++)
            if (rows[i] == null || !valid(rows[i]))
                throw new InvalidDataException($"{path} invalid {field} entry {i + 1}.");
    }
}
