using System.Collections.Generic;
using System.Linq;
using Tavern.Application;

namespace Tavern.Terminal;

internal static class PersonaMenu
{
    private const int Cap = 5;
    internal const string Talk = "Talk · free";
    internal const string History = "Conversation history";

    internal static bool Visible(TavernView view) => !view.Personas.IsEmpty || !view.SceneHistory.IsEmpty;

    internal static string Label(PersonaView person) => $"{person.Name} · level {person.Level}/{Cap}";

    internal static string Relationship(PersonaView person) =>
        $"Relationship · level {person.Level}/{Cap} · {Benefit(person)}";

    internal static string Benefit(PersonaView person) => person.Level == Cap
        ? $"Level {Cap} benefit active · {person.Benefit}"
        : $"At level {Cap} · {person.Benefit}";

    internal static string Spend(PersonaView person) => person.Level == Cap
        ? "Spend a watch together · maximum level reached"
        : $"Spend a watch together · 1 watch · reach level {person.Level + 1}";

    internal static string Title(PersonaSceneView scene)
    {
        string kind = scene.Type switch
        {
            "pair" => scene.Trigger,
            "situational" => $"Talk · {scene.Trigger}",
            "plot" => $"A watch together · {scene.Trigger.Replace('-', ' ')}",
            _ => "Talk"
        };
        return $"Tick {scene.Tick} · {kind}";
    }

    internal static string Speakers(PersonaSceneView scene) =>
        string.Join(" & ", scene.Lines.Select(line => line.Name).Distinct());

    internal static IEnumerable<string> Lines(PersonaSceneView scene)
    {
        yield return $"{Title(scene)} · {scene.Status}";
        foreach (var line in scene.Lines) yield return $"{line.Name} — {line.Text}";
        if (scene.Effect.Length > 0) yield return $"Effect · {scene.Effect}";
    }
}
