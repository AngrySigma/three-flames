using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using Tavern.Core.Content;

namespace Tavern.Core.Town;

internal sealed record SaveBand([property: JsonRequired] int FromLevel, int Paralyse, int Poison, int Breath,
    int Device, int Magic)
{
    internal SavingThrows Targets() => new(Paralyse, Poison, Breath, Device, Magic);
}

// Thresholds correspond to entering levels two through six. Retainers stay at zero.
internal sealed record ClassTable(string Name, int BaseWounds, [property: JsonRequired] int StaminaDie,
    ImmutableArray<int> Experience, ImmutableArray<int> WoundLevels, ImmutableArray<SaveBand> Saves)
{
    private static readonly Dictionary<string, ClassTable> Tables = Load();

    private static Dictionary<string, ClassTable> Load()
    {
        string[] names = ["Fighter", "Specialist", "Magic-User", "Cleric", "Linkboy", "Labourer", "Warrior"];
        var tables = new Dictionary<string, ClassTable>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            string path = $"classes/{name.ToLowerInvariant()}.json";
            var table = GameData.Read<ClassTable>(path);
            table.Validate(name);
            tables.Add(name, table);
        }
        if (GameData.Files("classes").Length != names.Length)
            throw new InvalidDataException("Unexpected file in content/classes.");
        return tables;
    }

    internal void Validate(string name)
    {
        bool advances = name is not ("Linkboy" or "Labourer" or "Warrior");
        int first = advances ? 1 : 0, last = advances ? 6 : 0;
        string path = $"content/classes/{name.ToLowerInvariant()}.json";
        if (Name != name || BaseWounds < 1 || BaseWounds > int.MaxValue - 5 ||
            StaminaDie is < 0 or > int.MaxValue / 6 || (StaminaDie == 0) != (name == "Warrior"))
            throw new InvalidDataException($"{path} has an invalid class, base_wounds or stamina_die.");
        if (Experience.IsDefault || Experience.Length != (advances ? 5 : 0) ||
            !Increasing(Experience, 1, int.MaxValue) || WoundLevels.IsDefault || !Increasing(WoundLevels, 2, last))
            throw new InvalidDataException($"{path} requires increasing experience and wound_levels.");
        if (Saves.IsDefaultOrEmpty || Saves[0]?.FromLevel != first ||
            Saves.Any(s => s == null || s.Paralyse is < 1 or > 20 || s.Poison is < 1 or > 20 ||
                s.Breath is < 1 or > 20 || s.Device is < 1 or > 20 || s.Magic is < 1 or > 20) ||
            !Increasing(Saves.Select(s => s.FromLevel), first, last))
            throw new InvalidDataException($"{path} needs ordered saves starting at level {first}, with targets from 1 to 20.");
    }

    private static bool Increasing(IEnumerable<int> values, int first, int last)
    {
        int previous = first - 1;
        foreach (int value in values)
        {
            if (value <= previous || value > last) return false;
            previous = value;
        }
        return true;
    }

    public static ClassTable For(string name) => Tables.TryGetValue(name, out var table) ? table :
        throw new ArgumentOutOfRangeException(nameof(name));

    public int? NextThreshold(int level) => level >= 1 && level <= Experience.Length ? Experience[level - 1] : null;

    internal SavingThrows SavesAt(int level)
    {
        for (int i = Saves.Length - 1; i > 0; i--)
            if (level >= Saves[i].FromLevel) return Saves[i].Targets();
        return Saves[0].Targets();
    }
}
