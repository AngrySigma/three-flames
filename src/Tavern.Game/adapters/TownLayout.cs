using System;
using System.Collections.Generic;
using Godot;

namespace Tavern.Game;

public partial class TownScreen
{
    private static readonly Color Brass = new("#9c7049");
    private static readonly Color Gold = new("#e5ba7b");
    private static readonly Color Cream = new("#f9e8cb");
    private static readonly Color Muted = new("#d5b99d");
    private static readonly Color Ink = new("#312017");
    private static readonly Color SoftInk = new("#644832");
    private static readonly Color Wood = new("#543626");
    private static readonly Color Paper = new("#e2c89d");
    private readonly TownFonts fonts = new();

    private readonly Dictionary<string, Texture2D> textures = new();
    private Control left = null!;
    private Control center = null!;
    private Control right = null!;
    private TextureRect panorama = null!;
    private Control townChrome = null!;
    private MarginContainer townMargin = null!;
    private Label notice = null!;
    private Control? dialogueOverlay;
    private Control? townMapOverlay;

    private void BuildShell()
    {
        // Menus, dialogue and the departure lineup only cover or reveal this layer.
        panorama = Illustration("sterzing", cover: true);
        Full(this, panorama);
        townChrome = new Control();
        Full(this, townChrome);
        townMargin = new MarginContainer();
        Insets(townMargin, 0, TopBeamHeight - BeamOverlap, 0, BottomBeamHeight - BeamOverlap);
        Full(townChrome, townMargin);

        var panels = new HBoxContainer();
        panels.AddThemeConstantOverride("separation", 0);
        townMargin.AddChild(panels);
        left = Pane(panels, 3);
        center = Pane(panels, 4);
        right = Pane(panels, 3);
        left.ZIndex = right.ZIndex = PanelContentLayer;

        BuildTownFrame();
        Resized += ResizeTownFrame;
    }

    private static Control Pane(HBoxContainer panels, float stretch)
    {
        var pane = new Control
        {
            ClipContents = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsStretchRatio = stretch
        };
        panels.AddChild(pane);
        return pane;
    }

    private static void Clear(Node pane)
    {
        foreach (Node child in pane.GetChildren())
        {
            pane.RemoveChild(child);
            child.QueueFree();
        }
    }

    private static VBoxContainer Column(int gap)
    {
        var column = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        column.AddThemeConstantOverride("separation", gap);
        return column;
    }

    private static void Insets(MarginContainer margin, int left, int top, int right, int bottom)
    {
        margin.AddThemeConstantOverride("margin_left", left);
        margin.AddThemeConstantOverride("margin_top", top);
        margin.AddThemeConstantOverride("margin_right", right);
        margin.AddThemeConstantOverride("margin_bottom", bottom);
    }

    private static void Full(Control parent, Control child)
    {
        parent.AddChild(child);
        child.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    private static void AnchorBetween(Control parent, Control child, float l, float t, float r, float b)
    {
        parent.AddChild(child);
        child.AnchorLeft = l;
        child.AnchorTop = t;
        child.AnchorRight = r;
        child.AnchorBottom = b;
    }

    private static ColorRect Solid(Color color)
    {
        var rect = new ColorRect { Color = color, MouseFilter = MouseFilterEnum.Ignore };
        rect.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        return rect;
    }

    private static StyleBoxFlat Frame(Color fill, Color border, int width = 1, int corner = 0)
    {
        var style = new StyleBoxFlat
        {
            BgColor = fill,
            BorderColor = border,
            ContentMarginLeft = 14,
            ContentMarginRight = 14,
            ContentMarginTop = 8,
            ContentMarginBottom = 8
        };
        style.SetBorderWidthAll(width);
        style.SetCornerRadiusAll(corner);
        return style;
    }

    private static void Surface(Control pane, Color color, bool wood)
    {
        var material = new ShaderMaterial { Shader = GD.Load<Shader>("res://art/town/surface.gdshader") };
        material.SetShaderParameter("base_color", color);
        material.SetShaderParameter("wood", wood);
        var surface = Solid(Colors.White);
        surface.Material = material;
        pane.AddChild(surface);
    }

    private static VBoxContainer ScrollBody(ScrollContainer scroll, int spacing)
    {
        // The scroll container reserves the track width but leaves no space
        // between the track and the last pixel of a focused button.
        var gutter = new MarginContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        scroll.AddChild(gutter);
        var body = Column(spacing);
        gutter.AddChild(body);
        var bar = scroll.GetVScrollBar();
        void UpdateGutter() => gutter.AddThemeConstantOverride("margin_right", bar.Visible ? 14 : 0);
        bar.VisibilityChanged += UpdateGutter;
        UpdateGutter();
        return body;
    }

    private VBoxContainer Flow(Control pane, int padding = 25)
    {
        var margin = new MarginContainer();
        Insets(margin, padding, padding, padding, padding);
        if (pane == left || pane == right)
        {
            var shutter = pane == left ? leftTimber : rightTimber;
            InsetSideMenu(margin, shutter.GetChild<TextureRect>(0), pane == left);
        }
        Full(pane, margin);
        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true
        };
        margin.AddChild(scroll);
        return ScrollBody(scroll, 9);
    }

    private Label Text(string text, int size, Color color, bool title = false,
        HorizontalAlignment align = HorizontalAlignment.Left)
    {
        var label = new Label
        {
            Text = text,
            HorizontalAlignment = align,
            VerticalAlignment = VerticalAlignment.Center,
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        label.AddThemeColorOverride("font_color", color);
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeFontOverride("font", title ? fonts.Heading : fonts.Body);
        return label;
    }

    private void Heading(Control parent, string title, string? detail = null, bool paper = false, Control? icon = null)
    {
        var copy = parent;
        if (icon != null)
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 12);
            parent.AddChild(row);
            copy = Column(9);
            copy.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            copy.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            row.AddChild(copy);
            row.AddChild(icon);
        }
        copy.AddChild(Text(title, 32, paper ? Ink : Cream, true));
        if (detail != null) Note(copy, detail, paper);
        parent.AddChild(new HSeparator());
    }

    private void Note(Control parent, string value, bool paper = false) =>
        parent.AddChild(Text(value, 18, paper ? SoftInk : Muted));

    private void RowTitle(Control parent, string value, bool paper = false) =>
        parent.AddChild(Text(value, 20, paper ? Ink : Cream, true));

    private static void Gap(Control parent, int size = 8) =>
        parent.AddChild(new Control { CustomMinimumSize = new Vector2(0, size) });

    private Button ActionButton(string caption, bool selected = false, bool paper = false, bool emphasized = false)
    {
        var button = new Button
        {
            Text = caption,
            Alignment = HorizontalAlignment.Left,
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            CustomMinimumSize = new Vector2(0, 39)
        };
        Color foreground = paper ? Ink : Cream;
        Color fill = paper ? new("#e8d0a6") : new("#523728");
        Color edge = paper ? new("#b89362") : new("#795338");
        if (selected || emphasized)
        {
            fill = paper ? new("#c9a878") : new("#775133");
            edge = Brass.Lightened(0.17f);
        }
        button.AddThemeFontOverride("font", fonts.Body);
        button.AddThemeFontSizeOverride("font_size", 20);
        button.AddThemeColorOverride("font_color", foreground);
        button.AddThemeColorOverride("font_hover_color", foreground);
        button.AddThemeColorOverride("font_pressed_color", foreground);
        button.AddThemeColorOverride("font_focus_color", foreground);
        button.AddThemeColorOverride("font_disabled_color", foreground.Darkened(0.38f));
        button.AddThemeStyleboxOverride("normal", Frame(fill, edge, 1, 3));
        button.AddThemeStyleboxOverride("hover", Frame(fill.Lightened(0.11f), edge.Lightened(0.13f), 1, 3));
        button.AddThemeStyleboxOverride("pressed", Frame(fill.Darkened(0.12f), edge, 1, 3));
        button.AddThemeStyleboxOverride("disabled", Frame(fill.Darkened(0.10f), edge.Darkened(0.15f), 1, 3));
        button.AddThemeStyleboxOverride("focus", Frame(Colors.Transparent, Gold, 2, 3));
        return button;
    }

    private Button ButtonFor(Control parent, string caption, Action action, bool selected = false,
        bool paper = false, bool emphasized = false, bool disabled = false)
    {
        var button = ActionButton(caption, selected, paper, emphasized);
        button.Disabled = disabled;
        button.Pressed += () =>
        {
            if (!busy) action();
        };
        parent.AddChild(button);
        return button;
    }

    private Texture2D Picture(string name)
    {
        if (!textures.TryGetValue(name, out var texture))
        {
            texture = GD.Load<Texture2D>($"res://art/town/{name}.webp");
            textures[name] = texture;
        }
        return texture;
    }

    private TextureRect Illustration(string name, bool cover = false) => DisplayTexture(Picture(name), cover);

    private static TextureRect DisplayTexture(Texture2D texture, bool cover = false) =>
        new()
        {
            Texture = texture,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = cover ? TextureRect.StretchModeEnum.KeepAspectCovered : TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = MouseFilterEnum.Ignore
        };

    private Control ArtSlot(string key, string label, int pixels, Vector2 size)
    {
        string path = $"res://art/town/{key}.png";
        var holder = new Control { CustomMinimumSize = size, TooltipText = $"{label} · {pixels} × {pixels} px" };
        if (ResourceLoader.Exists(path)) Full(holder, DisplayTexture(GD.Load<Texture2D>(path)));
        else
        {
            Full(holder, Solid(new Color("#fff9ed")));
            var caption = Text(label, 12, SoftInk, align: HorizontalAlignment.Center);
            caption.MouseFilter = MouseFilterEnum.Ignore;
            Full(holder, caption);
        }
        return holder;
    }

    private Texture2D? SpriteTexture(string? art)
    {
        if (art == null) return null;
        string path = $"res://art/town/sprites/{art}.png";
        if (ResourceLoader.Exists(path)) return GD.Load<Texture2D>(path);
        return ResourceLoader.Exists($"res://art/town/{art}.webp") ? Picture(art) : null;
    }

    private Control PlaceSprite(Control parent, string? art, string name, float l, float t, float r, float b,
        bool alignRight = false)
    {
        var texture = SpriteTexture(art);
        var slot = new Control { MouseFilter = MouseFilterEnum.Ignore };
        AnchorBetween(parent, slot, l, t, r, b);
        var sprite = new Control { MouseFilter = MouseFilterEnum.Ignore };
        slot.AddChild(sprite);
        if (texture != null)
        {
            var image = DisplayTexture(texture);
            Full(sprite, image);
        }
        else
        {
            Full(sprite, Solid(new Color("#eee4d3")));
            var caption = Text($"{name}\n1200 × 1600 px", 20, SoftInk, true, HorizontalAlignment.Center);
            caption.MouseFilter = MouseFilterEnum.Ignore;
            Full(sprite, caption);
        }

        var artSize = texture?.GetSize() ?? new Vector2(1200, 1600);
        void AlignToBottom()
        {
            float scale = Mathf.Min(slot.Size.X / artSize.X, slot.Size.Y / artSize.Y);
            sprite.Size = artSize * scale;
            float space = slot.Size.X - sprite.Size.X;
            sprite.Position = new Vector2(alignRight ? space : space / 2, slot.Size.Y - sprite.Size.Y);
        }
        slot.Resized += AlignToBottom;
        AlignToBottom();
        return sprite;
    }

    private void Plaque(Control pane, string caption)
    {
        var panel = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore };
        panel.AddThemeStyleboxOverride("panel", Frame(new Color("#2e2119e8"), Brass.Darkened(0.17f), 1, 3));
        var label = Text(caption, 24, Cream, true, HorizontalAlignment.Center);
        label.MouseFilter = MouseFilterEnum.Ignore;
        panel.AddChild(label);
        AnchorBetween(pane, panel, 0.09f, 0.035f, 0.91f, 0.104f);
    }

    private void OpenTownMap()
    {
        if (townMapOverlay != null) return;
        townChrome.Hide();
        noticesButton.Hide();
        townMapOverlay = new Control { ZIndex = ReadoutLayer + 1, ClipContents = true };
        Full(this, townMapOverlay);
        // Keep the entire town accessible even on unusually wide or tall monitors.
        var scroll = new ScrollContainer();
        Full(townMapOverlay, scroll);
        var canvas = new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
        scroll.AddChild(canvas);
        var map = DisplayTexture(Landscape(Place.City, view.Time.Watch), cover: true);
        Full(canvas, map);
        MapPins(canvas, map);
        void SizeCanvas()
        {
            canvas.CustomMinimumSize = new Vector2(scroll.Size.Y * 0.62f, scroll.Size.X / 1.89f);
        }
        scroll.Resized += SizeCanvas;
        SizeCanvas();
        var close = ButtonFor(townMapOverlay, "Back to town · M", CloseTownMap);
        close.Position = new Vector2(18, 18);
        close.Size = new Vector2(185, 42);
        mapLetter = NoticeLetter();
        townMapOverlay.AddChild(mapLetter);
        mapLetter.Position = new Vector2(218, 11);
        mapLetter.Size = new Vector2(50, 56);
        RefreshNotices();
        close.GrabFocus();
    }

    private void CloseTownMap()
    {
        if (townMapOverlay == null) return;
        RemoveChild(townMapOverlay);
        townMapOverlay.QueueFree();
        townMapOverlay = null;
        mapLetter = null;
        noticesButton.Show();
        townChrome.Show();
    }

    private void MapPins(Control parent, TextureRect map)
    {
        var layer = new Control { MouseFilter = MouseFilterEnum.Ignore };
        Full(parent, layer);

        var markers = new List<(Vector2 Anchor, Button Pin)>();
        foreach (var site in view.CitySites)
        {
            if (!SiteArtwork.TryGetValue(site.Id, out var art)) continue;
            var pin = new Button { TooltipText = WithWatchCost(site.Name, site), FocusMode = FocusModeEnum.None, MouseDefaultCursorShape = CursorShape.PointingHand };
            Color fill = selectedSite == site ? new("#b07135") : new("#533a28");
            pin.AddThemeStyleboxOverride("normal", PinStyle(fill));
            pin.AddThemeStyleboxOverride("hover", PinStyle(new("#b07135")));
            pin.AddThemeStyleboxOverride("pressed", PinStyle(new("#744626")));
            pin.Pressed += () =>
            {
                CloseTownMap();
                ChooseSite(site);
            };
            layer.AddChild(pin);
            markers.Add((art.Anchor, pin));
        }

        void PlacePins()
        {
            var drawn = CoveredImageRect(map.Size, map.Texture.GetSize());
            foreach (var (anchor, pin) in markers)
            {
                pin.Size = new Vector2(19, 19);
                pin.GlobalPosition = map.GlobalPosition + drawn.Position + drawn.Size * anchor - pin.Size / 2;
            }
        }

        layer.Resized += PlacePins;
        PlacePins();
    }

    private static Rect2 CoveredImageRect(Vector2 available, Vector2 texture)
    {
        float scale = Mathf.Max(available.X / texture.X, available.Y / texture.Y);
        Vector2 drawn = texture * scale;
        return new Rect2((available - drawn) / 2, drawn);
    }

    private static StyleBoxFlat PinStyle(Color fill)
    {
        var style = Frame(fill, Cream, 2, 12);
        style.ContentMarginLeft = style.ContentMarginRight = 0;
        style.ContentMarginTop = style.ContentMarginBottom = 0;
        return style;
    }
}
