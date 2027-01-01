using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using Tavern.Core.Content;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;
using Tavern.Core.World;

namespace Tavern.Core.Town;

public sealed record Introduction(string Id, string Name, string Opening, string Question, string Request, string Welcome, string Decline)
{
    public static string Terms => Introductions.Terms;
}

public sealed record Introductions
{
    public ImmutableArray<string> Waiting { get; init; } = [];
    public ImmutableArray<string> Shown { get; init; } = [];
    public string? Current { get; init; }
    public int? LastMorning { get; init; }

    private const string Directory = "dialogue/introductions";
    private sealed record OfferText(string Terms);
    internal static string Terms { get; } = GameData.Read<OfferText>($"{Directory}/terms.json").Terms;
    private static readonly Introduction[] Cast = ReadCast();

    private static Introduction[] ReadCast()
    {
        // Each position corresponds to its own qualification in Qualify.
        string[] order = ["specialist", "fighter", "scholar", "cleric"];
        if (string.IsNullOrWhiteSpace(Terms))
            throw new InvalidDataException($"Missing terms in content/{Directory}/terms.json.");
        var extra = GameData.Files(Directory).Except(order.Append("terms").Select(id => $"{Directory}/{id}.json")).FirstOrDefault();
        if (extra != null) throw new InvalidDataException($"Unexpected introduction in content/{extra}.");
        return order.Select(id =>
        {
            var path = $"{Directory}/{id}.json";
            var guest = GameData.Read<Introduction>(path);
            if (guest.Id != id || new[] { guest.Name, guest.Opening, guest.Question, guest.Request, guest.Welcome, guest.Decline }
                .Any(string.IsNullOrWhiteSpace))
                throw new InvalidDataException($"content/{path} needs id '{id}' and all introduction lines.");
            return guest;
        }).ToArray();
    }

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
