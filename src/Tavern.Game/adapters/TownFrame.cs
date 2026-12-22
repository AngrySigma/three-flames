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
    private const int ShutterInnerInset = 51;
    private const int ShutterOuterInset = 17;
    private const int ShutterLayer = 1;
    private const int CharacterPortraitLayer = 2;
    private const int PanelContentLayer = 3;
    private const int BeamLayer = 4;
    private const int ReadoutLayer = 5;

    private TextureRect leftTimber = null!;
    private TextureRect rightTimber = null!;
    private TextureRect bottomTimber = null!;
    private Label dateLabel = null!;
    private Label treasurySign = null!;
    private Label gulden = null!;
    private Label sechser = null!;
    private Label kreuzer = null!;

    private void BuildTownFrame()
    {
        leftTimber = Timber(townChrome, "left", ShutterLayer, 0f, 0f, 0.30f, 1f);
        leftTimber.OffsetTop = ShutterTop;
        leftTimber.OffsetRight = UprightOverlap;
        rightTimber = Timber(townChrome, "right", ShutterLayer, 0.70f, 0f, 1f, 1f);
        rightTimber.OffsetTop = ShutterTop;
        rightTimber.OffsetLeft = -UprightOverlap;

        // Both horizontal beams sit above either the town panes or the dialogue scene.
        var top = Timber(this, "top", BeamLayer, 0f, 0f, 1f, 0f);
        top.OffsetBottom = TopBeamHeight;
        top.TextureFilter = TextureFilterEnum.LinearWithMipmaps;
        bottomTimber = Timber(this, "bottom", BeamLayer, 0f, 1f, 1f, 1f);
        bottomTimber.OffsetTop = -BottomBeamHeight;

        dateLabel = FrameText("", 18, true, fonts.Readout);
        dateLabel.ZIndex = ReadoutLayer;
        AnchorBetween(this, dateLabel, 0.126f, 0f, 0.264f, 0f);
        dateLabel.OffsetTop = 17;
        dateLabel.OffsetBottom = 70;

        var money = new HBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = MouseFilterEnum.Ignore,
            ZIndex = ReadoutLayer
        };
        money.AddThemeConstantOverride("separation", 16);
        AnchorBetween(this, money, 0.724f, 0f, 0.884f, 0f);
        money.OffsetTop = 13;
        money.OffsetBottom = 56;
        treasurySign = FrameText("−", 19, true, fonts.Readout);
        treasurySign.Hide();
        money.AddChild(treasurySign);
        gulden = Denomination(money, "Gulden");
        sechser = Denomination(money, "Sechser");
        kreuzer = Denomination(money, "Kreuzer");

        notice = FrameText("", 16, true);
        notice.ZIndex = ReadoutLayer;
        notice.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        AnchorBetween(townChrome, notice, 0.12f, 1f, 0.88f, 1f);
        notice.OffsetTop = -BottomBeamHeight;
        notice.Hide();
    }

    private void RefreshTownFrame(bool departureReview)
    {
        leftTimber.Visible = !departureReview;
        rightTimber.Visible = !RegionalMapVisible;
        bottomTimber.Visible = !departureReview;
        townMargin.AddThemeConstantOverride("margin_bottom", departureReview ? 0 : BottomBeamHeight - BeamOverlap);
        dateLabel.Text = Date(view.Time.Tick).Replace(" · ", "\n");

        long total = view.TreasuryKreuzer;
        long wholeSechser = total / PlaytestEconomy.KreuzerPerSechser;
        gulden.Text = $"{Math.Abs(wholeSechser / PlaytestEconomy.SechserPerGulden):N0}";
        sechser.Text = $"{Math.Abs(wholeSechser % PlaytestEconomy.SechserPerGulden):N0}";
        kreuzer.Text = $"{Math.Abs(total % PlaytestEconomy.KreuzerPerSechser):N0}";
        treasurySign.Visible = total < 0;

        notice.Text = status ?? "";
        notice.Visible = status != null;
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
