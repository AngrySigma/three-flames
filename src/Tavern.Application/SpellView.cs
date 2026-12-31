using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;
using Tavern.Core.Town;

namespace Tavern.Application;

// Never project expenditure from an unreported journey.
public sealed record SpellView(string Name, int Tier, int? PreparedCopies, string Context, string? BlockedReason)
{
    internal static ImmutableArray<SpellView> For(TownState town, Adventurer person, Whereabouts status)
    {
        bool cleric = person.Class == "Cleric";
        if (!cleric && person.Class != "Magic-User") return [];
        bool here = status == Whereabouts.InTown;
        var loadout = SpellPreparation.Prepared(town, person.Id);
        return [.. (cleric ? SpellPreparation.Miracles : person.Spellbook).Distinct().Select(name =>
        {
            int tier = cleric ? 1 : WizardResearch.SpellLevel(name);
            int copies = loadout.Count(s => s == name);
            string? reason = !here ? "Awaiting a report." :
                !cleric && !SpellPreparation.CanStudy(name) ? "No supported use yet." :
                tier == 0 ? "Unavailable." :
                SpellPreparation.Slots(person, tier) == 0 ? "Needs a higher level." :
                !town.CanDepart(person.Id) ? "Unable to act." :
                town.Identifications.Any(j => j.Wizard == person.Id && j.End == null) ? "Examining a returned item." :
                name == "Identify" ? Identification.Blocker(town, person) ?? "Town study only." :
                cleric && Devotion.AtBoundary(town, person.Id).Locked ? "Prayer blocked until dawn." :
                copies == 0 ? "Not prepared." :
                cleric && !person.Equipped.Any(i => SpellPreparation.IsSymbol(i.Id)) ? "Needs a holy symbol in the party." : null;
            return new SpellView(name, tier, here ? copies : null, name switch
            {
                "Identify" => "Town",
                "Feather Fall" => "Fall",
                "Magic Missile" or "Sleep" or "Shield" or "Faerie Fire" => "Combat",
                "Detect Magic" or "Detect Evil" => "Visible subjects",
                "Floating Disc" => "Heavy find",
                "Charm Person" => "Conversation",
                "Bless" => "Before a skill check",
                "Cure Light Wounds" => "After injury",
                _ => "Exploration"
            }, reason);
        })];
    }
}
