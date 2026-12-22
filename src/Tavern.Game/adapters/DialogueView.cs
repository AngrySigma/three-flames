using System.Linq;
using Godot;

namespace Tavern.Game;

public partial class TownScreen
{
    private VBoxContainer? dialogueText;
    private PanelContainer? dialogueCard;

    private void DrawDialogue(Dialogue conversation)
    {
        townChrome.Hide();
        dialogueOverlay = new Control { MouseFilter = MouseFilterEnum.Stop, ClipContents = true };
        Full(this, dialogueOverlay);
        string background = view.ActiveTownVisit?.Id ?? (place == Place.Memorial ? "graveyard" : "tavern");
        Full(dialogueOverlay, SceneBackdrop(background, wide: true));
        Full(dialogueOverlay, Solid(new Color("#21160e25")));
        const float portraitTop = 0.19f;
        PlaceSprite(dialogueOverlay, "tavern_keeper", "Elsbeth", 0.02f, portraitTop, 0.40f, 1f);
        PlaceSprite(dialogueOverlay, conversation.Portrait ?? "smith", conversation.Name, 0.60f, portraitTop, 0.98f, 1f);

        var card = new PanelContainer();
        dialogueCard = card;
        card.AddThemeStyleboxOverride("panel", Frame(new Color("#211811eb"), Brass, 1, 4));
        AnchorBetween(dialogueOverlay, card, 0.243f, 0.70f, 0.757f, 1f);
        card.OffsetBottom = -BottomBeamHeight * FrameScale - 7;
        var margin = new MarginContainer();
        Insets(margin, 17, 7, 17, 7);
        card.AddChild(margin);
        card.GrowVertical = GrowDirection.Begin;
        dialogueText = Column(7);
        margin.AddChild(dialogueText);

        DrawDialogueLine(conversation);
    }

    private void DrawDialogueLine(Dialogue conversation)
    {
        var lines = dialogueText!;
        Clear(lines);
        var line = conversation.Lines[dialogueLine];
        lines.AddChild(Text(line.Speaker, 24, Gold, true));
        var speech = Text(line.Text, 24, Cream, true);
        speech.SizeFlagsVertical = SizeFlags.ExpandFill;
        lines.AddChild(speech);
        if (line.Replies is { } replies)
        {
            foreach (var reply in replies)
                ButtonFor(lines, reply.Text, () => Change(() =>
                {
                    reply.Choose?.Invoke();
                    dialogueLine = reply.NextLine;
                    if (dialogueLine >= conversation.Lines.Length) dialogue = null;
                }));
            lines.GetChildren().OfType<Button>().First().GrabFocus();
        }
        else ButtonFor(lines, dialogueLine + 1 == conversation.Lines.Length ? "End conversation" : "Continue",
            NextDialogueLine, emphasized: true).GrabFocus();
    }
}
