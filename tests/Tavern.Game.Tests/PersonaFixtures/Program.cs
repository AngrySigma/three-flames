using System.Text.Json.Nodes;
using Tavern.Application;
using Tavern.Core.Expeditions;
using Tavern.Core.Town;

string Save(string name) => Path.Combine(args.Single(), name + ".json");
if (Directory.EnumerateFileSystemEntries(args.Single()).Any())
    throw new IOException("Use an empty temporary directory for the conversation fixtures.");

await Prepare(GameSession.NewBundledCampaign(seed: 36), combined: false);
await Prepare(GameSession.NewCampaign("content", seed: 88, fundedMarket: true), combined: true);

async Task Prepare(GameSession game, bool combined)
{
    TavernView View() => game.GetView();
    int Tick() => View().Time.Tick;

    async Task Act(TownCommand command)
    {
        var result = await game.CommitAsync(command with { Confirmed = true });
        if (!result.Committed) throw new InvalidOperationException($"{command} {result.Error}");
    }

    async Task ClearDecisions()
    {
        while (true)
        {
            var view = View();
            if (view.DailyAccounts.FirstOrDefault(a => a.Pending) is { } day)
                await game.AcknowledgeDailyAccountsAsync(day.Day);
            else if (view.Visitor is { } guest)
                await Act(new AnswerIntroduction(Tick(), guest.Id, true));
            else if (view.BlockingNotice is { } item)
                await game.AcknowledgeNoticeAsync(item.Id);
            else return;
        }
    }

    await ClearDecisions();
    await Act(new StartRecruitment(0));
    foreach (var applicant in View().Applicants.Where(a => a.Person.Level == 1).Take(4))
        await Act(new Offer(0, applicant.Person.Id, OfferTerms.Improved));
    await Act(new FinishRecruitment(0));

    if (combined)
    {
        // Match TavernSceneTests.FirstConfirmedDeathQueuesTheBrewerAutomaticallyBehindOtherVisitors.
        // Only this route fixes the recruits' traits so the queue includes Katryne and Mogens.
        string crew = Save("crew");
        await game.SaveCopyAsync(crew);
        var file = JsonNode.Parse(File.ReadAllText(crew))!;
        var traits = new[] { Personality.DawnChaser, Personality.Curious, Personality.Greedy, Personality.DawnChaser };
        for (int i = 0; i < traits.Length; i++)
            file["state"]!["personalities"]![$"recruit-{i + 1}"] = (int)traits[i];
        File.WriteAllText(crew, file.ToJsonString());
        game = GameSession.Load(crew);
    }

    int departure = combined ? 20 : 16;
    while (true)
    {
        await ClearDecisions();
        int tick = Tick();
        if (tick == departure + 3) break;
        if (tick is 1 or 5 || tick == departure)
        {
            var members = View().Roster.Where(h => h.Condition?.Mobile == true && h.Status == Whereabouts.InTown)
                .Select(h => h.Person.Id).ToArray();
            if (tick == departure)
            {
                if (!combined) await game.SaveCopyAsync(Save("roster"));
                members = [combined ? "fighter" : "cleric", "specialist"];
            }
            await Act(new StartExpeditionPreparation(tick));
            bool dark = combined && tick == departure;
            var party = new PartyDraft([.. members], dark ? [] : ["lantern"])
                { SupplyQuantities = dark ? [] : [new("lamp-oil", 1)] };
            await Act(new Dispatch(tick, party, tick == 5 ? "ktt-old-quarry" : "thuins-old-quarry", ExpeditionOrder.Explore));
        }
        // Learn a third site before the first quarry report to retain the visitor order.
        else if (tick == (combined ? 4 : 2)) await Act(new GatherRumours(tick));
        else if (tick > departure && !combined) await Act(new RunInn(tick));
        else await Act(new Pass(tick));
    }
    await game.SaveCopyAsync(Save(combined ? "combined" : "pair"));
}
