using System;
using System.IO;
using System.Linq;
using Godot;
using Tavern.Application;

namespace Tavern.Game;

internal sealed class TownFonts
{
    private readonly Font?[] journalHeadings;
    private readonly Font[] recoveredHands;
    private readonly Font[] memorialHands;

    public Font Body { get; }
    public Font Heading { get; }
    public Font Italic { get; }
    public Font Readout { get; }

    public TownFonts()
    {
        var fallback = GD.Load<Font>("res://fonts/texgyrepagella-regular.otf");
        string? reviewDirectory = OS.HasFeature("template") ? null :
            System.Environment.GetEnvironmentVariable("THREE_FLAMES_REVIEW_FONTS")
            ?? Path.GetFullPath(Path.Combine(ProjectSettings.GlobalizePath("res://"), "..", "..", ".review-fonts"));
        FontFile? Local(string filename)
        {
            if (reviewDirectory == null) return null;
            string path = Path.Combine(reviewDirectory, filename);
            if (!System.IO.File.Exists(path)) return null;
            var face = new FontFile();
            if (face.LoadDynamicFont(path) != Error.Ok) return null;
            face.Fallbacks = [fallback];
            return face;
        }

        Body = Local("jsl-ancient.normal.ttf") ?? GD.Load<FontFile>("res://fonts/im-fell-english.ttf");
        Body.Fallbacks = [fallback];
        Heading = new FontVariation { BaseFont = Body, VariationEmbolden = 0.35f };
        Italic = new FontVariation
        {
            BaseFont = Body,
            VariationTransform = new Transform2D(new(1, 0), new(0.23f, 1), Vector2.Zero)
        };
        Readout = Local("eraser-regular.ttf") ?? GD.Load<FontFile>("res://fonts/cabin-sketch-bold.ttf");

        var isabella = GD.Load<Font>("res://fonts/isabella.ttf");
        Font?[] headings =
        [
            isabella, Local("canterbury.regular.ttf"), Local("medici-text.regular.ttf"),
            Local("alte-schwabacher.regular.ttf"), Local("schwabacher.regular.ttf")
        ];
        journalHeadings = [.. headings.OfType<Font>(), null]; // The null slot uses Vinque's fixed lettering.

        var landRun = GD.Load<Font>("res://fonts/land-run-caption.ttf");
        recoveredHands = new Font?[]
        {
            GD.Load<Font>("res://fonts/help-me.ttf"), Readout, GD.Load<Font>("res://fonts/scapholene.ttf"),
            Local("gincu.ttf"), GD.Load<Font>("res://fonts/grafipaint.ttf")
        }.OfType<Font>().ToArray();
        memorialHands = [.. new Font?[] { landRun, Local("Lingming.ttf") }.OfType<Font>(), .. recoveredHands];
        foreach (var face in memorialHands) face.Fallbacks = [Body];
    }

    public (Font? Heading, Font? Handwriting) ForJournal(ReportReference reference, bool recovered, bool recoveredFromDead)
    {
        // The published account keeps its typography when the view is rebuilt or the save is reopened.
        var random = new Random(unchecked((reference.DepartureTick * 397) ^ reference.ReportIndex));
        var hands = recoveredFromDead ? memorialHands : recoveredHands;
        return (journalHeadings[random.Next(journalHeadings.Length)],
            recovered ? hands[random.Next(hands.Length)] : null);
    }
}
