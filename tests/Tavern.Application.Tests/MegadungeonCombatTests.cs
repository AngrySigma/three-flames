using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class MegadungeonCombatTests
{
    private static readonly DungeonSite Site = JsonSerializer.Deserialize<DungeonSite>(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "content/dungeons/beneath-sterzing.json")),
        new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower })!;
    private static readonly DungeonOpponent Skeletons = new("bs-split-workings-skeletons", "two skeletons", 1, 0, 1, 0, 0, 4, 12)
        { Count = 2, SleepImmune = true };
    private static readonly DungeonOpponent Zombie = new("bs-split-workings-zombie", "a zombie", 2, 10, 12, 2, 1, 10, 12)
        { SleepImmune = true };
    private static readonly DungeonOpponent Folk = Skeletons with { Id = "bs-split-workings-folk-band", Name = "two strangers", SleepImmune = false };

    private static TownState Search(ulong seed, DungeonOpponent enemy, int depth = 1, int level = 1,
        bool fragile = false, bool equipped = true, string? spell = null)
    {
        var site = Site with
        {
            Opponents = [enemy], Triggers = [], Edges = [],
            Rooms = [.. Site.Rooms.Select(r => r.Id != "split-workings" ? r : r with { Depth = depth })],
            Wandering = [new("split-workings-watch", [new("quiet", 1, new("quiet-cue", "Dust.", "Silence."))])]
        };
        var person = TownFixtures.Applicants.Single(p => p.Id == (spell == null ? "fighter" : "scholar")) with
            { Level = level, AuthoredPersona = false, Spellbook = spell == null ? [] : [spell] };
        var town = TownState.New(seed);
        Condition health = fragile ? new(1, 1, 0, 0, true) : new(24, 24, 24, 24, true);
        var group = new TravelGroup(Activity.Delve, 1, [new(person.Id, health, ["lantern", "lamp-oil", "rope"])
            { PersonalKit = equipped ? default : [] }], []);
        var trip = new Expedition(new(3, "trestle-adit", ExpeditionOrder.Explore, [person.Id], [], []),
            group, null, seed, []) { Beneath = new("split-workings") };
        town = town with
        {
            Tick = 5, GeneratedRecruitmentEnabled = true, FirstPlayable = true, Beneath = site,
            ApplicantProfiles = town.ApplicantProfiles.Add(person.Id, person),
            Negotiations = town.Negotiations.Add(person.Id, new(12, 10, OfferTerms.Improved) { OfferTick = 0 }),
            Personalities = town.Personalities.SetItem(person.Id, Personality.Resolute),
            PreparedSpells = spell == null ? town.PreparedSpells : town.PreparedSpells.Add(person.Id, spell),
            Expeditions = [trip]
        };
        return new CompletedWatch(town).CloseAfterPlayerAction(town);
    }

    [Fact]
    public void TwoSkeletonsGiveOneWitnessedVictoryWithBothHitDiceAndOneHaul()
    {
        var trip = Search(5, Skeletons).Expeditions.Single();
        var party = trip.Main!;
        Assert.Equal(Activity.HomewardRoad, party.Activity);
        var win = Assert.Single(party.Victories);
        Assert.Equal(new[] { 1, 1 }, win.EffectiveHitDice);
        Assert.Equal(20, win.Experience);
        Assert.Single(party.Log, o => o.Subject == Skeletons.Id && o.DefeatedHitDice == 1);
        var spoils = Assert.Single(party.Members.Single().Loot, l => l.Id.EndsWith(":spoils"));
        Assert.Single(party.Log, o => o.Action == "DungeonPickupTaken" && o.Subject == spoils.Id && o.Value == spoils.SilverValue);
        Assert.Contains(trip.Decisions, d => d.Context == "DungeonFight:" + Skeletons.Id);
        Assert.All(trip.Decisions, d =>
        {
            Assert.True(d.Selection.IsValidReplay());
            Assert.Null(d.ExplorationTurn);
        });
    }

    [Fact]
    public void GearCanSaveTheLastFighterAndNeitherWithdrawalNorDeathContinuesTheSearch()
    {
        var naked = Search(42, Zombie, fragile: true, equipped: false).Expeditions.Single();
        var armoured = Search(42, Zombie, fragile: true).Expeditions.Single();
        var early = Search(12, Zombie, fragile: true).Expeditions.Single();
        Assert.Equal(Activity.Stranded, naked.Main!.Activity);
        Assert.Empty(naked.Main.Members);
        Assert.Equal("Died", naked.Main.Log[^1].Action);
        Assert.Equal(Activity.HomewardRoad, armoured.Main!.Activity);
        Assert.True(armoured.Main.Members.Single().Health.Mobile);
        Assert.Contains(armoured.Decisions, d => d.Context == "DungeonFight:" + Zombie.Id && d.Selection.Action == "Retreat");
        Assert.Equal(Activity.HomewardRoad, early.Main!.Activity);
        Assert.Contains(early.Decisions, d => d.Context == "RegionalReaction:" + Zombie.Id && d.Selection.Action == "Retreat");
        Assert.DoesNotContain(early.Main.Log, o => o.DungeonText?.StartsWith("We faced") == true);
        foreach (var trip in new[] { naked, armoured, early })
        {
            Assert.Empty(trip.Main!.Victories);
            Assert.DoesNotContain(trip.Main.Log, o => o.DefeatedHitDice > 0 || o.Action == "DungeonPickupTaken");
            Assert.DoesNotContain(trip.Decisions, d => d.Context.EndsWith("-watch") || d.Context.StartsWith("section-"));
        }
    }

    [Fact]
    public void ExperienceReducesThePressureToFleeWithoutForbiddingEntry()
    {
        static WeightedAction Retreat(int level) => Search(5, Zombie, depth: 3, level: level).Expeditions.Single()
            .Decisions.Single(d => d.Context == "RegionalReaction:" + Zombie.Id).Selection.EligibleActions.Single(a => a.Id == "Retreat");
        var novice = Retreat(1);
        var veteran = Retreat(3);
        Assert.Contains(new ActionContribution("OutOfDepth", 2), novice.Contributions);
        Assert.Equal(veteran.AdjustedWeight + 2, novice.AdjustedWeight);
    }

    [Fact]
    public void PreparedMagicWorksAgainstZombiesButSleepOnlyBypassesLivingFoes()
    {
        var missile = Search(5, Zombie, level: 3, spell: SpellPreparation.Missile);
        Assert.Empty(missile.PreparedSpells);
        Assert.Single(missile.Expeditions.Single().Main!.Log, o => o.Actor == "scholar" &&
            o.DungeonText?.Contains("Magic Missile") == true && o.Value > 0);
        var immune = Search(5, Zombie, level: 3, spell: SpellPreparation.Sleep);
        Assert.Equal(SpellPreparation.Sleep, immune.PreparedSpells["scholar"]);
        Assert.DoesNotContain(immune.Expeditions.Single().Decisions, d => d.Selection.Action == SpellPreparation.Sleep);
        var living = Search(5, Zombie with { Id = "bs-split-workings-dog", Name = "a dog", SleepImmune = false },
            level: 3, spell: SpellPreparation.Sleep);
        Assert.Empty(living.PreparedSpells);
        var party = living.Expeditions.Single().Main!;
        Assert.Contains(party.Log, o => o.DungeonText?.Contains("slipped past") == true);
        Assert.Empty(party.Victories);
        Assert.DoesNotContain(party.Members.Single().Loot, l => l.Id.EndsWith(":spoils"));
    }

    [Fact]
    public void PeopleCanParleyOrRushThePartyAndAttackingFriendlyPeopleEarnsNoCombatAward()
    {
        var peaceful = Search(5, Folk).Expeditions.Single();
        Assert.Contains(peaceful.Decisions, d => d.Context == "RegionalReaction:" + Folk.Id && d.Selection.Action == "ExchangeWords");
        Assert.DoesNotContain(peaceful.Main!.Log, o => o.DungeonText?.StartsWith("We faced") == true);
        var hostile = Search(42, Folk).Expeditions.Single();
        Assert.Contains(hostile.Main!.Log, o => o.DungeonText?.Contains("They rushed us") == true);
        var attack = Search(44, Folk).Expeditions.Single().Main!;
        Assert.Contains(attack.Log, o => o.DungeonText?.Contains("greeting") == true);
        Assert.Contains(attack.Log, o => o.DungeonText?.Contains("We overcame") == true);
        Assert.Empty(attack.Victories);
        Assert.DoesNotContain(attack.Log, o => o.DefeatedHitDice > 0 || o.Subject?.EndsWith(":spoils") == true);
    }

    [Fact]
    public async Task BundledRatsSettleOnceAndReplayAcrossBothSidesOfTheFight()
    {
        var dir = Directory.CreateTempSubdirectory("regional-combat-");
        try
        {
            string path = Path.Combine(dir.FullName, "game.json");
            var game = ScriptedCrew.BeforeCastle(path, 344);
            static async Task<TavernView> Accept(GameSession session, TownCommand command)
            {
                var result = await session.CommitAsync(command);
                Assert.True(result.Committed, $"{command} {result.Error}");
                return result.View;
            }
            static async Task Advance(GameSession session, int end)
            {
                while (session.GetView().Time.Tick < end)
                {
                    var view = session.GetView();
                    int tick = view.Time.Tick;
                    if (view.Visitor is { } visitor) await Accept(session, new AnswerIntroduction(tick, visitor.Id, false));
                    await Accept(session, new Pass(tick));
                }
            }

            await Accept(game, new GatherRumours(0));
            var call = await Accept(game, new StartRecruitment(1));
            foreach (var a in call.Applicants.Where(a => a.Person.Level == 1).Take(2))
                await Accept(game, new Offer(1, a.Person.Id, OfferTerms.Improved));
            var hired = await Accept(game, new FinishRecruitment(1));
            var draft = new PartyDraft([.. hired.Roster.Where(h => h.Condition?.Mobile == true).Select(h => h.Person.Id)], ["lantern", "lamp-oil"])
                { SupplyQuantities = [new("torch", 7), new("rations", 8)] };
            await Accept(game, new StartExpeditionPreparation(2));
            await Accept(game, new Dispatch(2, draft, "trestle-adit", ExpeditionOrder.Explore) { Confirmed = true });
            await Advance(game, 5);
            string copy = Path.Combine(dir.FullName, "copy.json");
            await game.SaveCopyAsync(copy);
            await Advance(game, 8);
            var replay = GameSession.Load(copy);
            await Advance(replay, 6);
            replay = GameSession.Load(copy);
            Assert.Empty(Assert.Single(replay.GetView().Library).Reports);
            var roll = Assert.Single(replay.GetDeveloperDecisions(3), d => d.Context == "RegionalContact");
            Assert.Equal(8, roll.Selection.EligibleActions.Length);
            Assert.Equal("bs-split-workings-tallow-rats", roll.Selection.Action);
            await Advance(replay, 8);
            Assert.Equal(File.ReadAllBytes(path), File.ReadAllBytes(copy));
            var report = Assert.Single(Assert.Single(GameSession.Load(copy).GetView().Library).Reports);
            Assert.Single(report.Settlement.CreditedFights);
            Assert.Equal(2, report.Settlement.Awards.Length);
            Assert.All(report.Settlement.Awards, a => Assert.Equal(15, a.CombatXp));
            var haul = Assert.Single(report.Returned.SelectMany(t => t.Loot), l => l.Id.EndsWith(":spoils"));
            Assert.True(haul.SilverValue > 0);
            Assert.Single(report.Log, o => o.Subject == haul.Id && o.Value == haul.SilverValue);
        }
        finally { dir.Delete(true); }
    }
}
