using System.Collections.Immutable;
using Tavern.Application;
using Tavern.Core.Expeditions;
using Tavern.Core.Town;

namespace Tavern.CampaignPlayer;

internal sealed record TripChoice(string Id, string Destination, TownCommand Command, PartyDraft Draft,
    ExpeditionBriefing? Briefing, int Pace, long CostKreuzer, int Score, string Reason);
internal sealed record TripReward(int Score, int Silver, int NewRooms, int NewPassages, int NewDestinations,
    int NewFinds, int Deaths, int Missing, int Injuries, long TreasuryDeltaKreuzer);

internal static class Strategy
{
    // Provisional keeper preferences. The expedition simulation retains its own independent weights.
    internal static int HireScore(ApplicantView applicant, IEnumerable<HireView> roster, ulong seed, int tick)
    {
        var current = roster.ToArray();
        int score = applicant.Person.Class switch
        {
            "Fighter" => 18, "Cleric" => 16, "Specialist" => 18, _ => 9
        };
        if (!current.Any(h => h.Person.Class == applicant.Person.Class)) score += 12;
        if (applicant.Person.Role == FormationRole.Melee && !current.Any(h => h.Person.Role == FormationRole.Melee)) score += 15;
        score += (applicant.StartingCondition?.Wounds ?? 0) + (applicant.StartingCondition?.Stamina ?? 0);
        return score + Jitter(seed, tick, applicant.Person.Id, 4);
    }

    // Give repeat visitors a small, reproducible change of kit using only public history.
    private static string[] ExtraTools(TavernView view, ulong seed)
    {
        int visits = view.Library.Count(entry => view.Destinations.Any(d =>
            d.Id == entry.Destination && d.DungeonKnowledge != null));
        if (visits < 2) return [];
        return (seed % 4) switch
        {
            0 => ["specialists-tools", "soap"],
            1 => ["whistle", "instrument"],
            2 => ["holy-water", "sack"],
            _ => ["hatchet", "fishing-gear"]
        };
    }

    internal static (EquipmentSellerView Seller, EquipmentQuote Quote)? Shop(TavernView view, ulong seed)
    {
        // Public catalogue identifiers refer to ordinary equipment. No site internals are consulted.
        string[] wanted = view.Destinations.Any(d => d.DungeonKnowledge != null)
            ? ["lantern", "rope", "crowbar", "pole", "mirror-steel", "spike-iron", .. ExtraTools(view, seed)] : ["lantern", "rope"];
        foreach (string id in wanted)
        {
            if (view.Stock.Any(item => item.SupplyId == id) || view.MarketInventory.Any(item => item.ItemId == id && item.AvailableInTown))
                continue;
            foreach (var seller in view.EquipmentSellers)
            {
                var quote = seller.Offers.FirstOrDefault(q => q.Equipment.Id == id && q.AffordableQuantity > 0 &&
                    q.Equipment.PurchaseKind == MarketPurchaseKind.Stock && q.Equipment.CanPack);
                if (quote != null && view.TreasuryKreuzer - quote.Equipment.CityPriceKreuzer >= 600)
                    return (seller, quote);
            }
        }
        return null;
    }

    internal static IReadOnlyList<TripChoice> Expeditions(GameSession game, TavernView view, ulong seed,
        IReadOnlyDictionary<string, int> stale, IReadOnlySet<int> searched, bool starterOnly)
    {
        var roster = CampaignPlayer.Ready(view).ToArray();
        var full = BalancedParty(roster, CampaignPlayer.DesiredParty);
        var teams = new List<(string Name, ImmutableArray<string> Ids)> { ("full", full) };
        if (full.Length == CampaignPlayer.DesiredParty) teams.Add(("lean", BalancedParty(roster, 3)));
        var candidates = new List<TripChoice>();
        foreach (var destination in view.Destinations.OrderBy(d => d.Id, StringComparer.Ordinal))
        {
            if (starterOnly && destination.SiteKnowledge == null) continue;
            int visits = view.Library.Count(entry => entry.Destination == destination.Id);
            int stalled = stale.GetValueOrDefault(destination.Id);
            var prior = view.Library.LastOrDefault(entry => entry.Destination == destination.Id);
            bool recovering = prior?.Reports.Any(r => !r.Missing.IsEmpty || r.Returned.Any(member => member.Health.NeedsTreatment)) == true;
            foreach (var team in teams)
            foreach (bool utility in new[] { false, true })
            {
                var draft = Draft(view, team.Ids, utility, destination.DungeonKnowledge != null, seed);
                if (draft.SupplyIds.IsEmpty && draft.SupplyQuantities.IsEmpty) continue;
                string gear = utility ? "utility" : "light";
                var preview = game.PreviewParty(draft, destination.Id);
                if (preview.Error != null || preview.Party == null) continue;
                int provision = preview.Party.FeetPerTurn / 10 + team.Ids.Length * 8 + (utility ? 10 : 0)
                    - (int)Math.Min(20, preview.CostKreuzer / 120);
                if (team.Ids.Length < 3) provision -= 15;
                foreach (int missing in view.SearchableDepartures.Where(t => !searched.Contains(t) &&
                    view.Library.Any(e => e.DepartureTick == t && e.Destination == destination.Id)))
                {
                    if (team.Ids.Length < 3) continue;
                    var search = new SearchExpedition(view.Time.Tick, missing, draft);
                    if (game.Validate(search) == null)
                        Add($"search:{missing}:{team.Name}:{gear}", search, null, 200 + provision, "search for a public missing expedition");
                }
                if (stalled >= 3 && !starterOnly) continue;
                // The linked campaign exposes its second site only after a returning account. Prefer the larger,
                // newly known graph over farming Thuins. Revisit after zero-yield trips only within the stall limit.
                int target = destination.DungeonKnowledge != null ? 85 : 35;
                target += visits == 0 ? 20 : 0;
                target -= stalled * 14;
                foreach (var (briefing, bonus, reason) in Briefings(destination, visits, stalled, recovering))
                {
                    var dispatch = new Dispatch(view.Time.Tick, draft, destination.Id, destination.DefaultOrder) { Briefing = briefing };
                    if (game.Validate(dispatch) != null) continue;
                    string orders = briefing == null ? "default" : $"{briefing.Goal}:{briefing.Variation}:{briefing.Caution}:{briefing.TargetId}";
                    Add($"{destination.Id}:{team.Name}:{gear}:{orders}", dispatch, briefing, target + provision + bonus, reason);
                }

                void Add(string id, TownCommand command, ExpeditionBriefing? briefing, int score, string reason) =>
                    candidates.Add(new(id, destination.Id, command, draft, briefing, preview.Party.FeetPerTurn,
                        preview.CostKreuzer, score + Jitter(seed, view.Time.Tick, id, 5), reason));
            }
        }
        return candidates.OrderByDescending(c => c.Score).ThenBy(c => c.Id, StringComparer.Ordinal).Take(12).ToArray();
    }

    private static ImmutableArray<string> BalancedParty(HireView[] roster, int count)
    {
        var remaining = roster.ToList();
        var selected = new List<HireView>();
        while (selected.Count < count && remaining.Count > 0)
        {
            var next = remaining.OrderByDescending(h =>
                (h.Condition!.Wounds * 3 + h.Condition.Stamina) +
                (h.Person.Role == FormationRole.Melee && !selected.Any(s => s.Person.Role == FormationRole.Melee) ? 22 : 0) +
                (!selected.Any(s => s.Person.Class == h.Person.Class) ? 12 : 0) +
                (h.Person.Class == "Fighter" ? 6 : h.Person.Class == "Specialist" ? 5 : 0))
                .ThenBy(h => h.Person.Id, StringComparer.Ordinal).First();
            selected.Add(next);
            remaining.Remove(next);
        }
        return selected.Select(h => h.Person.Id).ToImmutableArray();
    }

    private static PartyDraft Draft(TavernView view, ImmutableArray<string> team, bool utility, bool dungeon, ulong seed)
    {
        bool Available(string id) => view.Stock.Any(item => item.SupplyId == id) ||
            view.MarketSupplies.Any(item => item.SupplyId == id && item.AffordableQuantity > 0);
        var quantities = new List<SupplyQuantity>();
        if (Available("lantern") && Available("lamp-oil"))
        {
            quantities.Add(new("lantern", 1));
            quantities.Add(new("lamp-oil", utility ? 2 : 1));
        }
        if (Available("torch")) quantities.Add(new("torch", dungeon && utility ? 4 : 2));
        if (quantities.Count == 0) return new(team, []);
        if (utility && Available("rations")) quantities.Add(new("rations", team.Length));
        if (utility && Available("rope")) quantities.Add(new("rope", 1));
        if (utility && dungeon && Available("pole")) quantities.Add(new("pole", 1));
        string[] wanted = utility && dungeon ? ["crowbar", "mirror-steel", "spike-iron", .. ExtraTools(view, seed)] : [];
        var extras = wanted.Select(kind => view.Stock.FirstOrDefault(item => item.SupplyId == kind)?.Id)
            .OfType<string>().ToImmutableArray();
        return new(team, extras) { SupplyQuantities = [.. quantities] };
    }

    private static IEnumerable<(ExpeditionBriefing? Briefing, int Bonus, string Reason)> Briefings(
        DestinationView destination, int visits, int stalled, bool recovering)
    {
        if (destination.Briefings.Goals.IsEmpty) { yield return (null, 0, "default destination orders"); yield break; }
        foreach (var goal in destination.Briefings.Goals)
        {
            var variation = goal.Goal == ExpeditionGoal.RecoverKnownTarget && goal.Variations.Contains(GoalVariation.FocusOnTarget)
                ? GoalVariation.FocusOnTarget : GoalVariation.Standard;
            bool survey = destination.DungeonKnowledge != null && visits % 4 == 3 &&
                goal.Goal == ExpeditionGoal.Explore && goal.Variations.Contains(GoalVariation.AvoidAddedLoads);
            if (survey) variation = GoalVariation.AvoidAddedLoads;
            foreach (var caution in destination.Briefings.Caution)
            {
                int score = goal.Goal switch
                {
                    ExpeditionGoal.Explore => visits < 2 || stalled > 0 ? 18 : 10,
                    ExpeditionGoal.GetTheGold => visits >= 2 && stalled == 0 ? 20 : 7,
                    ExpeditionGoal.RecoverKnownTarget => visits >= 2 ? 15 : 6,
                    _ => 0
                };
                if (survey) score += 16;
                score += caution switch
                {
                    ExpeditionCaution.Cautious => recovering ? 15 : 3,
                    ExpeditionCaution.Usual => 10,
                    ExpeditionCaution.Bold => stalled > 0 ? 14 : 4,
                    _ => 0
                };
                var briefing = new ExpeditionBriefing(goal.Goal, variation, caution, goal.TargetId);
                if (destination.Briefings.Supports(briefing)) yield return (briefing, score, $"goal {goal.Name}, caution {caution}");
            }
        }
    }

    internal static TripReward Reward(TavernView before, TavernView after, LibraryEntry expedition, string id)
    {
        var old = before.Destinations.FirstOrDefault(d => d.Id == id);
        var current = after.Destinations.FirstOrDefault(d => d.Id == id);
        int Rooms(DestinationView? d) => d?.DungeonKnowledge?.Rooms.Length ??
            d?.SiteKnowledge?.PublishedTags.Count(t => t.Kind == SiteTagKind.Room) ?? 0;
        int Passages(DestinationView? d) => d?.DungeonKnowledge?.Passages.Length ?? d?.SiteKnowledge?.MappedPassages.Length ?? 0;
        int Finds(DestinationView? d) => d?.DungeonKnowledge?.Finds.Count(f => f.Collected) ??
            d?.SiteKnowledge?.ReportedCoinPickups.Length ?? 0;
        int rooms = Math.Max(0, Rooms(current) - Rooms(old));
        int passages = Math.Max(0, Passages(current) - Passages(old));
        int finds = Math.Max(0, Finds(current) - Finds(old));
        int destinations = after.Destinations.Count(d => before.Destinations.All(other => other.Id != d.Id));
        int silver = expedition.Reports.Sum(r => r.TreasureSilver);
        var members = after.Roster.Where(h => expedition.Roster.Contains(h.Person.Id)).ToArray();
        int dead = members.Count(h => h.Status == Whereabouts.ConfirmedDead);
        int missing = members.Count(h => h.Status is Whereabouts.ReportedMissing or Whereabouts.Disappeared or Whereabouts.Away);
        int injuries = members.Sum(h => Math.Max(0, (before.Roster.FirstOrDefault(b => b.Person.Id == h.Person.Id)?.Condition?.Wounds ?? 0)
            - (h.Condition?.Wounds ?? 0)));
        long delta = after.TreasuryKreuzer - before.TreasuryKreuzer;
        int score = silver + rooms * 20 + passages * 15 + destinations * 100 + finds * 10
            - dead * 200 - missing * 100 - injuries * 10;
        return new(score, silver, rooms, passages, destinations, finds, dead, missing, injuries, delta);
    }

    private static int Jitter(ulong seed, int tick, string key, int range)
    {
        ulong hash = seed ^ (uint)tick;
        foreach (char character in key) hash = unchecked((hash ^ character) * 1099511628211UL);
        return (int)(hash % (uint)range);
    }
}
