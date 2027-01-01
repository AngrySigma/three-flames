using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class WiesenSpellTests
{
    private static readonly DungeonSite Icehouse = JsonSerializer.Deserialize<DungeonSite>(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "content/dungeons/wiesen.json")),
        new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower })!;

    // Start at the actual room or near end of the actual passage. Keep the
    // authored trigger, checks, follow-ups, enemies, and opening conditions.
    private static DungeonSite At(string contact)
    {
        var trigger = Icehouse.Triggers.Single(t => t.Id == "wiesen-" + contact);
        var edge = Icehouse.Edges.SingleOrDefault(e => e.Id == trigger.Location);
        return Icehouse with
        {
            Approach = Icehouse.Approach with { To = edge?.From ?? trigger.Location },
            Edges = edge == null ? [] : [edge], Triggers = [trigger],
            Rooms = [.. Icehouse.Rooms.Select(r => r with { Wandering = null })]
        };
    }

    private static IEnumerable<Expedition> Runs(DungeonSite site, string spell, params string[] supplies)
    {
        var caster = TownFixtures.Applicants.Single(p => p.Id == "scholar") with { Level = 3, Spellbook = [spell] };
        var town = TownState.New(37);
        town = town with
        {
            Tick = 5, GeneratedRecruitmentEnabled = true, FirstPlayable = true, Wiesen = site,
            ApplicantProfiles = town.ApplicantProfiles.Add(caster.Id, caster),
            Negotiations = town.Negotiations.Add(caster.Id, new(12, 10, OfferTerms.Improved) { OfferTick = 0 }),
            PreparedSpells = town.PreparedSpells.Add(caster.Id, spell)
        };
        var group = new TravelGroup(Activity.Delve, 1, [new(caster.Id, new(24, 24, 24, 24, true), [.. supplies])], []);
        for (ulong seed = 1; seed <= 256; seed++)
        {
            var trip = new Expedition(new(3, site.Id, ExpeditionOrder.Explore, [caster.Id], [], []), group, null, seed, []);
            var opening = town with { Expeditions = [trip] };
            var result = new CompletedWatch(opening).CloseAfterPlayerAction(opening);
            var outcome = result.Expeditions.Single();
            var casts = outcome.Decisions.Where(d => d.Context == "ExpeditionSpell" && d.Selection.Action == spell);
            if (result.PreparedSpells.IsEmpty)
            {
                Assert.True(Assert.Single(casts).Selection.IsValidReplay());
                yield return outcome;
            }
            else Assert.Empty(casts);
        }
    }

    [Fact]
    public void AuthoredOpeningsAreValidatedIncludingTheOppositeSideOfTheDoor()
    {
        Assert.True(Icehouse.IsValid());
        var shelf = Icehouse.Stages.Single(s => s.Id == "wiesen-barred-shelf-stage");
        Assert.Equal("wiesen-vent-bar-stage/wiesen-open-vent", shelf.KnockOpens);
        foreach (var invalid in new[] { "missing/wiesen-open-vent", "wiesen-vent-bar-stage/missing",
                     "wiesen-bastian-e07-stage/wiesen-decline-bastian-e07" })
        {
            var broken = Icehouse with { Stages = Icehouse.Stages.Replace(shelf, shelf with { KnockOpens = invalid }) };
            Assert.False(broken.IsValid());
        }
    }

    [Theory]
    [InlineData("barred-shelf", "barred-shelf", 0)]
    [InlineData("vent-tool", "vent-tool", 0)]
    [InlineData("vent-bar", "vent-bar", 0)]
    [InlineData("vent-bar", "swollen-door", 1)]
    public void KnockOpensTheSharedShortcut(string contact, string target, int priorTurns)
    {
        var site = At(contact);
        string stage = $"wiesen-{target}-stage";
        Assert.NotNull(site.Stages.Single(s => s.Id == stage).KnockOpens);
        var trip = Runs(site, "Knock", contact == "vent-tool" ? ["lantern", "lamp-oil", "crowbar"] : ["lantern", "lamp-oil"])
            .First(t => t.Main!.Log.Any(o => o.Subject == stage && o.DungeonText?.Contains("cast Knock") == true));
        var delve = trip.DungeonDelve!;
        Assert.Contains("wiesen-vent-open", delve.World.Flags);
        Assert.Contains(trip.Main!.Log, o => o.Subject == "wiesen-draft-cue");
        Assert.Equal("lamp-oil", Assert.Single(trip.UsedSupplies));
        Assert.Equal(0, delve.NoiseChecks);
        if (contact == "barred-shelf")
            Assert.Contains(delve.Turns, t => t.Location == "wiesen-e13" && t.Action == "move");
        else Assert.Equal(priorTurns, delve.Turns.Length);
    }

    [Theory]
    [InlineData("lid", "lid", "dowry", "dowry")]
    [InlineData("lid", "jam", "dowry", "dowry")]
    [InlineData("base", "base", "spring", "offerings")]
    [InlineData("grille", "grille", "grille", "box")]
    public void KnockExposesThePrizeAndCollectionIsSeparate(string contact, string target, string flag, string prize)
    {
        var site = At(contact);
        string stage = $"wiesen-{target}-stage";
        Assert.NotNull(site.Stages.Single(s => s.Id == stage).KnockOpens);
        var trip = Runs(site, "Knock", "lantern", "lamp-oil").First(t =>
            t.Main!.Log.Any(o => o.Subject == stage && o.DungeonText?.Contains("cast Knock") == true));
        var delve = trip.DungeonDelve!;
        Assert.Contains($"wiesen-{flag}-open", delve.World.Flags);
        Assert.DoesNotContain("wiesen-spring-cracked", delve.World.Flags);
        Assert.DoesNotContain("wiesen-hook-rigged", delve.World.Flags);
        Assert.Contains(trip.Main!.Log, o => o.Subject == $"wiesen-{prize}-exposed-cue");
        var item = delve.World.Objects.Single(o => o.Id == $"wiesen-{prize}");
        Assert.True(item.Exposed || item.Claim.HasValue);
        Assert.Equal(item.Claim.HasValue, trip.Decisions.Any(d => d.Selection.Action == "take:" + item.Id));
        Assert.Equal((target == "jam" ? 1 : 0) + (item.Claim.HasValue ? 1 : 0), delve.Turns.Length);
        Assert.Equal(0, delve.NoiseChecks);
    }

    [Fact]
    public void TheGrilleCostsNoExplorationTurnWhenOnlyKnockCanOpenIt()
    {
        var grille = At("grille");
        // Approach from a cleared post so the return budget includes one passage.
        var edge = Icehouse.Edges.Single(e => e.Id == "wiesen-e08") with { InwardFlag = null };
        var site = grille with { Approach = grille.Approach with { To = edge.To }, Edges = [edge] };
        var trip = Runs(site, "Knock", "lantern", "lamp-oil").First();
        var forecast = trip.Decisions.Single(d => d.Selection.Action == "action:wiesen-grille").DungeonLight!;
        Assert.Equal(forecast.ReturnNow, forecast.Advance.Single(p => p.Choice == "action:wiesen-grille").Current);
    }

    [Fact]
    public void LightAllowsInspectionAtTheGrilleWithoutAFlame()
    {
        var trip = Runs(At("grille"), "Light").First();
        Assert.Contains(trip.Main!.Log, o => o.Action == "CastLight" && o.Value == 9);
        Assert.Contains(trip.Main.Log, o => o.Subject == "wiesen-grille-cue");
        Assert.DoesNotContain("wiesen-grille-open", trip.DungeonDelve!.World.Flags);
    }

    [Theory]
    [InlineData("bastian-e07")]
    [InlineData("bastian-e08")]
    [InlineData("ruprecht-e09")]
    [InlineData("ruprecht-e10")]
    public void SleepAllowsCrossingOnlyWhileThePostIsUnguarded(string contact)
    {
        var site = At(contact);
        var edge = site.Edges.Single();
        var runs = Runs(site, "Sleep", "lantern", "lamp-oil");
        var trip = runs.First(t => Duration(t) > 1);
        var delve = trip.DungeonDelve!;
        Assert.Equal(2, delve.Turns.Count(t => t.Location == edge.Id && t.Action == "move"));
        Assert.Single(delve.Fights);
        Assert.Single(trip.Decisions, d => d.Context == "DungeonStage:" + site.Triggers.Single().Stage);
        Assert.DoesNotContain(edge.InwardFlag!, delve.World.Flags);
        Assert.Empty(trip.Main!.Victories);
        Assert.DoesNotContain(trip.Main.Log, o => o.Subject == $"wiesen-{contact}-clear-cue");
        var guard = Assert.Single(delve.World.Opponents);
        Assert.True(guard.Remaining > 0);
        Assert.False(guard.Displaced);

        var awake = runs.First(t => Duration(t) == 1);
        Assert.Equal(2, awake.Decisions.Count(d => d.Context == "DungeonStage:" + site.Triggers.Single().Stage));

        static int? Duration(Expedition trip) =>
            trip.Main!.Log.Single(o => o.DungeonText?.Contains("cast Sleep") == true).Value;
    }

    [Theory]
    [InlineData("bastian-e07", "bastian-e08")]
    [InlineData("ruprecht-e09", "ruprecht-e10")]
    public void TheOtherApproachSharesTheSameSleeper(string first, string other)
    {
        var near = At(first);
        var far = At(other);
        var site = near with { Edges = near.Edges.AddRange(far.Edges), Triggers = near.Triggers.AddRange(far.Triggers) };
        var trip = Runs(site, "Sleep", "lantern", "lamp-oil").First(t =>
            t.Main!.Log.Any(o => o.DungeonText?.Contains("cast Sleep") == true && o.Value == 4) &&
            t.DungeonDelve!.Turns.Any(turn => turn.Location == far.Edges.Single().Id));
        Assert.Single(trip.DungeonDelve!.Fights);
        Assert.DoesNotContain(trip.Decisions, d => d.Context == "DungeonStage:" + far.Triggers.Single().Stage);
        Assert.DoesNotContain(near.Edges.Single().InwardFlag!, trip.DungeonDelve.World.Flags);
    }

    [Theory]
    [InlineData("bastian-e07")]
    [InlineData("ruprecht-e09")]
    public void MagicMissileCanStrikeEachLivingGuard(string contact)
    {
        var trip = Runs(At(contact), "Magic Missile", "lantern", "lamp-oil").First();
        var shot = Assert.Single(trip.Main!.Log, o => o.DungeonText?.Contains("cast Magic Missile") == true);
        Assert.InRange(shot.Value!.Value, 3, 9);
    }
}
