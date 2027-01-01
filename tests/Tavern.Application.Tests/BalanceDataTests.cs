using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Tavern.Core.Content;
using Tavern.Core.Expeditions;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class BalanceDataTests
{
    [Fact]
    public async Task CampaignUsesPublishedPurseWorkAndServices()
    {
        var settings = GameData.Read<JsonElement>("balance/economy.json");
        var game = GameSession.NewBundledCampaign();
        var view = game.GetView();
        long starting = settings.GetProperty("starting_sechser").GetInt32();
        long perWatch = settings.GetProperty("work_sechser").GetInt32();
        Assert.Equal(starting, view.TreasurySilver);
        Assert.Equal(settings.GetProperty("starting_beds").GetInt32(), view.Services!.Beds);
        Assert.Equal(settings.GetProperty("max_treatment_days").GetInt32(), TownServices.MaxTreatmentDays);
        Assert.Equal(settings.GetProperty("commission_watches").GetInt32(), SterzingMarketState.CommissionWatches);
        var services = GameData.Read<JsonElement[]>("balance/services.json");
        Assert.Equal(services.Select(s => s.GetProperty("service").GetString()),
            view.Services.Offers.Select(q => q.Offer.Service.ToString()));
        foreach (var row in services)
        {
            var quote = view.Services.Offers.Single(q => q.Offer.Service.ToString() == row.GetProperty("service").GetString());
            Assert.Equal(row.GetProperty("silver").GetInt32(), quote.PriceSilver);
            Assert.Equal(row.GetProperty("site_id").GetString(), quote.Offer.SiteId);
        }

        for (int tick = 0; tick < 4; tick++)
        {
            var result = await game.CommitAsync(new RunInn(tick));
            Assert.True(result.Committed, result.Error);
            long pending = tick == 3 ? 0 : (tick + 1) * perWatch;
            Assert.Equal(pending * PlaytestEconomy.KreuzerPerSechser, result.View.InnEarningsDueKreuzer);
        }
        Assert.Equal(starting + perWatch * 4, game.GetView().TreasurySilver);
        Assert.Equal(perWatch * 4 * PlaytestEconomy.KreuzerPerSechser, game.GetView().DailyAccounts[0].InnWorkKreuzer);
    }

    [Fact]
    public void WeeklyRatesCoverBothTermsForEveryKind()
    {
        var rates = GameData.Read<JsonElement>("balance/weekly-pay.json");
        foreach (var kind in Enum.GetValues<HireKind>())
        {
            var person = TownFixtures.Applicants[0] with { Kind = kind };
            var row = rates.GetProperty(kind.ToString());
            Assert.Equal(row.GetProperty("standard").GetInt32(), PlaytestEconomy.WeeklyPay(person, OfferTerms.Standard));
            Assert.Equal(row.GetProperty("improved").GetInt32(), PlaytestEconomy.WeeklyPay(person, OfferTerms.Improved));
        }
    }

    [Fact]
    public async Task EditedCityPriceAppliesToSellerPreparationAndBothSavedReceipts()
    {
        var directory = Directory.CreateTempSubdirectory("balance-test-");
        try
        {
            string path = Path.Combine(directory.FullName, "edited.json");
            string save = Path.Combine(directory.FullName, "town.json");
            var catalogue = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "vogelfrei.json")))!;
            var rope = catalogue["items"]!.AsArray().Single(row => row!["id"]!.GetValue<string>() == "rope")!;
            rope["city_price_kreuzer"] = 123;
            File.WriteAllText(path, catalogue.ToJsonString());
            var game = GameSession.NewWithMarket(path, save, seed: 4);
            Assert.Equal(123, game.GetView().MarketSupplies.Single(o => o.SupplyId == "rope").PriceKreuzer);
            Assert.True((await game.CommitAsync(new StartRecruitment(0))).Committed);
            Assert.Equal(TownOutcome.Hired, (await game.CommitAsync(new Offer(0, "fighter", OfferTerms.Improved))).Outcome);
            Assert.True((await game.CommitAsync(new FinishRecruitment(0))).Committed);
            long balance = game.GetView().TreasuryKreuzer;
            Assert.True((await game.CommitAsync(new StartTownVisit(1, "market"))).Committed);
            var paid = await game.CommitAsync(new FinishTownVisit(1) { MarketPurchase = new("rope", 1) });
            Assert.Equal(123, paid.MarketReceipt!.UnitPriceKreuzer);
            var draft = new PartyDraft(["fighter"], []) { SupplyQuantities = [new("rope", 2)] };
            Assert.Equal(123, game.PreviewParty(draft, "small-site").CostKreuzer);
            Assert.True((await game.CommitAsync(new StartExpeditionPreparation(2))).Committed);
            Assert.True((await game.CommitAsync(new Dispatch(2, draft, "small-site", ExpeditionOrder.Explore))).Committed);
            File.Delete(path);
            var loaded = GameSession.Load(save).GetView();
            Assert.Equal(balance - 246, loaded.TreasuryKreuzer);
            Assert.Equal(123, loaded.MarketSupplies.Single(o => o.SupplyId == "rope").PriceKreuzer);

            rope["city_price_kreuzer"] = 0;
            File.WriteAllText(path, catalogue.ToJsonString());
            Assert.Throws<InvalidDataException>(() => GameSession.NewWithMarket(path));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
