using System.Linq;
using Godot;
using Tavern.Application;
using Tavern.Core.Town;

namespace Tavern.Game;

public partial class TownScreen
{
    private VBoxContainer? dialogueText;
    private PanelContainer? dialogueCard;

    private void DrawDialogue(Dialogue conversation)
    {
        OpenDialogueStage("tavern_keeper", "Elsbeth", conversation.Portrait ?? "smith", conversation.Name);
        DrawDialogueLine(conversation);
    }

    private void CloseDialogueStage()
    {
        if (dialogueOverlay != null)
        {
            RemoveChild(dialogueOverlay);
            dialogueOverlay.QueueFree();
            dialogueOverlay = null;
            dialogueCard = null;
            townChrome.Show();
        }
    }

    private void OpenDialogueStage(string? leftArt, string leftName, string? rightArt = null, string? rightName = null)
    {
        townChrome.Hide();
        dialogueOverlay = new Control { MouseFilter = MouseFilterEnum.Stop, ClipContents = true };
        Full(this, dialogueOverlay);
        MoveChild(noticesButton, -1);
        const float portraitTop = 0.19f;
        PlaceSprite(dialogueOverlay, leftArt, leftName, 0.02f, portraitTop, 0.40f, 1f);
        if (rightName != null) PlaceSprite(dialogueOverlay, rightArt, rightName, 0.60f, portraitTop, 0.98f, 1f);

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
    }

    private void DrawDialogueLine(Dialogue conversation)
    {
        var lines = dialogueText!;
        Clear(lines);
        var line = conversation.Lines[dialogueLine];
        string speaker = view.Visitor == null ? line.Speaker : $"{line.Speaker}    ·    {Date(view.Time.Tick)}";
        lines.AddChild(Text(speaker, 24, Gold, true));
        var speech = Text(line.Text, 24, Cream, true);
        speech.SizeFlagsVertical = SizeFlags.ExpandFill;
        lines.AddChild(speech);
        if (view.Visitor is { } visitor && dialogueLine == conversation.Lines.Length - 1)
        {
            lines.AddChild(Text(Introduction.Terms, 18, Gold));
            foreach (bool accept in new[] { true, false })
            {
                var answer = new AnswerIntroduction(view.Time.Tick, visitor.Id, accept);
                string label = accept ? $"Accept   ·   {visitor.Welcome}" : $"Decline   ·   {visitor.Decline}";
                ButtonFor(lines, label, async () => await Submit(answer, () => dialogue = null));
            }
            lines.GetChildren().OfType<Button>().First().GrabFocus();
        }
        else if (line.Replies is { } replies)
        {
            foreach (var reply in replies)
            {
                var button = ButtonFor(lines, reply.Text, () => Change(() =>
                {
                    reply.Choose?.Invoke();
                    dialogueLine = reply.NextLine;
                    if (dialogueLine >= conversation.Lines.Length) dialogue = null;
                }));
                if (view.Visitor is { } guest) button.Name = "VisitorQuestion-" + guest.Id;
            }
            lines.GetChildren().OfType<Button>().First().GrabFocus();
        }
        else ButtonFor(lines, dialogueLine + 1 == conversation.Lines.Length ? "End conversation" : "Continue",
            NextDialogueLine, emphasized: true).GrabFocus();
    }
}
