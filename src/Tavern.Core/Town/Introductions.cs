using System;
using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;
using Tavern.Core.World;

namespace Tavern.Core.Town;

public sealed record Introduction(string Id, string Name, string Opening, string Question, string Request, string Welcome, string Decline)
{
    public const string Terms = "One full share of treasure · No upkeep";
}

public sealed record Introductions
{
    public ImmutableArray<string> Waiting { get; init; } = [];
    public ImmutableArray<string> Shown { get; init; } = [];
    public string? Current { get; init; }
    public int? LastMorning { get; init; }

    private static readonly Introduction[] Cast =
    [
        new("specialist", "Juliana Schlosser",
            "Elsbeth, I’ve heard three different accounts of that trip already. And I’ve only served two of them breakfast.",
            "Which one do you believe?",
            "Ask me when I’ve seen it for myself. I can pick a lock quicker than you can find the key to the cellar. Let me go with them as a Specialist.",
            "Fetch your picks, Juliana. I’ll see to breakfast.", "I need you here, Juliana."),
        new("fighter", "Katryne Blome",
            "They showed me how big the thing was. One fellow had to stand on a chair to do it.",
            "And that made you want to go with them?",
            "Aye. I spent long enough on guard waiting for something to happen. Your lot could use a Fighter up front. I’d like the place.",
            "The front rank’s yours, Katryne.", "I’ll have to turn you down, Katryne."),
        new("scholar", "Lorenzo Fasoli",
            "I’ve spent half the night matching these maps. Look where the two staircases meet.",
            "You want to survey them yourself?",
            "Yes. And there’s something I ought to tell you before I go. I know a little magic. May I join your company as a Magic-User?",
            "You’re welcome here, Lorenzo.", "Keep your maps, Lorenzo. I can’t take you on."),
        new("cleric", "Mogens Pedersen",
            "I set out one bowl too many this morning. I’d said the prayers myself, and still my hands went on counting.",
            "Sit with me a while, Mogens.",
            "I know a few prayers for the living, too. I’d like to go along as a Cleric. Perhaps next time I can bring someone home.",
            "Come with us, Mogens.", "I can’t send you down there, Mogens.")
    ];

    // Older builds let an unanswered request linger in the hall. Resume it
    // on the next morning instead of interrupting an afternoon in progress.
    public Introduction? Scheduled(int tick) => tick == LastMorning ? Find(Current) : null;

    public static Introduction? Find(string? id) => Array.Find(Cast, c => c.Id == id);

    public bool Valid(int tick) => !Waiting.IsDefault && !Shown.IsDefault &&
        Waiting.Concat(Shown).All(id => Find(id) != null) &&
        Waiting.Concat(Shown).Distinct().Count() == Waiting.Length + Shown.Length &&
        (Current == null || !Shown.IsEmpty && Current == Shown[^1]) &&
        (Shown.IsEmpty ? LastMorning == null : LastMorning >= Shown.Length * 4 &&
            LastMorning % 4 == 0 && LastMorning <= tick);

    // In a linked campaign the cast IDs are reserved. A waiting visitor must
    // still be free to join, and only an accepted offer can waive upkeep.
    public bool ValidFor(TownState town)
    {
        if (!Valid(town.Tick)) return false;
        if (!town.LinkedQuarries) return Waiting.IsEmpty && Shown.IsEmpty;
        if ((Waiting.Contains("cleric") || Shown.Contains("cleric")) != (town.FirstFuneralTick != null))
            return false;
        foreach (var scene in Cast)
        {
            if (!town.CallIds.IsDefault && town.CallIds.Contains(scene.Id)) return false;
            if (!town.ApplicantProfiles.TryGetValue(scene.Id, out var person)) continue;
            if (Current == scene.Id || !town.IsVolunteer(scene.Id) ||
                person.Class != TownFixtures.Applicants.Single(a => a.Id == scene.Id).Class ||
                !town.Negotiations.TryGetValue(scene.Id, out var offer) ||
                offer is not { Hired: true, Terms: OfferTerms.Standard } ||
                offer.Pay != HirePay.FullShare || offer.PaidThroughTick is <= 0) return false;
        }
        return true;
    }

    public static TownState AtBoundary(TownState town)
    {
        if (!town.LinkedQuarries) return town;
        if (town.FirstFuneralTick == null && town.Negotiations.Keys.Any(id => town.Status(id) == Whereabouts.ConfirmedDead))
            town = town with { FirstFuneralTick = town.Tick };
        var queue = town.Introductions;
        var reports = town.Expeditions.Select(town.ReportedEntry).SelectMany(e => e.Reports).ToArray();
        // Only published evidence counts. Each victory records one opponent’s
        // HD, never the sum of an enemy file. Neither quarry is the castle.
        // The mouths are separate destinations but share one underground site.
        bool beneath = MegadungeonEntrances.All.Any(e => town.KnowsDestination(e.DestinationId));
        int knownSites = 1 + town.Pointcrawls().Count(site => town.KnowsDestination(site.Id)) + (beneath ? 1 : 0);
        int majorDungeons = (town.HasSplitBlockReport() ? 1 : 0) + (beneath ? 1 : 0);
        var ready = queue.Qualify(reports.Any(r => !r.Returned.IsEmpty),
            reports.Any(r => r.Log.Any(o => o.DefeatedHitDice >= 3)),
            knownSites, majorDungeons,
            town.FirstFuneralTick != null);
        return town with { Introductions = ready.OpenMorning(town.Tick) };
    }

    public Introductions Qualify(bool returned, bool defeated, int knownSites, int majorSites, bool funeral)
    {
        var queue = Waiting;
        bool[] qualified = [returned, defeated, knownSites >= 3 || majorSites >= 2, funeral];
        for (int i = 0; i < Cast.Length; i++)
            if (qualified[i] && !queue.Contains(Cast[i].Id) && !Shown.Contains(Cast[i].Id))
                queue = queue.Add(Cast[i].Id);
        return this with { Waiting = queue };
    }

    public Introductions OpenMorning(int tick)
    {
        if (tick <= 0 || tick % 4 != 0 || tick == LastMorning) return this;
        if (Current != null) return this with { LastMorning = tick };
        if (Waiting.IsEmpty) return this;
        return this with { Current = Waiting[0], Waiting = Waiting.RemoveAt(0), Shown = Shown.Add(Waiting[0]), LastMorning = tick };
    }

    public static TownState Answer(TownState town, bool accept)
    {
        var scene = Find(town.Introductions.Current)!;
        town = town with { Introductions = town.Introductions with { Current = null } };
        if (!accept) return town;
        var id = scene.Id;
        // Keep Lorenzo's seeded spellbook. Juliana already has her four points.
        var template = TownFixtures.FindApplicant(id, id == "scholar" ? town.CampaignSeed : null)!;
        var person = NamedStartingProfile.Volunteer(id).ApplyTo(template) with
        {
            Name = scene.Name,
            PortraitVariant = id is "specialist" or "fighter" ? RecruitPortraitVariant.Female : RecruitPortraitVariant.Male,
            Equipped = [.. template.Equipped.Select(i => i with { Id = id + "-" + i.Id })]
        };
        // A volunteer is already willing. Do not spend or reroll a bargaining die.
        return town with
        {
            ApplicantProfiles = town.ApplicantProfiles.Add(id, person),
            Personalities = PersonalChoices.Assign(town, [id]),
            Negotiations = town.Negotiations.Add(id, new Negotiation(11, 10, OfferTerms.Standard) { OfferTick = town.Tick })
        };
    }
}
