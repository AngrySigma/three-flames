using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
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
    internal DungeonOpponent StatueOpponent() => Living?.Opponent(Id) ?? new DungeonOpponent(Id, "the statue of the " + Jobs[A - 1],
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
        int[] choices = room switch
        {
            "ktt-cloakroom" => [4, 3],
            "ktt-baths" => [1, 2],
            "ktt-laundry" => [1, 5],
            _ => throw new ArgumentOutOfRangeException(nameof(room))
        };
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
        7 when id == SpecialId(3) + "-find" => "a silver deposit jeton with the superseded number",
        7 => "a copper-edged silver payment jeton",
        14 => "a silver crescent clasp beside a blue collar strip",
        _ => "three silver workshop pay pieces in a waxed wrapper"
    }, room, silver, Hidden: true, Kind: "valuable");

    internal string ArrivalText(bool first)
    {
        if (Living != null) return StatueWounds switch
        {
            0 => $"The {Living.Subject.Name} lay in pieces.",
            > 0 => $"The {Living.Material.Name} {Living.Subject.Name} was still moving.",
            _ => Living.Description
        };
        if (StatueWounds == 0) return "The statue of the " + Jobs[A - 1] + " lies broken in its recess.";
        if (StatueWounds > 0) return "The statue of the " + Jobs[A - 1] + " still stands over the empty pocket.";
        if (Special != 0)
            return Special switch
            {
                1 => (Open ? "A stone finger taps a chipped bell in a shallow bay. The loop stands open." :
                    "A silver loop pins a stone finger over a chipped service bell in a shallow bay.") +
                    " The side catch is clear." + (Rang ? " The cracked rim rests against the base, muffling its taps." : ""),
                2 => "A painted white horse is marked as a loser beneath a row of winning scratches.",
                3 => "Two cupboard numbers have been painted on the same hook. " + (PocketExposed ?
                    "The crooked number strip is lifted away from its opening." : "A crooked number strip hangs beside them."),
                4 => "A painted attendant watches a server's hand while another figure bows.",
                5 => "A row of sewing holes ends abruptly at a patch cut from blue collar cloth." +
                    (ReceiptExposed ? " The linen pattern has been lifted, leaving a receipt visible." : ""),
                _ => "A fitted soapstone swatch carries the mason's incomplete stroke and a score through it."
            };

        string activity = Picture ? PictureActivity[C - 1] : Occupied ?
            (Open ? "It repeats the short work movement within the recess." : "The occupied figure's distal hand is held still by a closed loop.") :
            (F >= 4 ? "The figure " : "The empty practice figure ") + StatueActivity[C - 1];
        string material = (Picture ? PictureMaterial : StatueMaterial)[B - 1];
        if (Statue && B == 6) material += Open ? " The fitted silver loop stands open on the cradle." : " The fitted silver loop crosses the working wrist.";
        if (Occupied) activity += " A hand-width polished sweep line and the side release catch are clear. The stroke reaches only the workpiece on the base.";
        string reaction = Occupied ? OccupiedReaction(first) : EmptyReaction(first);
        return (Picture ? PictureSubject : StatueSubject)[A - 1] + " " + material + " " + activity + " " + reaction;
    }

    private string EmptyReaction(bool first) => E switch
    {
        1 => "The outline stays steady and silent.",
        2 => "Our upright light picks out the held detail and a scrape below the niche.",
        3 when first => "A loose edge of lime or chalk catches the light beside the subject.",
        3 => "Lime and chalk mark the edge beside the subject.",
        4 => "Side light shows the stop at the edge of the depicted reach.",
        5 => "A mason's tally notch is clear beside the task.",
        _ => "Wear marks the path from the tool to the workpiece."
    };

    private string OccupiedReaction(bool first) => E switch
    {
        1 => Open ? "It keeps its rhythm." : "It remains arrested under the loop.",
        2 when first => Open ? "The workpiece ticks against its stop." : "The closed loop ticks under strain.",
        2 => Open ? "The workpiece rests at its stop between strokes." : "The closed loop still holds the stroke.",
        3 when first => "A dry flake falls inside the base in our light.",
        3 => "Dry flakes lie inside the base.",
        4 => "The light picks out the stop at the edge of its sweep.",
        5 => "A tally notch is visible beside the working hand.",
        _ => Open ? "A scrape at the stop gives the cadence." : "Paired wear marks show where workpiece and stop meet."
    };

    internal string ExaminationText() => Living?.Inspection ?? D switch
    {
        2 => "Under steady light one maker's stroke glows red while the rest keeps its colour.",
        3 => "Side light gives a white outline of the working hand's intended next position.",
        4 => "A reflection briefly shows the hand at the start of its stroke.",
        5 => "Dust traces the lip of the find pocket beside the furnishing.",
        6 => "Lowering the light reveals a quarry work tally below the subject.",
        _ => "Close examination shows ordinary wear."
    };

    internal string LabelText() => "A label identifies the household job: " + Jobs[A - 1] + ".";
    internal string TallyText() => "A tally under the pocket rim identifies the uphill meal ward and the household task recorded here.";

    internal string SpecialExaminationText() => Special switch
    {
        2 => "A correction tucked into the frame identifies the high-water mark by the silt deposit.",
        4 => "The painted server points to the wine. We copied the reply stitched into the hem of his coat.",
        5 => "The repairer’s receipt warns that shaking the drying line drops the whole wash down the shaft. Turn the wheel instead.",
        _ => "Close examination identifies the mason's rejected test cut."
    };

    private static readonly string[] Jobs = ["tunic dresser", "cloakroom attendant", "bath scorer", "laundry worker", "fitter", "server"];
    private static readonly string[] PictureSubject = [
        "A tunic dresser holds a crescent clasp over a blue collar.", "A cloakroom attendant hangs a numbered green cloak.",
        "A bath scorer marks a tile above a white horse.", "A laundry worker presses a shirt with a square smoothing block.",
        "A fitter sorts two boot shapes beside a red maker's mark.", "A server steadies a plate holding Tertia's peeled pear."];
    private static readonly string[] StatueSubject = [
        "A stone tunic dresser pinches a carved crescent shut on a fold of cloth.", "A stone attendant lowers a loop onto a stubby peg.",
        "A stone scorer scratches one line on its tile.", "A stone worker pushes a block the length of one fold.",
        "A stone fitter places a boot last against the stop on its base.", "A stone server slides a carved plate to the rim of its tray."];
    private static readonly string[] PictureMaterial = [
        "The flat limewash is fresh over old grey lime.", "Pigment is sealed under wax on a flat board.",
        "Chalk covers dry plaster with powder at the bottom edge.", "The design is inked on a smooth slate-faced tile.",
        "Dry colour lies on rough plaster with dust in its creases.", "The painted board has blackened corners."];
    private static readonly string[] StatueMaterial = [
        "Pale quarry limestone has chisel marks at the wrist.", "Polished white limestone has a nick at the thumb.",
        "Chalk-dusted limestone has an unpolished working hand.", "White stone is rubbed smooth with pumice and has a flattened nail.",
        "A chalk guide line circles the limestone wrist.", "Fine limestone is mounted in a stone cradle."];
    private static readonly string[] PictureActivity = [
        "The task is shown complete.", "The task is halfway through with the hand above its mark.",
        "The figure sets the workpiece square.", "The task is interrupted by a glance toward an unseen doorway.",
        "Two flat outlines show the reach and intended stop.", "Flat guide marks show the hand's path."];
    private static readonly string[] StatueActivity = [
        "is posed at the end of the task.", "is poised above its mark.",
        "is posed at the start of its stroke.", "holds tool and wrist still halfway through the stroke."];
}
