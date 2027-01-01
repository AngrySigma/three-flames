using System.Text.Json;
using Tavern.Application;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;
using Tavern.Core.Town;

internal static class MatchedSurvey
{
    private const string Starter = "thuins-old-quarry", Large = "ktt-old-quarry";
    private enum Policy { Minimal, Supplied, Considered }

    internal static async Task Run(ulong first, int count)
    {
        for (ulong seed = first; seed < first + (ulong)count; seed++)
        foreach (var policy in Enum.GetValues<Policy>())
        {
            var game = GameSession.NewBundledCampaign(seed: seed);
            await Recruit(game);
            var team = Select(game.GetView(), seed, policy);
            foreach (string site in new[] { Starter, Large })
            {
                var before = game.GetView();
                var ready = team.Where(id => before.Roster.Any(h => h.Person.Id == id && h.Person.Level == 1 &&
                    h.Status == Whereabouts.InTown && h.Condition?.Mobile == true)).ToArray();
                string arm = policy.ToString();
                if (ready.Length == 0 || !before.Destinations.Any(d => d.Id == site))
                {
                    string skipped = ready.Length == 0 ? "no mobile level one" : "unknown entrance";
                    Console.WriteLine(JsonSerializer.Serialize(new { seed, arm, site, skipped }));
                    continue;
                }

                var draft = new PartyDraft([.. ready], []) { SupplyQuantities = [new("lantern", 1), new("lamp-oil", 1)] };
                if (policy != Policy.Minimal)
                {
                    var bar = before.Stock.FirstOrDefault(i => i.SupplyId == "crowbar");
                    if (bar == null)
                    {
                        Console.WriteLine(JsonSerializer.Serialize(new { seed, arm, site, skipped = "no crowbar available" }));
                        continue;
                    }
                    draft = new PartyDraft([.. ready], [bar.Id])
                    {
                        SupplyQuantities = [.. draft.SupplyQuantities, new("torch", 2), new("rope", 1),
                            new("pole", 1), new("rations", ready.Length)]
                    };
                }
                await Commit(game, new StartExpeditionPreparation(before.Time.Tick));
                await Commit(game, new Dispatch(before.Time.Tick, draft, site, ExpeditionOrder.Explore));
                var entry = game.GetView().Library.Last();
                await Advance(game, entry.ExpectedReturnTick);
                var result = await Measure(game, seed, arm, before, entry);
                Console.WriteLine(JsonSerializer.Serialize(result));
            }
        }
    }

    private static async Task Commit(GameSession game, TownCommand command)
    {
        var result = await game.CommitAsync(command);
        if (result.Confirmation != null) result = await game.CommitAsync(command with { Confirmed = true });
        if (!result.Committed)
            throw new InvalidOperationException($"{command}: {result.Error}");
        if (result.View.Visitor is { } guest)
            await Commit(game, new AnswerIntroduction(result.View.Time.Tick, guest.Id, false));
    }

    private static async Task Advance(GameSession game, long tick)
    {
        while (game.GetView().Time.Tick < tick)
            await Commit(game, new Pass(game.GetView().Time.Tick));
    }

    private static async Task Recruit(GameSession game)
    {
        // Identical opportunities, spending and departure times in all arms.
        for (int tick = 0; tick < 3; tick++)
        {
            await Commit(game, new StartRecruitment(tick, GeneratedRecruitment.AnyClass) { Advertise = tick > 0 });
            foreach (var applicant in game.GetView().Applicants.Where(a => a.Person.Level == 1 && a.Person.Kind == HireKind.Adventurer))
            {
                if (game.GetView().Roster.Length == 7) break;
                await Commit(game, new Offer(tick, applicant.Person.Id, OfferTerms.Improved));
            }
            await Commit(game, new FinishRecruitment(tick));
        }
        var quote = game.GetView().EquipmentSellers.Single(s => s.SiteId == "market").Offers
            .Single(q => q.Equipment.Id == "crowbar");
        await Commit(game, new StartTownVisit(3, "market"));
        await Commit(game, new FinishTownVisit(3)
        {
            MarketPurchase = new("crowbar", 1, quote.Equipment.CityPriceKreuzer)
        });
    }

    private static string[] Select(TavernView view, ulong seed, Policy policy)
    {
        var pool = view.Roster.OrderBy(h => h.Person.Id, StringComparer.Ordinal).ToList();
        var chosen = new List<HireView>();
        var random = new Dice(seed ^ 0x535552564559UL);
        while (pool.Count > 0 && chosen.Count < 4)
        {
            var next = policy == Policy.Considered
                ? pool.OrderByDescending(h => h.Person.Role == FormationRole.Melee &&
                        !chosen.Any(c => c.Person.Role == FormationRole.Melee))
                    .ThenByDescending(h => !chosen.Any(c => c.Person.Class == h.Person.Class))
                    .ThenByDescending(h => h.Condition.Wounds + h.Condition.Stamina)
                    .ThenByDescending(h => h.Person.StrengthModifier).First()
                : pool[random.Roll(pool.Count) - 1];
            chosen.Add(next);
            pool.Remove(next);
        }
        return chosen.Select(h => h.Person.Id).ToArray();
    }

    private static readonly JsonSerializerOptions SaveFormat = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    // Only open a diagnostic copy when the accounts leave someone unaccounted for.
    // Time on the follow-up fork never delays the keeper's second departure.
    private static async Task<Expedition> Snapshot(GameSession game, int departure, string path)
    {
        await game.SaveCopyAsync(path);
        using var save = JsonDocument.Parse(File.ReadAllBytes(path));
        var trips = save.RootElement.GetProperty("state").GetProperty("expeditions");
        return trips.EnumerateArray().Single(t => t.GetProperty("entry").GetProperty("departure_tick").GetInt32() == departure)
            .Deserialize<Expedition>(SaveFormat);
    }

    private static string[] Deaths(Expedition trip)
    {
        var observations = trip.Entry.Reports.SelectMany(r => r.Log)
            .Concat(trip.AwayGroups().SelectMany(g => g.Log)).Concat(trip.Journal?.Log ?? []);
        return observations.Where(o => o.Action == "Died").Select(o => o.Actor)
            .Concat(trip.DungeonRemains.IsDefault ? [] : trip.DungeonRemains.Select(r => r.PersonId))
            .Intersect(trip.Entry.Roster).Order(StringComparer.Ordinal).ToArray();
    }

    private static async Task<object> Measure(GameSession game, ulong seed, string arm, TavernView before, LibraryEntry entry)
    {
        int departure = entry.DepartureTick;
        string site = entry.Destination;
        var due = game.GetView();
        var arrived = due.Library.Single(e => e.DepartureTick == departure).Reports.SelectMany(r => r.Returned).Count();
        string[] Confirmed(TavernView view) => view.Memorial.Select(m => m.AdventurerId).Intersect(entry.Roster).ToArray();
        var deadAtDue = Confirmed(due);
        int missingAtDue = entry.Roster.Length - arrived - deadAtDue.Length;
        var after = due;
        string[] stranded = [], captive = [];
        var deaths = deadAtDue;
        if (missingAtDue > 0)
        {
            var scratch = Directory.CreateTempSubdirectory("quarry-survey-");
            try
            {
                string path = Path.Combine(scratch.FullName, "due.json");
                var original = await Snapshot(game, departure, path);
                stranded = original.Groups().Where(g => g.Activity == Activity.Stranded)
                    .SelectMany(g => g.Members).Select(m => m.Id).ToArray();
                captive = original.DungeonCaptivity?.Group.Members.Select(m => m.Id).ToArray() ?? [];
                deadAtDue = Deaths(original);
                game = GameSession.Load(path);
                await Advance(game, entry.ExpectedReturnTick + 12);
                after = game.GetView();
                deaths = Deaths(await Snapshot(game, departure, Path.Combine(scratch.FullName, "end.json")));
            }
            finally { scratch.Delete(recursive: true); }
        }

        var reports = after.Library.Single(e => e.DepartureTick == departure).Reports;
        var returned = reports.SelectMany(r => r.Returned).ToArray();
        var confirmed = Confirmed(after);
        var missing = entry.Roster.Except(returned.Select(m => m.Id)).Except(confirmed).ToArray();
        if (confirmed.Except(deaths).Any() || deaths.Intersect(returned.Select(m => m.Id)).Any() ||
            returned.Length + confirmed.Length + missing.Length != entry.Roster.Length)
            throw new InvalidDataException($"Inconsistent outcomes at seed {seed}, {site}, {arm}.");

        var log = reports.SelectMany(r => r.Log).ToArray();
        var decisions = game.GetDeveloperDecisions(departure);
        var dungeon = game.GetDeveloperDungeonDelve(departure);
        var small = game.GetDeveloperQuarryDelve(departure);
        int fights = dungeon?.Fights.Length ?? (small?.World.DogLastFightTick != null ? 1 : 0);
        var known = after.Destinations.Single(d => d.Id == site);
        var party = entry.Roster.Select(id => before.Roster.Single(h => h.Person.Id == id)).ToArray();
        return new
        {
            seed, arm, site, departure, dueTick = entry.ExpectedReturnTick, observedThrough = after.Time.Tick,
            pool = before.Roster.Length, sent = party.Length, ids = entry.Roster,
            classes = party.Select(h => h.Person.Class), kit = entry.PackedSupplies,
            arrived, missingAtDue, returned = returned.Length, confirmed, missing, stranded, captive, deadAtDue, deaths,
            noReturn = returned.Length == 0, wipedOut = deaths.Length == party.Length,
            wounded = returned.Count(m => m.Health.Wounds < party.Single(h => h.Person.Id == m.Id).Condition.Wounds),
            fights, retreats = decisions.Count(d => d.Selection.Action == "Retreat" &&
                (d.Context == "AuthoredQuarryDog" || d.Context.StartsWith("DungeonFight:", StringComparison.Ordinal))),
            bait = log.Count(o => o.Action == "OfferedBayDogFood"),
            tools = decisions.Where(d => d.Context.StartsWith("DungeonStage:", StringComparison.Ordinal))
                .Select(d => d.Selection.Action).Where(a => a is "lever-slab" or "toss-bait" or "lever-and-prop-tread"
                    or "prise-panel-edge" or "hook-net" or "lower-on-rope" or "catch-rack" or "lever-loose-hoop"
                    or "serve-bread-and-unloop" or "throw-meat" or "give-provisions"),
            treasure = reports.Sum(r => r.TreasureSilver), tavern = reports.Sum(r => r.Settlement.TavernSilver),
            rooms = known.DungeonKnowledge?.Rooms.Length ?? known.SiteKnowledge.PublishedTags.Count(t => t.Kind == SiteTagKind.Room),
            passages = known.DungeonKnowledge?.Passages.Length ?? known.SiteKnowledge.MappedPassages.Length,
            turns = dungeon?.Turns.Length ?? small?.Turns ?? 0,
            unlocked = site == Starter && due.Destinations.Any(d => d.Id == Large)
        };
    }
}
