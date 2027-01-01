using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using Tavern.Core.Content;

namespace Tavern.Core.Town;

internal sealed record SearchChances(int First, [property: JsonRequired] int More, int AdvertisedFirst,
    [property: JsonRequired] int AdvertisedMore)
{
    internal (int First, int More) For(bool improved) =>
        improved ? (AdvertisedFirst, AdvertisedMore) : (First, More);

    // Repeated successes must eventually stop. Occupations skip the first roll.
    internal bool Valid(bool occupation) =>
        First is >= 1 and <= 6 && More is >= 0 and < 6 &&
        AdvertisedFirst >= First && AdvertisedFirst <= 6 && AdvertisedMore >= More && AdvertisedMore < 6 &&
        (!occupation || First == 6);
}

internal sealed record RecruitmentRules(int CallFeeSechser, int AdvertisedFeeSechser,
    [property: JsonRequired] int BaseRetainerPlaces, int SpecialistBaseWeight,
    [property: JsonRequired] int SpecialistRepeatBonus, int PreferredFaces, int ClassDrawFaces,
    int FighterArcherOneIn, Dictionary<string, int> TargetChances, SearchChances AnyClass, SearchChances AnyOccupation)
{
    private const string Path = "characters/recruitment.json";
    internal static readonly RecruitmentRules Current = GameData.Read<RecruitmentRules>(Path).Validate();

    internal RecruitmentRules Validate()
    {
        if (CallFeeSechser < 1 || AdvertisedFeeSechser < CallFeeSechser ||
            AdvertisedFeeSechser > int.MaxValue / PlaytestEconomy.KreuzerPerSechser)
            throw new InvalidDataException($"content/{Path} has invalid search fees.");
        if (BaseRetainerPlaces is < 0 or > 100 || SpecialistBaseWeight is < 1 or > 10000 ||
            SpecialistRepeatBonus is < 0 or > 10000 || FighterArcherOneIn < 2 ||
            PreferredFaces < 1 || ClassDrawFaces <= PreferredFaces || ClassDrawFaces > 100)
            throw new InvalidDataException($"content/{Path} has invalid recruitment weights or allowances.");
        if (AnyClass?.Valid(false) != true || AnyOccupation?.Valid(true) != true ||
            TargetChances == null || !TargetChances.Keys.ToHashSet().SetEquals(GeneratedRecruitment.Targets) ||
            TargetChances.Values.Any(chance => chance is < 1 or > 5))
            throw new InvalidDataException($"content/{Path} requires valid search odds for every class and occupation.");
        return this;
    }
}
