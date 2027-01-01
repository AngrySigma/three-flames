using Tavern.Application;
using Tavern.Core.Expeditions;
using Tavern.Core.Town;

// Run from the repository root with a fresh temporary directory.
string Save(string name) => Path.Combine(args.Single(), name + ".json");
if (Directory.EnumerateFileSystemEntries(args.Single()).Any())
    throw new IOException("Use an empty temporary directory for the spell fixtures.");
string save = Save("town");
var game = GameSession.NewWithContent("tests/Tavern.Application.Tests/Fixtures/pointcrawl-shallow.json",
    save, seed: 357, marketCataloguePath: "content/equipment/vogelfrei.json", fundedMarket: true,
    generatedRecruitment: true);

async Task Commit(TownCommand command)
{
    if (game.GetView().Visitor is { } guest)
        await game.CommitAsync(new AnswerIntroduction(command.ExpectedTick, guest.Id, false));
    var result = await game.CommitAsync(command);
    if (!result.Committed) throw new InvalidOperationException(result.Error);
    foreach (var day in game.GetView().DailyAccounts.Where(d => d.Pending))
        await game.AcknowledgeDailyAccountsAsync(day.Day);
}

await Commit(new StartRecruitment(0));
await Commit(new Offer(0, "recruit-3", OfferTerms.Improved));
await Commit(new FinishRecruitment(0));
await Commit(new GatherRumours(1));
File.Copy(save, Save("known"));
for (int tick = 2; tick < 5; tick++) await Commit(new Pass(tick));
// Supply the five loads for the casting threshold check in this copy only.
var study = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(save))!;
var stock = study["state"]!["purchased_supplies"]!.AsArray();
for (int i = 1; i <= 5; i++) stock.Add(i == 1 ? "pole" : $"pole@{i}");
File.WriteAllText(Save("study"), study.ToJsonString());
await Commit(new StartExpeditionPreparation(5));
await Commit(new Dispatch(5, new PartyDraft(["recruit-3"], ["torch"]), "keep-them-at-table", ExpeditionOrder.Explore));
await Commit(new Pass(6));
File.Copy(save, Save("away"));
