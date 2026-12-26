using System;
using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Simulation;

namespace Tavern.Core.Town;

public sealed record Introduction(string Id, string Name, string Request, int Cost);

public sealed record Introductions
{
    public ImmutableArray<string> Waiting { get; init; } = [];
    public ImmutableArray<string> Shown { get; init; } = [];
    public string? Current { get; init; }
    public int? LastMorning { get; init; }

    private static readonly Introduction[] Cast =
    [
        Create("specialist", "Juliana Schlosser", "I’ve waited on enough adventurers. Let me earn a share as a Specialist."),
        Create("fighter", "Katryne Blome", "I heard what they brought down. I can hold the front rank for them."),
        Create("scholar", "Lorenzo Fasoli", "Your maps leave me with questions. Take a Magic-User on the next survey."),
        Create("cleric", "Mogens Pedersen", "I spoke the prayers for the dead. I’d like to go with the living next time.")
    ];

    private static Introduction Create(string id, string name, string request) =>
        new(id, name, request, PlaytestEconomy.WeeklyPay(TownFixtures.Applicants.Single(p => p.Id == id), OfferTerms.Standard));

    public static Introduction? Find(string? id) => Array.Find(Cast, c => c.Id == id);

    public bool Valid(int tick) => !Waiting.IsDefault && !Shown.IsDefault &&
        Waiting.Concat(Shown).All(id => Find(id) != null) &&
        Waiting.Concat(Shown).Distinct().Count() == Waiting.Length + Shown.Length &&
        (Current == null || !Shown.IsEmpty && Current == Shown[^1]) &&
        (Shown.IsEmpty ? LastMorning == null : LastMorning is > 0 && LastMorning % 4 == 0 && LastMorning <= tick);

    public static TownState AtBoundary(TownState town)
    {
        if (!town.LinkedQuarries) return town;
        var queue = town.Introductions;
        var reports = town.Expeditions.Select(town.ReportedEntry).SelectMany(e => e.Reports).ToArray();
        // Only published evidence counts. Each victory records one opponent’s
        // HD, never the sum of an enemy file. Neither quarry is the castle.
        var ready = queue.Qualify(reports.Any(r => !r.Returned.IsEmpty),
            reports.Any(r => r.Log.Any(o => o.DefeatedHitDice >= 3)),
            town.HasSplitBlockReport() ? 2 : 1, town.HasSplitBlockReport() ? 1 : 0,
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

    public Introductions OpenMorning(int tick) => Current != null || Waiting.IsEmpty ||
        tick <= 0 || tick % 4 != 0 || tick == LastMorning ? this :
        this with { Current = Waiting[0], Waiting = Waiting.RemoveAt(0), Shown = Shown.Add(Waiting[0]), LastMorning = tick };

    public static TownState Answer(TownState town, bool accept)
    {
        var scene = Find(town.Introductions.Current)!;
        town = town with { Introductions = town.Introductions with { Current = null } };
        if (!accept) return town;
        var id = scene.Id;
        var template = TownFixtures.ForSearch(1, town.CampaignSeed).Single(p => p.Id == id);
        var person = template with
        {
            Name = scene.Name,
            PortraitVariant = id is "specialist" or "fighter" ? RecruitPortraitVariant.Female : RecruitPortraitVariant.Male,
            Equipped = [.. template.Equipped.Select(i => i with { Id = id + "-" + i.Id })]
        };
        var traits = id switch
        {
            "specialist" => Personality.Curious | Personality.Resolute,
            "fighter" => Personality.Resolute,
            "cleric" => Personality.Loyal,
            _ => Personality.Curious
        };
        // A volunteer is already willing. Do not spend or reroll a bargaining die.
        var hired = town with
        {
            ApplicantProfiles = town.ApplicantProfiles.Add(id, person),
            Personalities = town.Personalities.SetItem(id, traits),
            Negotiations = town.Negotiations.Add(id, new Negotiation(11, 10, OfferTerms.Standard) { OfferTick = town.Tick })
        };
        return PlaytestEconomy.PayWeek(hired, id, town.Tick);
    }
}
