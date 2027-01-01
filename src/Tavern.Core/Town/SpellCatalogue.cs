using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Tavern.Core.Content;

namespace Tavern.Core.Town;

internal sealed record SpellEntry(string Name, string Context);

internal sealed class SpellCatalogue
{
    // Fingerprint only the supported save IDs for each tradition, independent
    // of tier, order and prose. No second catalogue of names in the engine.
    private const string WizardIds = "CCDBC0CEDC4B09A6421119A18DDFFACA2D196FE370059C4FD30F737214468866";
    private const string ClericIds = "256BC669487D49638601B1BA60F39465B745EC031DAB580EFF46C7509C74A4CE";
    internal static SpellCatalogue Current { get; } = Load();
    private readonly Dictionary<string, string> contexts = new(StringComparer.Ordinal);
    internal ImmutableArray<ImmutableArray<string>> WizardTiers { get; }
    internal ImmutableArray<string> Miracles { get; }

    private static SpellCatalogue Load()
    {
        if (GameData.Files("spells").Length != 4)
            throw new InvalidDataException("Expected wizard-1, wizard-2, wizard-3 and cleric-1 JSON files in content/spells.");
        return new([.. Enumerable.Range(1, 3).Select(i => GameData.Read<SpellEntry[]>($"spells/wizard-{i}.json"))],
            GameData.Read<SpellEntry[]>("spells/cleric-1.json"));
    }

    internal SpellCatalogue(SpellEntry[][] wizard, SpellEntry[] cleric)
    {
        if (wizard.Length != 3 || wizard[0].Length < 2)
            throw new InvalidDataException("content/spells requires three Wizard tiers and at least two starting spells.");
        WizardTiers = [.. wizard.Select((rows, i) => Register(rows, $"wizard-{i + 1}"))];
        Miracles = Register(cleric, "cleric-1");
        CheckIds(WizardTiers.SelectMany(names => names), WizardIds, "Wizard");
        CheckIds(Miracles, ClericIds, "Cleric");
    }

    private ImmutableArray<string> Register(SpellEntry[] entries, string file)
    {
        string path = $"content/spells/{file}.json";
        if (entries.Length == 0) throw new InvalidDataException($"{path} has no entries.");
        foreach (var entry in entries)
        {
            if (entry == null || string.IsNullOrWhiteSpace(entry.Name) || entry.Name.Any(char.IsControl))
                throw new InvalidDataException($"{path} needs a non-empty spell name.");
            if (string.IsNullOrWhiteSpace(entry.Context) || entry.Context.Any(char.IsControl))
                throw new InvalidDataException($"{path} needs a single line of context for {entry.Name}.");
            if (!contexts.TryAdd(entry.Name, entry.Context))
                throw new InvalidDataException($"{path} duplicates {entry.Name}.");
        }
        return [.. entries.Select(entry => entry.Name)];
    }

    private static void CheckIds(IEnumerable<string> names, string expected, string tradition)
    {
        var ids = string.Join("\n", names.Order(StringComparer.Ordinal));
        if (Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(ids))) != expected)
            throw new InvalidDataException($"content/spells has unknown or missing {tradition} IDs. Check spelling and case.");
    }

    internal int WizardLevel(string spell)
    {
        for (int i = 0; i < WizardTiers.Length; i++)
            if (WizardTiers[i].Contains(spell)) return i + 1;
        return 0;
    }

    internal string Context(string spell) => spell != null && contexts.TryGetValue(spell, out var context)
        ? context : "Exploration";
}
