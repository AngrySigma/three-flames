using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Tavern.Core.Content;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Core.Tests;

public sealed class EconomySettingsTests
{
    [Fact]
    public void EditedDiscountsStartAtTheirThresholdAndNeverMakeGoodsFree()
    {
        var settings = EconomySettings.Current with { Discounts = [new(2, 4), new(7, 18)] };
        settings.Validate();
        Assert.Equal(0, settings.DiscountAt(1));
        Assert.Equal(4, settings.DiscountAt(2));
        Assert.Equal(4, settings.DiscountAt(6));
        Assert.Equal(18, settings.DiscountAt(7));
        Assert.Equal(83, TownServices.Quote(101, settings.DiscountAt(9)));
        foreach (var bad in new[]
        {
            settings with { StartingSechser = int.MaxValue },
            settings with { WorkSechser = -1 },
            settings with { StartingBeds = 0 },
            settings with { MaxTreatmentDays = int.MaxValue },
            settings with { CommissionWatches = 0 },
            settings with { Discounts = [new(2, 10), new(2, 20)] },
            settings with { Discounts = [new(1, 10), new(2, 9)] },
            settings with { Discounts = [new(1, 100)] }
        })
            Assert.Throws<InvalidDataException>(() => bad.Validate());
    }

    [Fact]
    public void PayNeedsExactKindsAndBothWeeklyRates()
    {
        var rates = GameData.Read<Dictionary<string, PlaytestEconomy.Pay>>("balance/weekly-pay.json");
        rates["Labourer"] = new(7, 16);
        Assert.Equal(16, PlaytestEconomy.ReadRates(rates)[HireKind.Labourer].Improved);
        rates.Add("labourer", new(4, 5));
        Assert.Throws<InvalidDataException>(() => PlaytestEconomy.ReadRates(rates));
        rates.Remove("labourer");
        rates.Remove("Adventurer");
        Assert.Throws<InvalidDataException>(() => PlaytestEconomy.ReadRates(rates));
        rates["Adventurer"] = new(20, 0);
        Assert.Throws<InvalidDataException>(() => PlaytestEconomy.ReadRates(rates));
    }

    [Fact]
    public void ServiceTermsRequireKnownSitesAndUniqueNames()
    {
        var rows = GameData.Read<TownServices.ServiceRow[]>("balance/services.json");
        int index = Array.FindIndex(rows, row => row.Service == "Treatment");
        var care = rows[index] with { Silver = 17 };
        rows[index] = care;
        Assert.Equal(17, TownServices.ReadServices(rows).Single(o => o.Service == TownService.Treatment).Silver);
        Assert.Throws<InvalidDataException>(() => TownServices.ReadServices(rows[..^1]));
        foreach (var bad in new[]
        {
            care with { Service = "5" }, care with { Service = "Lodging" },
            care with { SiteId = "unknown" }, care with { LeadWatches = 3 },
            care with { DailyCost = 1 }, care with { Silver = 0 }
        })
        {
            rows[index] = bad;
            Assert.Throws<InvalidDataException>(() => TownServices.ReadServices(rows));
        }
    }
}
