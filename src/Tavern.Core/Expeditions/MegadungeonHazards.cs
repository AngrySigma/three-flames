using System.Linq;
using Tavern.Core.Town;

namespace Tavern.Core.Expeditions;

internal sealed partial class MegadungeonWatch
{
    // A crossing can be abandoned. Injuries on a failed crossing don't grant
    // discoveries or treasure beyond the barrier.
    private void Hazard()
    {
        if (Here.Depth >= 4)
        {
            Machine(Here.Depth == 5);
            if (group.Activity == Activity.Delve && !journey.Returning) ShipCycle();
            return;
        }
        if (dice.Roll(20) > 2 + Here.Depth * 2) return;
        var (cue, tool, check, damage, effect) = Here.Id switch
        {
            "split-workings" => ("A tie sags over the black shaft.", "rope", "architecture", 4, "fell through the ties"),
            "hanging-pasture" => ("A grass bridge peels away from the roof.", "rope", "climb", 6, "fell with the turf"),
            "bellwater" => ("A whirlpool sucks at the ford.", "pole", "search", 6, "was dragged over the lip"),
            "kiln-bank" => ("A copper grate begins to whistle.", "pole", "tinkering", 8, "was scalded by a vent"),
            _ => ("Ice splits above the milk trench.", "rope", "architecture", 8, "was caught in the icefall")
        };
        Note("crossing", lit ? cue : "Something shifted underfoot.");
        if (lit && (HasTool(tool) || FieldCheck(check, 1)))
        {
            Note("crossing-safe", HasTool(tool) ? $"We made a safe crossing with the {ToolName(tool)}." :
                "We spotted a way around the break.");
            return;
        }
        if (lit && Cautious)
        {
            Note("crossing-retreat", "We turned back at the hazard.");
            TurnBack();
            return;
        }
        var first = group.Members.First(m => m.Health.Mobile);
        if (dice.Roll(20) >= first.WithCurrentKit(town).SavingThrows.Device)
            Note("crossing-save", "{actor} jumped clear.", actor: first.Id);
        else Hurt(first, dice.Roll(damage), "crossing-hit", "{actor} " + effect + ".");
    }

    // A warning about the door does not stop the arms behind it. The ring
    // controls the coolant alone. Its timing is carved on the Cradle rail.
    private void ShipCycle()
    {
        bool cradle = Here.Depth == 5;
        int roll = dice.Roll(20);
        if (roll > (cradle ? 12 : 7)) return;
        bool sweep = roll <= (cradle ? 5 : 2);
        if (!sweep && cradle && flags.Contains("pin-returned")) return;
        Note("cycle", !lit ? "The floor shook. We heard a click overhead." : sweep
            ? "A row of hooks snapped upright. A brass arm swept down the aisle, feeding everything in its path into a cutter."
            : "The gutter flashed white. A wave of scalding water rose over the lip.");
        if (!sweep && lit && cradle && flags.Contains("ring-timed"))
        {
            Note("cycle-count", "We followed the count cut into the rail and crossed between flashes.");
            return;
        }
        if (lit && Cautious)
        {
            Note("cycle-retreat", "We held back in the doorway and let the machine pass. We gave up the search.");
            TurnBack();
            return;
        }
        var crew = group.Members.Where(m => m.Health.Mobile).ToArray();
        var exposed = crew[dice.Roll(crew.Length) - 1];
        if (dice.Roll(20) >= exposed.WithCurrentKit(town).SavingThrows.Device)
            Note("cycle-save", "{actor} scrambled into a recess in time.", actor: exposed.Id);
        else if (sweep)
            Hurt(exposed, exposed.Health.Wounds + 5, "cutter", "The hooks caught {actor}. The cutter left only scraps.", direct: true);
        else Hurt(exposed, dice.Roll(6) + dice.Roll(6) + (cradle ? dice.Roll(6) : 0),
            "scalded", "The boiling surge struck {actor}.");
    }

    private void Machine(bool disposal)
    {
        // White Shore has a second lethal machine. The Cradle always requires
        // a way past the waste lock, including on a directed return visit.
        if (!disposal && dice.Roll(6) > 3) return;
        string key = disposal ? "field-waste" : "field-press";
        string directions = disposal
            ? "Engine Cradle · Hold down the crossed bars until the waste lock goes cold. Use the side hatch. Watch for moving hooks beyond it."
            : "White Shore · Pull the red cord twice to stop the mould press before crossing. Watch for moving hooks beyond it.";
        Note(disposal ? "waste-lock" : "mould-press", !lit ? "A rising whine came from the floor." :
            disposal ? "A white room opens ahead. A boot ends in a straight line at the sill. Two crossed bars blink on the wall."
                : "A white figure slides under a stone cheek. The cheek comes down. A red cord jerks twice.");
        if (lit && BriefedNotes().Any(o => o.Subject == key))
        {
            Note("device-bypass", "We followed the last party’s instructions and stopped the machine.");
            return;
        }
        if (lit && SpellPreparation.TryCast(town, group, "Comprehend Languages", tick,
            new("Warning", 2), false, ref trip, ref dice) is { } reader)
        {
            Note("device-read", "{actor} read the warning and found the emergency stop.", actor: reader);
            Note(key, directions);
            return;
        }
        if (lit && group.FindSupply("pole") is { } pole)
        {
            group = ExpeditionTravel.UseSupply(group, pole, tick, journey.Region);
            trip = trip with { UsedSupplies = trip.UsedSupplies.Add(pole) };
            Note("device-probe", disposal ? "The end of the pole vanished in a flash. We tried the bars from outside." :
                "The press cut the pole in two. We tested the cord from the sill.");
            Note(key, directions);
            return;
        }
        if (lit && FieldCheck("tinkering"))
        {
            Note("device-stop", "We traced the wires to a cutout.");
            Note(key, directions);
            return;
        }
        if (lit && Draw("MachineThreshold", [new("withdraw", 2, Preference("withdraw")),
                new("cross", 4, Preference("risk"))]) == "withdraw")
        {
            Note("field-warning-" + Here.Id, $"{Here.Name} · The floor is a trap. Bring a long pole to test it.");
            TurnBack();
            return;
        }
        var lead = group.Members.First(m => m.Health.Mobile);
        if (dice.Roll(20) >= lead.WithCurrentKit(town).SavingThrows.Device)
            Note("device-saved", disposal ? "{actor} dove clear as the soles of both shoes evaporated." :
                "{actor} rolled out before the press closed.", actor: lead.Id);
        else
            Hurt(lead, lead.Health.Wounds + 5, disposal ? "vaporised" : "crushed",
                disposal ? "A flash erased {actor} and everything they carried." :
                    "The mould closed over {actor}. Only a white figure came out.", direct: true);
        if (lit && group.Activity != Activity.Stranded)
        {
            Note("device-reset", "When the machine reset we saw the release move.");
            Note(key, directions);
        }
    }
}
