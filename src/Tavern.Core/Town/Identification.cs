using System.Linq;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;

namespace Tavern.Core.Town;

// A day of uninterrupted laboratory work. Absence of a second property is
// established only by another paid attempt, never by the target selector.
public sealed record Identification(string Wizard, string Item, int Start, int? End = null, string? Result = null)
{
    private const string Empty = "No further property was apparent.";

    internal static bool Busy(TownState town, string actor, int since) =>
        town.Identifications.Any(j => j.Wizard == actor && (j.End == null || j.End > since));

    internal static string? Target(TownState town)
    {
        var returned = town.Settlements().SelectMany(s => s.CommonProperty).Select(i => i.Id).ToHashSet();
        return town.TownStock().Select(i => i.Id).FirstOrDefault(id => returned.Contains(id) &&
            !town.Identifications.Any(j => j.Item == id && j.Result == Empty));
    }

    public static string? Blocker(TownState town, Adventurer wizard) =>
        town.ResearchLibrarySilver() < 1000 ? "Needs a library worth 1,000 silver." :
        town.PersonalSilver(wizard) < 100 ? "Needs 100 personal silver for ingredients." :
        Target(town) == null ? "Needs a returned item available for examination." : null;

    internal static TownState Begin(TownState town, string actor, string item) => town with
    {
        Identifications = town.Identifications.Add(new(actor, item, town.Tick))
    };

    private string Finding(TownState town)
    {
        bool first = !town.Identifications.Any(j => j.Item == Item && j.Result != null && j.Start < Start);
        return first && town.Settlements().SelectMany(s => s.CommonProperty)
            .Any(i => i.Id == Item && i.Kind == LootKind.MagicSword)
            ? "The blade can strike creatures vulnerable only to magic." : Empty;
    }

    internal static TownState CloseWatch(TownState town)
    {
        foreach (var job in town.Identifications.Where(j => j.End == null))
        {
            bool interrupted = !town.CanDepart(job.Wizard);
            if (!interrupted && town.Tick - job.Start < 4) continue;
            string? result = interrupted ? null : job.Finding(town);
            town = town with { Identifications = town.Identifications.Replace(job, job with { End = town.Tick, Result = result }) };
        }
        return town;
    }

    public static bool Valid(TownState town)
    {
        if (town.Identifications.IsDefault) return false;
        foreach (var j in town.Identifications)
        {
            if (j == null || string.IsNullOrEmpty(j.Wizard) || !town.IsHired(j.Wizard) ||
                town.Applicant(j.Wizard)?.Class != "Magic-User" || !town.Progress(j.Wizard).Person.Spellbook.Contains("Identify") ||
                j.Start < 5 || j.Start % 4 != 1 || j.Start > town.Tick ||
                !town.Expeditions.SelectMany(e => e.Entry.Reports).Any(r => r.ReturnTick <= j.Start &&
                    r.Settlement.CommonProperty.Any(i => i.Id == j.Item)) ||
                town.Research.Any(a => a.Period.WizardId == j.Wizard && (j.End == null || a.Period.StartTick < j.End) &&
                    (a.Period.EndTick == null || a.Period.EndTick > j.Start)) ||
                (j.End is int end ? end <= j.Start || end > town.Tick || end - j.Start > 4 ||
                    j.Result != null && end - j.Start != 4 :
                    j.Result != null || town.Tick - j.Start >= 4 || !town.CanDepart(j.Wizard))) return false;
        }
        return town.Identifications.All(j => (j.Result == null || j.Result == j.Finding(town)) &&
            !town.Identifications.Any(k => k.Item == j.Item && k.Start < j.Start && k.Result == Empty) &&
            town.PersonalSilver(town.Progress(j.Wizard).Person) >= 0 &&
            town.Identifications.Count(k => (k.Item == j.Item || k.Wizard == j.Wizard) &&
                k.Start <= j.Start && (k.End == null || k.End > j.Start)) == 1);
    }
}
