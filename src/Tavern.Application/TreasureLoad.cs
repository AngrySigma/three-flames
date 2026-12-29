using System.Collections.Generic;
using System.Linq;
using Tavern.Core.Expeditions;
using Tavern.Core.Town;

namespace Tavern.Application;

// One line per physical load. Cash has already been divided at settlement.
public sealed record TreasureLoad(string Id, string CarrierId, int Sechser)
{
    public static string ArtKey => TownFixtures.Treasure.Id;
    public string Label => $"{TownFixtures.Treasure.Name} · {MoneyText.FromSechser(Sechser)}";

    public static IEnumerable<TreasureLoad> From(ReturnReport report) =>
        from member in report.Returned
        from item in member.Loot
        where item.Divisible
        select new TreasureLoad(item.Id, member.Id, item.SilverValue);
}
