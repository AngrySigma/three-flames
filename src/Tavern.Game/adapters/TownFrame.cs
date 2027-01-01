using System;
using Godot;
using Tavern.Core.Town;

namespace Tavern.Game;

public partial class TownScreen
{
    private const int TopBeamHeight = 91;
    private const int BottomBeamHeight = 34;
    private const int BeamOverlap = 8;
    private const int ShutterTop = 73;
    private const int UprightOverlap = 12;
    // At native size the upright, its shadow and reading gap occupy the
    // innermost 63 pixels of each 492 × 827 shutter. See art/town/chrome.
    private const int ProtectedUprightWidth = 63;
    private const int ShutterOuterInset = 17;
    private const int ShutterLayer = 1;
    private const int CharacterPortraitLayer = 2;
    private const int PanelContentLayer = 3;
    private const int BeamLayer = 4;
    private const int ReadoutLayer = 5;

    private Control leftTimber = null!;
    private Control rightTimber = null!;
    private TextureRect topTimber = null!;
    private TextureRect bottomTimber = null!;
    private Label dateLabel = null!;
    private HBoxContainer money = null!;
    private Label treasurySign = null!;
    private Label gulden = null!;
    private Label sechser = null!;
    private Label kreuzer = null!;

    private void BuildTownFrame()
    {
        leftTimber = SideTimber("left", leftSide: true);
        rightTimber = SideTimber("right", leftSide: false);

        // Both horizontal beams sit above either the town panes or the dialogue scene.
        topTimber = Timber(this, "top", BeamLayer, 0f, 0f, 1f, 0f);
        topTimber.TextureFilter = TextureFilterEnum.LinearWithMipmaps;
        bottomTimber = Timber(this, "bottom", BeamLayer, 0f, 1f, 1f, 1f);

        dateLabel = FrameText("", 18, true, fonts.Readout);
        dateLabel.ZIndex = ReadoutLayer;
        AnchorBetween(this, dateLabel, 0.126f, 0f, 0.264f, 0f);
        money = new HBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = MouseFilterEnum.Ignore,
            ZIndex = ReadoutLayer
        };
        money.AddThemeConstantOverride("separation", 16);
        AnchorBetween(this, money, 0.724f, 0f, 0.884f, 0f);
        treasurySign = FrameText("−", 19, true, fonts.Readout);
        treasurySign.Hide();
        money.AddChild(treasurySign);
        gulden = Denomination(money, "Gulden");
        sechser = Denomination(money, "Sechser");
        kreuzer = Denomination(money, "Kreuzer");

        noticesButton = NoticeLetter();
        noticesButton.ZIndex = ReadoutLayer;
        // Keep the original generous click area. The letter itself fits the
        // bare wood at x 267..367 on the 3200-pixel beam, just past the rope.
        AnchorBetween(this, noticesButton, 0.008f, 0f, 367f / 3200f, 0f);

        if (desktop != null)
        {
            menuButton = ActionButton("Menu");
            menuButton.TooltipText = "Menu · Esc";
            menuButton.Alignment = HorizontalAlignment.Center;
            menuButton.ZIndex = ReadoutLayer;
            menuButton.Pressed += () => { if (!busy && decisionOverlay == null) ShowMenu(); };
            AnchorBetween(this, menuButton, 0.889f, 0f, 0.958f, 0f);
        }

        notice = FrameText("", 16, true);
        notice.ZIndex = ReadoutLayer;
        notice.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        notice.ClipText = true;
        AnchorBetween(townChrome, notice, 0.12f, 1f, 0.88f, 1f);
        notice.Hide();
        ResizeTownFrame();
    }

    private void RefreshTownFrame(bool departureReview)
    {
        leftTimber.Visible = !departureReview;
        rightTimber.Visible = !RegionalMapVisible;
        bottomTimber.Visible = !departureReview;
        ResizeTownFrame();
        dateLabel.Text = Date(view.Time.Tick).Replace(" · ", "\n");

        long total = view.TreasuryKreuzer;
        long wholeSechser = total / PlaytestEconomy.KreuzerPerSechser;
        gulden.Text = $"{Math.Abs(wholeSechser / PlaytestEconomy.SechserPerGulden):N0}";
        sechser.Text = $"{Math.Abs(wholeSechser % PlaytestEconomy.SechserPerGulden):N0}";
        kreuzer.Text = $"{Math.Abs(total % PlaytestEconomy.KreuzerPerSechser):N0}";
        treasurySign.Visible = total < 0;

        RefreshNotices();
    }

    private float FrameScale => Mathf.Max(Size.X, 1) / 1600f;

    private void ResizeTownFrame()
    {
        float scale = FrameScale;
        // Preserve the chandelier below the lintel even when the lower beam is hidden.
        panorama.OffsetTop = place == Place.Tavern ? (TopBeamHeight - BeamOverlap) * scale : 0;
        topTimber.OffsetBottom = TopBeamHeight * scale;
        bottomTimber.OffsetTop = -BottomBeamHeight * scale;
        townMargin.AddThemeConstantOverride("margin_top", Mathf.RoundToInt((TopBeamHeight - BeamOverlap) * scale));
        townMargin.AddThemeConstantOverride("margin_bottom", bottomTimber.Visible ?
            Mathf.RoundToInt((BottomBeamHeight - BeamOverlap) * scale) : 0);

        float shares = center.SizeFlagsStretchRatio + (left.Visible ? left.SizeFlagsStretchRatio : 0) +
            (right.Visible ? right.SizeFlagsStretchRatio : 0);
        leftTimber.AnchorRight = left.SizeFlagsStretchRatio / shares;
        rightTimber.AnchorLeft = 1f - right.SizeFlagsStretchRatio / shares;
        leftTimber.OffsetRight = UprightOverlap * scale;
        rightTimber.OffsetLeft = -UprightOverlap * scale;
        leftTimber.OffsetTop = rightTimber.OffsetTop = ShutterTop * scale;

        dateLabel.OffsetTop = 17 * scale;
        dateLabel.OffsetBottom = 70 * scale;
        money.OffsetTop = 13 * scale;
        money.OffsetBottom = 56 * scale;
        noticesButton.OffsetTop = 12.5f * scale;
        noticesButton.OffsetBottom = 68.5f * scale;
        if (menuButton != null)
        {
            menuButton.OffsetTop = 20 * scale;
            menuButton.OffsetBottom = 62 * scale;
        }
        notice.OffsetTop = -BottomBeamHeight * scale;
        if (dialogueCard?.IsInsideTree() == true) dialogueCard.OffsetBottom = -BottomBeamHeight * scale - 7;
    }

    private Control SideTimber(string art, bool leftSide)
    {
        var slot = new Control { ClipContents = true, MouseFilter = MouseFilterEnum.Ignore, ZIndex = ShutterLayer };
        AnchorBetween(townChrome, slot, leftSide ? 0f : 0.70f, 0f, leftSide ? 0.30f : 1f, 1f);
        var image = Illustration($"chrome/joinery/{art}");
        slot.AddChild(image);

        void FitTimber()
        {
            Vector2 original = image.Texture.GetSize();
            float scale = Mathf.Max(slot.Size.X / original.X, slot.Size.Y / original.Y);
            image.Size = original * scale;
            image.Position = new Vector2(leftSide ? slot.Size.X - image.Size.X : 0, (slot.Size.Y - image.Size.Y) / 2);
            // A live resize can change the cover scale without rebuilding a menu.
            foreach (var child in (leftSide ? left : right).GetChildren())
                if (child is MarginContainer margin) InsetSideMenu(margin, image, leftSide);
        }

        slot.Resized += FitTimber;
        FitTimber();
        return slot;
    }

    private void InsetSideMenu(MarginContainer margin, TextureRect image, bool leftSide)
    {
        // The inner edge stays pinned while the outside is cropped. Only the
        // portion of the protected strip inside the pane needs a margin.
        float strip = ProtectedUprightWidth * image.Size.X / image.Texture.GetWidth();
        // Anchors can produce 492.00006 at native size. Ignore subpixel noise before rounding inward.
        int inner = Mathf.Max(0, Mathf.CeilToInt(strip - UprightOverlap * FrameScale - 0.001f));
        margin.AddThemeConstantOverride("margin_left", leftSide ? ShutterOuterInset : inner);
        margin.AddThemeConstantOverride("margin_right", leftSide ? inner : ShutterOuterInset);
    }

    private TextureRect Timber(Control parent, string art, int layer, float l, float t, float r, float b)
    {
        var texture = Illustration($"chrome/joinery/{art}");
        texture.StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered;
        texture.ZIndex = layer;
        AnchorBetween(parent, texture, l, t, r, b);
        return texture;
    }

    private Label Denomination(HBoxContainer money, string name)
    {
        var column = new VBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.Center,
            CustomMinimumSize = new Vector2(64, 0),
            MouseFilter = MouseFilterEnum.Ignore
        };
        column.AddThemeConstantOverride("separation", -2);
        money.AddChild(column);
        column.AddChild(FrameText(name, 15, font: fonts.Readout));
        var value = FrameText("", 20, true, fonts.Readout);
        column.AddChild(value);
        return value;
    }

    private Label FrameText(string content, int size, bool title = false, Font? font = null)
    {
        var label = Text(content, size, Cream, title, HorizontalAlignment.Center);
        if (font != null) label.AddThemeFontOverride("font", font);
        label.MouseFilter = MouseFilterEnum.Ignore;
        label.AutowrapMode = TextServer.AutowrapMode.Off;
        label.AddThemeColorOverride("font_outline_color", Ink.Darkened(0.55f));
        label.AddThemeConstantOverride("outline_size", 3);
        return label;
    }
}
