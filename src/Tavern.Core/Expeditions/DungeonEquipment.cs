using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Simulation;
using Tavern.Core.Town;

namespace Tavern.Core.Expeditions;

internal sealed partial class DungeonDelve
{
    private sealed record AvailableTool(string Id, string Kind, bool Packed);

    private static string PersonalToolKind(string owner, string item)
    {
        // Generated kits prefix the owner's ID; older cohorts suffix the item.
        string prefix = owner + "-";
        if (item.StartsWith(prefix, StringComparison.Ordinal)) return item[prefix.Length..];
        int separator = item.IndexOf('@');
        return separator < 0 ? item : item[..separator];
    }

    private static string PackedToolKind(TownState town, string item)
    {
        if (town.RecoveredPersonalGear(item) != null)
        {
            var parts = item.Split(':');
            return PersonalToolKind(parts[1], parts[2]);
        }
        return PlaytestEconomy.SupplyKind(item);
    }

    // Default means no complete kit. An empty result means no consumption is needed.
    private ImmutableArray<string> MatchEquipment(DungeonRequirement? requirement) =>
        MatchEquipment(requirement?.Equipment ?? default);

    private ImmutableArray<string> MatchEquipment(ImmutableArray<DungeonEquipmentKit> kits) =>
        MatchEquipment(town, group, kits);

    internal static ImmutableArray<string> MatchEquipment(TownState town, TravelGroup group,
        ImmutableArray<DungeonEquipmentKit> kits)
    {
        if (kits.IsDefault) return [];
        var tools = new List<AvailableTool>();
        var physicalIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var member in group.Members.Where(m => m.Health.Mobile && !m.Health.Retired))
        {
            foreach (string id in member.Supplies)
                if (physicalIds.Add(id)) tools.Add(new(id, PackedToolKind(town, id), true));
            foreach (var item in member.WithCurrentKit(town).Equipped)
                if (physicalIds.Add(TownState.PersonalGearId(member.Id, item.Id)))
                    tools.Add(new(item.Id, PersonalToolKind(member.Id, item.Id), false));
        }
        foreach (var kit in kits)
        {
            var needs = kit.AllOf.SelectMany(need => Enumerable.Repeat(need, need.Count)).ToArray();
            if (needs.Length > tools.Count) continue;
            var assigned = new int[tools.Count];
            Array.Fill(assigned, -1);

            // Match distinct instances to slots. A later constrained slot may
            // reassign an earlier flexible slot instead of failing greedily.
            bool Assign(int slot, bool[] visited)
            {
                var need = needs[slot];
                foreach (string kind in need.AnyOf)
                {
                    for (int i = 0; i < tools.Count; i++)
                    {
                        var tool = tools[i];
                        if (visited[i] || tool.Kind != kind || (need.Consume || need.PackedOnly) && !tool.Packed) continue;
                        visited[i] = true;
                        if (assigned[i] >= 0 && !Assign(assigned[i], visited)) continue;
                        assigned[i] = slot;
                        return true;
                    }
                }
                return false;
            }

            if (!Enumerable.Range(0, needs.Length).All(slot => Assign(slot, new bool[tools.Count])))
                continue;
            return [.. Enumerable.Range(0, tools.Count)
                .Where(i => assigned[i] >= 0 && needs[assigned[i]].Consume).Select(i => tools[i].Id)];
        }
        return default;
    }
}
