using Tavern.Application;
using Tavern.Core.Expeditions;
using Tavern.Core.Town;

if (args.FirstOrDefault() == "--matched")
{
    if (args.Length != 3 || !int.TryParse(args[1], out int first) || first < 0 ||
        !int.TryParse(args[2], out int runs) || runs <= 0)
    {
        Console.Error.WriteLine("Usage: QuarrySurvey --matched FIRST_SEED COUNT");
        Environment.ExitCode = 2;
        return;
    }
    await MatchedSurvey.Run((ulong)first, runs);
    return;
}

// Reproduce the linked quarry journeys in issue 7 with ordinary public commands.
bool bold = args.Contains("--bold");
int count = args.Length == 0 ? 100 : int.Parse(args[0]);
Console.WriteLine("seed,visit,sent,returned,newWounds,share,fights,encounters,silt,draws,signs,responses,hostile,retreats,dead,rounds,attacks,ambushes");
for (ulong seed = 1; seed <= (ulong)count; seed++)
{
    var game = GameSession.NewBundledCampaign(seed: seed);
    await game.CommitAsync(new StartRecruitment(0));
    foreach (var a in game.GetView().Applicants.Where(a => a.Person.Level == 1).Take(4))
        await game.CommitAsync(new Offer(0, a.Person.Id, OfferTerms.Improved));
    await game.CommitAsync(new FinishRecruitment(0));
    for (int visit = 0; visit < 4; visit++)
    {
        var view = game.GetView();
        int tick = view.Time.Tick;
        var ids = view.Roster.Where(h => h.Status == Whereabouts.InTown && h.Condition?.Mobile == true)
            .Select(h => h.Person.Id).ToArray();
        if (ids.Length == 0 || !(await game.CommitAsync(new StartExpeditionPreparation(tick))).Committed) break;
        var trip = new Dispatch(tick, new PartyDraft([.. ids], [])
            { SupplyQuantities = [new("lantern", 1), new("lamp-oil", 1)] },
            visit == 0 ? "thuins-old-quarry" : "ktt-old-quarry", ExpeditionOrder.Explore);
        if (bold) trip = trip with { Briefing = new(ExpeditionGoal.Explore, Caution: ExpeditionCaution.Bold) };
        if (!(await game.CommitAsync(trip)).Committed) break;
        for (int i = 1; i <= 3; i++)
        {
            var step = await game.CommitAsync(new Pass(tick + i));
            if (!step.Committed) break;
            // Keep the survey's opening roster unchanged.
            if (step.View.Visitor is { } visitor)
                await game.CommitAsync(new AnswerIntroduction(step.View.Time.Tick, visitor.Id, false));
        }
        var reports = game.GetView().Library.Last().Reports;
        var returned = reports.SelectMany(r => r.Returned).ToArray();
        var delve = game.GetDeveloperDungeonDelve(tick + 1);
        var fights = delve == null ? "" : string.Join("|", delve.Fights.Select(f => f.Id));
        int injured = returned.Count(m => m.Health.Wounds <
            view.Roster.Single(h => h.Person.Id == m.Id).Condition!.Wounds);
        int silver = reports.Sum(r => r.Settlement?.TavernSilver ?? 0);
        bool silt = reports.SelectMany(r => r.Log).Any(o => o.Action == "DungeonPickupTaken" && o.Subject == "ktt-horses-basin-silt");
        var decisions = game.GetDeveloperDecisions(tick + 1);
        int draws = decisions.Count(d => d.Context.StartsWith("DungeonWandering:", StringComparison.Ordinal));
        var signs = new[] { "ktt-shallow-small-sign-cue", "ktt-shallow-fox-sign-cue",
            "ktt-deep-stone-sign-cue", "ktt-deep-distant-sign-cue" };
        int witnessed = reports.SelectMany(r => r.Log).Count(o => signs.Contains(o.Subject));
        int responses = decisions.Count(d => d.Context is "DungeonStage:ktt-loose-dogs" or
            "DungeonStage:ktt-runaway" or "DungeonStage:ktt-cup-bearers" or "DungeonStage:ktt-rockfall"
            or "DungeonStage:ktt-make-way");
        int hostile = delve?.Fights.Count(f => f.Wandering) ?? 0;
        int retreats = delve?.Fights.Count(f => !f.Won) ?? 0;
        int dead = game.GetView().Memorial.Count(r => ids.Contains(r.AdventurerId));
        int rounds = delve?.Fights.Sum(f => f.Rounds) ?? 0;
        int attacks = delve?.Fights.Sum(f => f.EnemyAttacks) ?? 0;
        int ambushes = delve?.Fights.Count(f => f.Opening?.Ambush == true) ?? 0;
        Console.WriteLine($"{seed},{visit},{ids.Length},{returned.Length},{injured},{silver},{delve?.Fights.Length ?? 0},{fights},{silt}," +
            $"{draws},{witnessed},{responses},{hostile},{retreats},{dead},{rounds},{attacks},{ambushes}");
    }
}
