using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Json;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class MegadungeonStageTests
{
    private static readonly DungeonSite Site = JsonSerializer.Deserialize<DungeonSite>(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "content/dungeons/beneath-sterzing.json")),
        new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower })!;
    private static readonly DungeonOutcome Success = new([new("regional-find", "small-cache", "We opened it.")]);
    private static readonly DungeonOutcome Failure = new([new("report", "failed", "We could not open it.")]);
    private static readonly DungeonOption Leave = new("decline", 1, 1, Failure, Purpose: "withdraw");

    private static TownState Run(DungeonStage stage, ImmutableArray<string> supplies, ulong seed = 1,
        bool landmark = false, int training = 0, bool prepared = false)
    {
        var site = Site with
        {
            // Isolate the staged decision from approach hazards, regional combat and other finds.
            Rooms = [.. Site.Rooms.Select(r => r with { Depth = 0, FindRate = 0, Sections = default, Surface = default })],
            Wandering = [new("split-workings-watch", [new("test-cache", 1,
                new("test-cache-cue", "A locked box.", "A tapping sound."), stage.Id)])],
            Stages = [stage],
            Triggers = landmark ? [new("second", "split-workings", "optional",
                new("second-cue", "Another box."), stage.Id, Requires: new([], [], KnownCue: "test-cache-cue"))] : []
        };
        var wizard = TownFixtures.Applicants.Single(p => p.Id == "scholar") with
            { Level = 3, Spellbook = ["Knock"] };
        wizard = wizard with { SkillIncreases = wizard.SkillIncreases.SetItem(SpecialistSkill.Tinkering, training) };
        var town = TownState.New(37);
        var group = new TravelGroup(Activity.Delve, 1, [new(wizard.Id, new(24, 24, 24, 24, true), supplies)], []);
        var trip = new Expedition(new(3, "trestle-adit", ExpeditionOrder.Explore, [wizard.Id], [], [])
            { Briefing = new(ExpeditionGoal.GetTheGold, Caution: ExpeditionCaution.Cautious) },
            group, null, seed, []) { Beneath = new("split-workings") };
        town = town with
        {
            Tick = 5, GeneratedRecruitmentEnabled = true, FirstPlayable = true, Beneath = site,
            ApplicantProfiles = town.ApplicantProfiles.Add(wizard.Id, wizard),
            Negotiations = town.Negotiations.Add(wizard.Id, new(12, 10, OfferTerms.Improved) { OfferTick = 0 }),
            Personalities = town.Personalities.SetItem(wizard.Id, Personality.Greedy | Personality.LightTouch),
            PreparedSpells = prepared ? town.PreparedSpells.Add(wizard.Id, "Knock") : town.PreparedSpells,
            Expeditions = [trip]
        };
        return new CompletedWatch(town).CloseAfterPlayerAction(town);
    }

    private static WeightedDecision[] Decisions(TownState town) => [.. town.Expeditions.Single().Decisions
        .Where(d => d.Context == "catch-stage").Select(d => d.Selection)];

    [Fact]
    public void CompleteKitIsSpentOnAttemptEvenIfItFailsAndCannotBeReusedAtLandmark()
    {
        var kit = new DungeonRequirement([], [], KnownCue: "test-cache-cue", CharacterClass: "Magic-User")
        {
            Equipment = [new([new(["rations", "lard"], Consume: true), new(["rations"])])]
        };
        var stage = new DungeonStage("catch-stage", [
            new("attempt", 100, 1, Success, new("skill", Modifier: -1), Failure, kit),
            new("fighter-only", 1, 1, Success, Requires: new([], [], CharacterClass: "Fighter")),
            new("needs-tools", 1, 1, Success, Requires: new([], [], Item: "crowbar")), Leave]);
        var without = Run(stage, ["lantern", "lamp-oil", "rations"]);
        Assert.Equal("decline", Assert.Single(Assert.Single(Decisions(without)).EligibleActions).Id);
        var town = Run(stage, ["lantern", "lamp-oil", "rations", "rations@2"], landmark: true);
        var draws = Decisions(town);
        Assert.Equal("attempt", draws[0].Action);
        Assert.Equal("decline", Assert.Single(draws[1].EligibleActions).Id);
        var trip = town.Expeditions.Single();
        Assert.Equal(new[] { "lamp-oil", "rations" }, trip.UsedSupplies.Select(PlaytestEconomy.SupplyKind));
        Assert.Single(trip.Main!.Members.Single().Supplies, id => PlaytestEconomy.SupplyKind(id) == "rations");
        Assert.Empty(trip.Main.Members.Single().Loot);
    }

    [Fact]
    public void OnePreparedCopyBuysOneOpeningAndDarknessOffersNoStage()
    {
        var stage = new DungeonStage("catch-stage", [new("unlock", 100, 1, Success) { Spell = "Knock" }, Leave]);
        var dark = Run(stage, [], prepared: true);
        Assert.Empty(Decisions(dark));
        Assert.Contains(dark.Expeditions.Single().Main!.Log, o => o.DungeonText == "A tapping sound.");
        Assert.Single(dark.PreparedSpells);
        Assert.Equal("decline", Assert.Single(Assert.Single(Decisions(Run(stage, ["lantern", "lamp-oil"]))).EligibleActions).Id);
        var town = Run(stage, ["lantern", "lamp-oil"], landmark: true, prepared: true);
        Assert.Empty(town.PreparedSpells);
        var trip = town.Expeditions.Single();
        Assert.Single(trip.Decisions, d => d.Context == "ExpeditionSpell" && d.Selection.Action == "Knock");
        Assert.Equal("decline", Assert.Single(Decisions(town)[1].EligibleActions).Id);
        Assert.Single(trip.Main!.Members.Single().Loot);
    }

    [Fact]
    public void TrainingChangesSuccessWhileVisibleApproachAndOrdersSupplyReplayableVotes()
    {
        var stage = new DungeonStage("catch-stage", [
            new("work-catch", 5, 1, Success, new("tinkering"), Failure, Purpose: "treasure"), Leave]);
        var cases = Enumerable.Range(1, 48).Select(seed => (
            Ordinary: Run(stage, ["lantern", "lamp-oil"], (ulong)seed),
            Trained: Run(stage, ["lantern", "lamp-oil"], (ulong)seed, training: 4))).ToArray();
        var decision = Assert.Single(Decisions(cases[0].Ordinary));
        Assert.True(decision.IsValidReplay());
        var votes = decision.EligibleActions[0].Contributions;
        Assert.Contains(new("GetTheGold", 8), votes);
        Assert.Contains(new("Trait:scholar:Greedy", 1), votes);
        Assert.Contains(new("Trait:scholar:LightTouch", 1), votes);
        Assert.Contains(new("KeeperCaution", 2), decision.EligibleActions[1].Contributions);
        Assert.Contains(cases, pair => pair.Ordinary.Expeditions.Single().Main!.Members.Single().Loot.IsEmpty &&
            !pair.Trained.Expeditions.Single().Main!.Members.Single().Loot.IsEmpty);
    }
}
