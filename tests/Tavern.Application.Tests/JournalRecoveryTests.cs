using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Tavern.Application;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class JournalRecoveryTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("journal-recovery-");
    private string Save => Path.Combine(directory.FullName, "town.json");
    private static readonly Observation Victory = new(5, "WolfBroke", "old-gallery", Mapped: true, Subject: "lost-wolves");
    private static readonly Observation OtherDeath = new(7, "Died", "lower-passage", "scholar", Mapped: true);

    public void Dispose() => directory.Delete(true);

    private GameSession AtLastBearer(bool separated, bool stranded = false)
    {
        const int departure = 3;
        ImmutableArray<string> roster = ["archer", "scholar"];
        var bearer = new Traveller("archer", new Condition(1, 7, 3, 3, true), ["rope", "shield"]) { ShieldReadied = true };
        var group = new TravelGroup(stranded ? Activity.Stranded : Activity.Delve, 1, [bearer],
            separated ? [Victory] : [Victory, OtherDeath])
            { Victories = [new("lost-wolves", roster, [1, 1, 1, 1])] };
        var other = new TravelGroup(Activity.Stranded, 0, [], [Victory, OtherDeath]);
        var entry = new LibraryEntry(departure, Expedition.Quarry, ExpeditionOrder.BringEveryoneBack, roster, [], [])
        {
            DispatchPacking = [new("archer", ["rope", "shield"]), new("scholar", [])]
        };
        var trip = new Expedition(entry, separated ? other : group, separated ? group : null, 0, []);
        // Reproduce the ordinary victorious seed-16 solo course at departure tick 31.
        const ulong stream = 0xD1B54A32D192ED03UL;
        ulong seed = unchecked(31 * stream ^ 2 * stream ^ 16UL);
        var town = TownState.New(seed) with
        {
            Tick = 7, SearchNumber = 1, Search = RecruitmentPhase.Closed, Expeditions = [trip],
            Negotiations = roster.Add("fighter").Add("fighter@2").ToImmutableSortedDictionary(id => id, _ => new Negotiation(12, 13, OfferTerms.Standard))
        };
        GameSession.New(Save, seed);
        var json = JsonNode.Parse(File.ReadAllText(Save))!;
        json["state"] = JsonSerializer.SerializeToNode(town, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower });
        // A pre-death v10 save can continue into a journal recovery.
        json["save_version"] = 10;
        json["rules_version"] = "encounter-equipment-1";
        json["content_version"] = "quarry-fixtures-7";
        json["state"]!.AsObject().Remove("holy_water");
        json["state"]!["expeditions"]![0]!.AsObject().Remove("journal");
        json["state"]!["expeditions"]![0]!.AsObject().Remove("missing_journals");
        File.WriteAllText(Save, json.ToJsonString());
        return GameSession.Load(Save);
    }

    private static async Task PassTo(GameSession game, int tick)
    {
        while (game.GetView().Time.Tick < tick)
            Assert.True((await game.CommitAsync(new Pass(game.GetView().Time.Tick))).Committed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FirstAccountComesHomeWithTheCarrierAndCreditsOnlyHerOwnFight(bool separated)
    {
        var game = AtLastBearer(separated);
        await PassTo(game, 30);
        game = GameSession.Load(Save);
        Assert.Empty(game.GetView().Library.Single().Reports);
        Assert.Empty(game.GetView().Memorial);
        Assert.Equal(Whereabouts.Disappeared, game.GetView().Roster.Single(h => h.Person.Id == "archer").Status);
        Assert.True((await game.CommitAsync(new Dispatch(30, new PartyDraft(["fighter"], [])))).Committed);
        await PassTo(game, 34);
        Assert.All(game.GetView().Library, e => Assert.Empty(e.Reports));
        Assert.Empty(game.GetView().Memorial);
        Assert.DoesNotContain("old-gallery", game.GetView().KnownLocations);

        string copy = Path.Combine(directory.FullName, "carried.json");
        await game.SaveCopyAsync(copy);
        foreach (var branch in new[] { game, GameSession.Load(copy) })
        {
            await PassTo(branch, 35);
            Assert.Empty(branch.GetView().Memorial);
            var arrival = await branch.CommitAsync(new Pass(35));
            Assert.Equal(31, Assert.Single(arrival.Arrivals).DepartureTick);
            var view = arrival.View;
            var historical = Assert.Single(view.Library[0].Reports);
            Assert.Equal(new JournalDelivery(31, "fighter", "archer"), historical.JournalDelivery);
            Assert.Equal((36, separated), (historical.ReturnTick, historical.SideReport));
            var journal = JournalProse.Render(view, new(3, 0))!;
            Assert.Equal((JournalAccountKind.Recovered, 36), (journal.Kind, journal.Arrival.Tick));
            Assert.Equal(31, journal.Recovery!.FinderDeparture.Tick);
            Assert.Equal(view.Roster.Single(h => h.Person.Id == "fighter").Person.Name, journal.Recovery.FinderName);
            Assert.Equal(view.Roster.Single(h => h.Person.Id == "archer").Person.Name, journal.Recovery.LastBearerName);
            var historicalWatches = journal.Days.SelectMany(d => d.Watches).ToArray();
            Assert.Equal(historical.Log.Select(o => o.Tick).Distinct(), historicalWatches.Select(w => w.Time.Tick));
            Assert.Equal($"{journal.Recovery.LastBearerName} died.", historicalWatches[^1].Lines[^1]);
            var findersJournal = JournalProse.Render(view, new(31, 0))!;
            Assert.Null(findersJournal.Recovery);
            Assert.Contains(findersJournal.Days.SelectMany(d => d.Watches).SelectMany(w => w.Lines),
                line => line == $"{journal.Recovery.FinderName} picked up the journal last carried by {journal.Recovery.LastBearerName}.");
            Assert.Empty(historical.Returned);
            Assert.Empty(historical.Settlement.Awards);
            Assert.Contains(Victory, historical.Log);
            Assert.Contains("old-gallery", view.KnownLocations);
            Assert.Equal(!separated, historical.Log.Contains(OtherDeath));
            Assert.Equal(!separated, view.KnownLocations.Contains("lower-passage"));
            Assert.Equal(Whereabouts.ConfirmedDead, view.Roster.Single(h => h.Person.Id == "archer").Status);
            Assert.Equal(separated ? Whereabouts.Disappeared : Whereabouts.ConfirmedDead,
                view.Roster.Single(h => h.Person.Id == "scholar").Status);
            Assert.Equal(separated ? new[] { "archer" } : new[] { "archer", "scholar" },
                view.Memorial.Select(m => m.AdventurerId).Order());
            Assert.All(view.Memorial, m =>
            {
                var linked = view.Library.Single(e => e.DepartureTick == m.Report.DepartureTick).Reports[m.Report.ReportIndex];
                Assert.Same(historical, linked);
                Assert.Contains(linked.Log, o => o.Action == "Died" && o.Actor == m.AdventurerId);
            });
            var archer = Assert.Single(view.Memorial, m => m.AdventurerId == "archer");
            Assert.Equal("Klara Auer", archer.Name);
            Assert.Equal(RecruitPortraitVariant.Female, archer.Person.PortraitVariant);
            Assert.Equal(archer.Person, view.Roster.Single(h => h.Person.Id == "archer").Person);
            Assert.Equal(new ReportReference(3, 0), archer.Report);
            Assert.Equal(13, archer.Person.Abilities.Strength);
            Assert.Equal(14, archer.Person.SavingThrows.Paralyse);
            Assert.True(archer.Equipment.RecordedAtDeath);
            Assert.Contains(archer.Equipment.Equipped, i => i.Id == "shield");
            Assert.Contains(archer.Equipment.Equipped, i => i.Name.Contains("bow", StringComparison.OrdinalIgnoreCase));
            Assert.Equal("rope", Assert.Single(archer.Equipment.Carried).Id);
            if (!separated)
                Assert.False(view.Memorial.Single(m => m.AdventurerId == "scholar").Equipment.RecordedAtDeath);

            var finding = Assert.Single(view.Library[1].Reports);
            Assert.Contains(finding.Log, o => o.Action == "RecoveredJournal" && o.Value == 3 && o.Actor == "fighter");
            Assert.DoesNotContain(Victory, finding.Log);
            Assert.Equal(new[] { "den-wolf" }, finding.Settlement.CreditedFights);
            var award = Assert.Single(finding.Settlement.Awards);
            Assert.Equal((25, 140), (award.CombatXp, award.TreasureXp));
            Assert.Single(view.CommonProperty, i => i.Kind == LootKind.Journal && i.TreasureXp == 0);
        }
        Assert.Equal(File.ReadAllBytes(Save), File.ReadAllBytes(copy));
        game = GameSession.Load(copy);
        Assert.False((await game.CommitAsync(new Pass(35))).Committed);
        Assert.Single(game.GetView().Library[0].Reports);
        Assert.True((await game.CommitAsync(new Dispatch(36, new PartyDraft(["fighter"], [])))).Committed);
        await PassTo(game, 45);
        var again = GameSession.Load(copy).GetView();
        Assert.DoesNotContain(again.Library.Last().Reports.SelectMany(r => r.Log), o => o.Action == "RecoveredJournal");
        Assert.Single(again.Library[0].Reports);
    }

    [Fact]
    public async Task JournalWithAMissingCarrierStaysOutOfTheLibrary()
    {
        var game = AtLastBearer(false);
        await PassTo(game, 30);
        await game.CommitAsync(new Dispatch(30, new PartyDraft(["fighter"], [])));
        await PassTo(game, 34);
        // Strand the actual carrier after pickup, then let the ordinary cutoff run.
        var json = JsonNode.Parse(File.ReadAllText(Save))!;
        var group = json["state"]!["expeditions"]![1]!["main"]!;
        Assert.Contains(group["members"]![0]!["loot"]!.AsArray(), i => (int?)i!["kind"] == (int)LootKind.Journal);
        group["activity"] = (int)Activity.Stranded;
        File.WriteAllText(Save, json.ToJsonString());
        game = GameSession.Load(Save);
        await PassTo(game, 58);

        game = GameSession.Load(Save);
        Assert.True((await game.CommitAsync(new Dispatch(58, new PartyDraft(["fighter@2"], [])))).Committed);
        await PassTo(game, 70);
        var view = GameSession.Load(Save).GetView();
        Assert.Empty(view.Library[0].Reports);
        var later = Assert.Single(view.Library.Last().Reports);
        Assert.Contains(later.Log, o => o.Action == "ReachedFork");
        Assert.DoesNotContain(later.Log, o => o.Action == "RecoveredJournal");
    }

    [Fact]
    public async Task CutoffWithAStrandedSurvivorLeavesNoJournalAtTheFork()
    {
        var game = AtLastBearer(false, stranded: true);
        await PassTo(game, 30);
        await game.CommitAsync(new Dispatch(30, new PartyDraft(["fighter"], [])));
        await PassTo(game, 36);
        var view = GameSession.Load(Save).GetView();
        Assert.Contains(view.Library.Last().Reports.Single().Log, o => o.Action == "ReachedFork");
        Assert.Empty(view.Library[0].Reports);
        Assert.DoesNotContain(view.CommonProperty, i => i.Kind == LootKind.Journal);
        Assert.DoesNotContain("old-gallery", view.KnownLocations);
    }
}
