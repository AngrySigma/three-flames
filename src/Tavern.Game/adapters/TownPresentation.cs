using System;
using System.Collections.Generic;
using Godot;
using Tavern.Core.Town;

namespace Tavern.Game;

public partial class TownScreen
{
    private sealed record SiteArt(string Description, Vector2 Anchor, string? Service = null);

    private static readonly Dictionary<string, SiteArt> SiteArtwork = new()
    {
        ["tavern"] = new("The tavern and its rooms.", new(0.636f, 0.587f)),
        ["market"] = new("Provisions and ordinary expedition supplies at Stadtplatz.", new(0.564f, 0.234f), "Browse provisions"),
        ["doctor"] = new("The physician sees patients at the Holy Spirit Hospital.", new(0.682f, 0.190f), "Arrange treatment"),
        ["smithy"] = new("The forge takes orders for weapons and metalwork.", new(0.139f, 0.128f), "View commissions"),
        ["armory"] = new("The town armory deals in armour, helmets and shields.", new(0.276f, 0.460f), "View equipment"),
        ["rathaus"] = new("The town hall stands opposite the armory.", new(0.528f, 0.451f)),
        ["builders-yard"] = new("A timber yard just beyond the lower gate.", new(0.697f, 0.711f)),
        ["book-dealer"] = new("A book stall on the west side of Stadtplatz.", new(0.238f, 0.216f)),
        ["graveyard"] = new("The memorial at the parish churchyard.", new(0.291f, 0.953f))
    };

    private static string WithWatchCost(string label, CitySite site) => site.WatchCost switch
    {
        0 => label,
        1 => $"{label} · 1 watch",
        int count => $"{label} · {count} watches"
    };

    private Control ItemIcon(string id, int size)
    {
        string key = id.StartsWith("expedition-journal-", StringComparison.Ordinal)
            ? "expedition-journal"
            : id.Split('@')[0];
        return ArtSlot($"equipment/{key}", "Icon", 256, new Vector2(size, size));
    }

    private sealed record Reply(string Text, int NextLine);
    private sealed record Line(string Speaker, string Text, Reply[]? Replies = null);
    private sealed record Dialogue(string Name, string? Portrait, Line[] Lines, string? ExpeditionPortrait = null);

    private static readonly Dialogue SmithyPreview = new("Smith", null,
    [
        new("Smith", "What brings you to the forge?",
        [new("I’m looking to commission a blade.", 1), new("I’ll come back another time.", 2)]),
        new("Smith", "Then tell me who’s to carry it.", [new("End conversation", 3)]),
        new("Smith", "I’ll be here.")
    ]);

    private string? PortraitFor(Adventurer person, bool forExpedition = false)
    {
        if (reviewCast && Cast.TryGetValue(person.Id, out var persona))
            return (forExpedition ? persona.ExpeditionPortrait : null) ?? persona.Portrait;

        string? artClass = person.Class switch
        {
            "Fighter" => "fighter",
            "Cleric" => "cleric",
            "Magic-User" => "magic_user",
            "Specialist" => "specialist",
            _ => null
        };
        if (person.PortraitVariant is { } variant)
            return (artClass, variant) switch
            {
                ({ } role, RecruitPortraitVariant.Female) => $"{role}_female",
                ({ } role, RecruitPortraitVariant.Male) => $"{role}_male",
                _ => null
            };

        return person.Id.Split('@')[0] switch
        {
            "fighter" => "fighter_female",
            "archer" => "fighter_male",
            "scholar" => "magic_user_male",
            "specialist" => "specialist_female",
            "cleric" => "cleric_male",
            _ => null
        };
    }

    private Texture2D? PortraitHead(Adventurer person, bool forExpedition = false)
    {
        string? art = PortraitFor(person, forExpedition);
        if (art == null) return null;
        string path = $"res://art/town/heads/{art}.png";
        if (ResourceLoader.Exists(path)) return GD.Load<Texture2D>(path);

        // Use the head area of the existing portrait until the small exports are available.
        var portrait = SpriteTexture(art);
        if (portrait == null) return null;
        float side = portrait.GetWidth() * 0.55f;
        return new AtlasTexture
        {
            Atlas = portrait,
            Region = new Rect2((portrait.GetWidth() - side) / 2, portrait.GetHeight() * 0.04f, side, side),
            FilterClip = true
        };
    }

    // Authored small talk and portrait masters are used as layout fixtures for the campaign cast.
    private static readonly Dictionary<string, Dialogue> Cast = new()
    {
        ["fighter"] = new("Katryne Blome", "fighter_guard",
        [
            new("Katryne", "Who’s winning at dice over there?"),
            new("Elsbeth", "The fellow in the red cap. Why?"),
            new("Katryne", "That’s my cap. I’d best go win it back.")
        ]),
        ["scholar"] = new("Lorenzo Fasoli", "magic_user_cartographer",
        [
            new("Lorenzo", "What do you call the hill you can see from the door?"),
            new("Elsbeth", "Which one?"),
            new("Lorenzo", "Ah. I should’ve asked the man who gave me directions.")
        ]),
        ["specialist"] = new("Juliana Schlosser", "specialist_maid_home",
        [
            new("Juliana", "Did you see me carry six cups in one hand?"),
            new("Elsbeth", "I saw you carry five."),
            new("Juliana", "Then you missed the good part.")
        ], ExpeditionPortrait: "specialist_maid"),
        ["cleric"] = new("Mogens Pedersen", "cleric_brewer",
        [
            new("Mogens", "Would you taste this mead for me?"),
            new("Elsbeth", "What should I be tasting?"),
            new("Mogens", "You tell me. I’ve had my nose in it all day.")
        ])
    };
}
