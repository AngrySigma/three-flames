using System.Collections.Generic;
using System.Linq;
using Tavern.Core.Town;

namespace Tavern.Core.Expeditions;

internal sealed partial class DungeonDelve
{
    // One delve lasts one watch. Charges stay with the conscious caster across
    // branch changes. A witnessed answer removes that question from this group.
    private readonly Dictionary<(string Caster, string Spell), int> checks = new();

    private void Inspect(DungeonStage stage)
    {
        if (light == 0 || stage.Inspections.IsDefaultOrEmpty) return;
        foreach (string spell in new[] { "Detect Magic", "Detect Evil" })
        foreach (var subject in stage.Inspections)
        {
            string key = (spell == "Detect Magic" ? "magic-" : "chaos-") + subject.Id;
            if (group.Log.Any(o => o.Subject == key && o.Action == "DungeonReport")) continue;
            string? caster = group.Members.FirstOrDefault(m => m.Health.CanFight &&
                checks.GetValueOrDefault((m.Id, spell)) > 0)?.Id;
            if (caster == null)
            {
                caster = SpellPreparation.TryCast(town, group, spell, tick, new("VisibleSubject", 2),
                    true, ref trip, ref dice);
                if (caster == null) continue;
                checks[(caster, spell)] = 3;
            }
            else if (Decide("DungeonInspect:" + key, [new("Inspect", 3, []), new("Pass", 1, [])], caster) == "Pass")
                continue;
            checks[(caster, spell)]--;
            bool detected = spell == "Detect Magic" ? subject.Magic : subject.Chaos;
            string quality = spell == "Detect Magic" ? "magic" : "Chaos";
            Observe("DungeonReport", key, "{actor} examined " + subject.Name + " with " + spell +
                (detected ? " and detected " : " and found no ") + quality + ".", caster);
        }
    }
}
