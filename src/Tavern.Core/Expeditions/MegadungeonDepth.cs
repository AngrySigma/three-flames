using System;
using System.Collections.Generic;
using System.Linq;
using Tavern.Core.Simulation;
using Tavern.Core.Town;

namespace Tavern.Core.Expeditions;

internal sealed partial class MegadungeonWatch
{
    private bool Cautious => trip.Entry.Briefing?.Caution == ExpeditionCaution.Cautious;
    private bool PressOn => trip.Entry.Briefing is { Goal: ExpeditionGoal.GetTheGold } or { Caution: ExpeditionCaution.Bold };
    private int PartyLevel => (int)Math.Ceiling(group.Members.Where(m => m.Health.Mobile)
        .Average(m => town.Progress(m.Id).Person.Level));
    private int DepthBeyond(DungeonEdge edge) => site.Rooms.Single(r => r.Id == edge.FromRoom(journey.Region)).Depth;

    private bool HasTool(string tool) => tool == "lantern"
        ? flame != null && PlaytestEconomy.SupplyKind(flame) == "lantern" && ExpeditionLight.Retained(group, flame)
        : DungeonDelve.PartyMeets(town, group, new([], [])
        { Equipment = [new([new([tool])])] });

    private bool FieldCheck(string check, int bonus = 0) => DungeonDelve.ResolveFieldCheck(town, group,
        new(check, Chance: check == "leadership" ? 3 : 0, Modifier: bonus), null, ref dice).Passed;

    private IEnumerable<Observation> BriefedNotes() => town.Expeditions.Where(e => e.Beneath != null)
        .Select(town.ReportedEntry).SelectMany(e => e.Reports)
        .Where(r => r.ReturnTick < trip.Entry.DepartureTick).SelectMany(r => r.Log);

    private void SearchSurface()
    {
        var jobs = Here.Surface;
        var id = Draw(entrance.DestinationId + "-surface",
            jobs.Select((_, i) => new WeightedAction($"job-{i + 1}", 1, [])));
        var job = jobs[int.Parse(id.AsSpan(4)) - 1];
        Note(id, job.Cue);
        bool rigged = job.Tool == "lantern" ? LightLantern() : HasTool(job.Tool);
        if (rigged || FieldCheck(job.Check, 2))
        {
            if (rigged) Note("surface-kit", $"We used the {ToolName(job.Tool)}.");
            AwardFind(RegionalFind.Surface, job.Success);
        }
        else Note("surface-failure", $"We had to leave the job unfinished. A {ToolName(job.Tool)} would help.");
        // The local factor pays for the survey even if the party could not finish the job.
        AwardFind(RegionalFind.Surface, "The road factor paid us for marking the approach.");
        Note("field-" + entrance.DestinationId, entrance.DestinationId == "trestle-adit"
            ? "At the Trestle Adit, miners warned of loose planks. Take a rope for the Split Workings."
            : "Reed Mouth opens straight into Bellwater. The fishers test the flooded steps with a pole.");
    }

    private static string ToolName(string tool) => tool switch
    {
        "specialists-tools" => "set of fine tools", "pole" => "long pole",
        "lantern" => "lantern with oil", _ => tool
    };

    // The party learns the next location only from a delivered account. Once all
    // three are open, a changing market draws salvagers to one location each week.
    private void SearchSection()
    {
        string region = Here.Id;
        var known = BriefedNotes().Where(o => o.Location == region && o.Action == "DungeonReport")
            .Select(o => o.Subject).ToHashSet();
        int opened = 0;
        while (opened < Here.Sections.Length && known.Contains($"opened-{region}-{opened}")) opened++;
        bool market = opened == Here.Sections.Length;
        int week = tick / PlaytestEconomy.WeekWatches;
        int index = market ? week % Here.Sections.Length : opened;
        var section = Here.Sections[index];
        string key = "field-" + region;
        string errand = $"commission-{region}-{week}";
        // Even a party still on the road can have emptied this week's lot.
        if (market && town.Expeditions.Any(e => e.Beneath != null &&
            (e.Main?.Log.Any(o => o.Subject == errand) == true ||
             town.ReportedEntry(e).Reports.Any(r => r.Log.Any(o => o.Subject == errand)))))
        {
            Note(key, $"{Here.Name} · The next buyer wants salvage from {Here.Sections[(index + 1) % 3].Name} in week {week + 2}.");
            return;
        }

        string place = Here.Name + " · " + section.Name;
        Note("section-" + region + "-" + index, place + ". " + section.Cue);
        bool tool = HasTool(section.Tool);
        bool magic = SpellPreparation.Caster(town, group, section.Spell, tick, trip) != null;
        var options = new List<WeightedAction>
        {
            new(section.Check, 4, Preference("treasure")),
            new("withdraw", 1, Preference("withdraw"))
        };
        if (tool) options.Add(new("use-" + section.Tool, 12, Preference("safe")));
        if (magic) options.Add(new("Cast", 10, Preference("safe")));
        string method = Draw($"section-{region}-{index}", PersonalChoices.Weigh([.. options],
            group.Members.Where(m => m.Health.Mobile).Select(m => m.Id), town, "regional-section", lit));
        bool success = false;
        if (method == "Cast")
        {
            if (SpellPreparation.TryCast(town, group, section.Spell, tick, new("Opportunity", 1),
                false, ref trip, ref dice) is { } caster)
            {
                Note("section-spell", "{actor} cast " + section.Spell + ".", actor: caster);
                success = true;
            }
        }
        else if (method == "use-" + section.Tool)
        {
            Note("section-kit", "We used the " + ToolName(section.Tool) + ".");
            success = true;
        }
        else if (method != "withdraw") success = FieldCheck(section.Check, 2);

        if (!success)
        {
            if (method != "withdraw") Note("section-missed", section.Failure);
            Note(key, $"{place} · The job is still open. Take a {ToolName(section.Tool)}.");
            return;
        }
        Note(market ? errand : $"opened-{region}-{index}", section.Success);
        AwardFind(RegionalFind.Section, market ? "We filled the buyer’s order." : "We brought back the find.");
        if (Here.Depth == 5)
        {
            AwardFind(RegionalFind.Section, "We stripped the precious metal from the casing.");
            AwardFind(RegionalFind.Section, "We pried out the bearings and sold them separately.");
        }
        if (market)
        {
            AwardFind(RegionalFind.Section, "The buyer paid a second share for delivery.");
            Note(key, $"{place} · Order filled. Next week the buyer wants salvage from {Here.Sections[(index + 1) % 3].Name}.");
        }
        else if (index + 1 < Here.Sections.Length)
        {
            var next = Here.Sections[index + 1];
            Note(key, $"{place} · We found a way to {next.Name}. Bring a {ToolName(next.Tool)}.");
        }
        else Note(key, $"{place} · We know all three workings. Buyers post a fresh salvage order each week.");
    }
}
