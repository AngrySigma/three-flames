using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Godot;
using Tavern.Core.Town;

namespace Tavern.Game;

internal enum MerchantPortraitState { Default, Rich }

public partial class TownScreen
{
    private sealed record SiteArt(string Description, Vector2 Anchor, string? Service = null);

    // Doorways on the expanded Sterzing painting. Keep landmarks in source pixels
    // so the narrow town view and the full map use the same registration.
    private static Vector2 Landmark(int x, int y) => new(x / 1672f, y / 941f);

    private static readonly Dictionary<string, SiteArt> SiteArtwork = new()
    {
        ["tavern"] = new("The tavern and its rooms.", Landmark(950, 608)),
        ["market"] = new("Provisions and ordinary expedition supplies at Stadtplatz.", Landmark(886, 228), "Browse provisions"),
        ["doctor"] = new("The physician sees patients at the Holy Spirit Hospital.", Landmark(1013, 190), "Arrange treatment"),
        ["smithy"] = new("The forge takes orders for weapons and metalwork.", Landmark(610, 124), "View commissions"),
        ["armory"] = new("The town armory deals in armour, helmets and shields.", Landmark(705, 476), "View equipment"),
        ["rathaus"] = new("The town hall stands opposite the armory.", Landmark(878, 459)),
        ["builders-yard"] = new("A timber yard just beyond the lower gate.", Landmark(1065, 718)),
        ["book-dealer"] = new("A book stall on the west side of Stadtplatz.", Landmark(672, 221)),
        ["graveyard"] = new("The memorial at the parish churchyard.", Landmark(703, 884))
    };

    private static string WithWatchCost(string label, CitySite site) => site.WatchCost switch
    {
        0 => label,
        1 => $"{label} · 1 watch",
        int count => $"{label} · {count} watches"
    };

    private Control ItemIcon(string id, int size)
    {
        string key = ItemArtKey(id);
        var slot = ArtSlot($"equipment/{key}", "Icon", 256, new Vector2(size, size));
        slot.TextureFilter = TextureFilterEnum.LinearWithMipmaps;
        if (key.StartsWith("silver-", StringComparison.Ordinal))
        {
            // A visible material cue even when ordinary and silver gear share an illustration.
            var rim = new Panel { MouseFilter = MouseFilterEnum.Ignore };
            rim.AddThemeStyleboxOverride("panel", Frame(Colors.Transparent, new Color("#cfdae1"), size >= 100 ? 3 : 2));
            Full(slot, rim);
        }
        return slot;
    }

    private static string ItemArtKey(string id)
    {
        // Gear returned from a body wraps the original item ID in kit:<owner>:<item>.
        if (id.StartsWith("kit:", StringComparison.Ordinal)) id = id[(id.LastIndexOf(':') + 1)..];
        if (id.StartsWith("expedition-journal-", StringComparison.Ordinal)) return "expedition-journal";
        if (SterzingMarketState.IsMarketInstance(id)) return PlaytestEconomy.SupplyKind(id);

        // Tools from the watch roster, paid calls and named hires carry their owner’s ID.
        return Regex.Replace(id, @"^(?:(?:watch-[0-9]+-[0-9]+|hand-[0-9]+|call|extra)-)?(?:recruit-[0-9]+|infantry|marksman|polearm|linkboy|labourer|cleric|fighter|specialist|scholar)(?:@[0-9]+)?-", "").Split('@')[0];
    }

    private sealed record Reply(string Text, int NextLine, Action? Choose = null);
    private sealed record Line(string Speaker, string Text, Reply[]? Replies = null);
    private sealed record Dialogue(string Name, string? Portrait, Line[] Lines, string? ExpeditionPortrait = null);

    internal MerchantPortraitState MerchantAppearance { get; set; } = MerchantPortraitState.Default;

    private (string Art, string Name)? TownContactPortrait(string siteId) => siteId switch
    {
        "market" => (MerchantAppearance == MerchantPortraitState.Rich ? "merchant_rich" : "merchant", "Merchant"),
        "doctor" => ("doctor", "Physician"),
        "smithy" => ("smith", "Smith"),
        "armory" => ("armorer", "Armorer"),
        "rathaus" => ("governor", "Governor"),
        "builders-yard" => ("builder", "Builder"),
        "book-dealer" => ("librarian", "Book dealer"),
        "graveyard" => ("gravedigger", "Gravedigger"),
        _ => null
    };

    private void DrawTownContactPortrait(string siteId)
    {
        if (dialogue != null || TownContactPortrait(siteId) is not { } contact) return;
        const float scale = 0.75f;
        center.ClipContents = false;
        var sprite = PlaceSprite(center, contact.Art, contact.Name, 1f - 0.89f * scale, 1f - 0.90f * scale, 1f, 1f,
            alignRight: true);
        sprite.ZIndex = CharacterPortraitLayer;
    }

    private Dialogue? FixturePersona(Adventurer person) =>
        person.AuthoredPersona && person.PortraitIndex == null ? Cast.GetValueOrDefault(person.Id) : null;

    private string? PortraitFor(Adventurer person, bool forExpedition = false)
    {
        if (FixturePersona(person) is { } persona)
            return (forExpedition ? persona.ExpeditionPortrait : null) ?? persona.Portrait;

        string? artClass = person.Kind switch
        {
            HireKind.Linkboy => "linkboy",
            HireKind.Labourer => "labourer",
            HireKind.Infantry => "mercenary_infantry",
            HireKind.Marksman => "mercenary_marksman",
            HireKind.Polearm => "mercenary_polearm",
            HireKind.Adventurer => person.Class switch
            {
                "Fighter" => "fighter",
                "Cleric" => "cleric",
                "Magic-User" => "magic_user",
                "Specialist" => "specialist",
                _ => null
            },
            _ => null
        };
        bool maleOnly = person.Kind is HireKind.Linkboy or HireKind.Labourer;
        if (artClass != null && (person.PortraitVariant != null || maleOnly))
        {
            if (maleOnly && person.PortraitVariant == RecruitPortraitVariant.Female) return null;
            string sex = person.PortraitVariant == RecruitPortraitVariant.Female ? "female" : "male";
            // Older saves could roll either outfit for the same second portrait.
            int? index = person.PortraitIndex;
            if (index is 2 or 3 && person.PortraitVariant == RecruitPortraitVariant.Female &&
                person.Kind is HireKind.Adventurer or HireKind.Marksman or HireKind.Polearm)
                index = OS.GetEnvironment("THREE_FLAMES_ALTERNATE_OUTFITS") == "1" ? 3 : 2;
            string suffix = index is > 1 ? $"_{index}" : "";
            return $"{artClass}_{sex}{suffix}";
        }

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

    private static string HireRole(Adventurer person) =>
        Retainers.IsMercenary(person) ? $"{Words(person.Kind)} mercenary" : person.Class;

    private Texture2D? PortraitHead(Adventurer person, bool forExpedition = false)
    {
        string? art = PortraitFor(person, forExpedition);
        if (art == null) return null;
        string path = $"res://art/town/heads/{art}.png";
        if (ResourceLoader.Exists(path)) return GD.Load<Texture2D>(path);

        var portrait = SpriteTexture(art);
        if (portrait == null) return null;
        // The tall bow and polearm props sit beside the face on the commissioned masters.
        bool commissioned = person.PortraitIndex is > 1 || Retainers.IsMercenary(person);
        float side = portrait.GetWidth() * (commissioned ? 0.43f : 0.55f);
        return new AtlasTexture
        {
            Atlas = portrait,
            Region = new Rect2((portrait.GetWidth() - side) / 2, commissioned ? 0 : portrait.GetHeight() * 0.04f, side, side),
            FilterClip = true
        };
    }

    private void SetPortraitIcon(Button button, Adventurer person, bool forExpedition = false)
    {
        button.Icon = PortraitHead(person, forExpedition);
        button.ExpandIcon = true;
        button.AddThemeConstantOverride("icon_max_width", 26);
        button.AddThemeConstantOverride("h_separation", 6);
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
