using System.Linq;
using Tavern.Core.Town;

namespace Tavern.Core.Expeditions;

internal sealed partial class DungeonDelve
{
    // Use the physical opening's authored state changes, never the tools, damage,
    // noise or prose of the mundane method. No automatic discovery or pickup.
    private DungeonOption? KnockTarget(DungeonStage stage)
    {
        // Saves include the whole adventure. Keep already issued packs playable.
        string? opening = stage.KnockOpens ?? stage.Id switch
        {
            "ktt-numbered-cupboard-stage" => "force-catch",
            "ktt-dry-niche-stage" => "work-foot-catch",
            "ktt-ledger-drawer-stage" => "work-handle-stop",
            "ktt-strongbox-stage" => "pick-front-lock",
            "ktt-crystal-cabinet-stage" => "pick-fish-lock",
            "wiesen-grille-stage" => "wiesen-turn-grille",
            "wiesen-lid-stage" => "wiesen-lift-lid",
            "wiesen-base-stage" => "wiesen-open-base",
            "wiesen-vent-tool-stage" => "wiesen-pry-vent",
            "wiesen-vent-bar-stage" => "wiesen-open-vent",
            "wiesen-swollen-door-stage" => "wiesen-splinter-door",
            _ => null
        };
        // Same barred door, approached from the shelf side.
        if (stage.Id == "wiesen-barred-shelf-stage")
            return site.Stages.FirstOrDefault(s => s.Id == "wiesen-vent-bar-stage")?.Options
                .FirstOrDefault(o => o.Id == "wiesen-open-vent");
        return opening == null ? null : stage.Options.FirstOrDefault(o => o.Id == opening);
    }

    private bool TryKnock(DungeonStage stage, DungeonOption[] options)
    {
        if (KnockTarget(stage) is not { } target) return false;
        bool easy = options.Any(o => o.Check == null && ActionTurns(o) <= 1 &&
            o.Result.Effects.Any(e => e.Kind == "set-flag" && target.Result.Effects.Contains(e)));
        if (SpellPreparation.TryCast(town, group, SpellPreparation.Knock, tick,
            new("AvoidForcedEntry", easy ? 0 : 2), options.Length > 0, ref trip, ref dice) is not { } caster)
            return false;
        Observe("DungeonReport", stage.Id, "{actor} cast Knock. The fastening gave way.", caster);
        foreach (var effect in target.Result.Effects)
            if (effect.Kind is "set-flag" or "witness" or "expose") Apply(effect);
        return true;
    }
}
