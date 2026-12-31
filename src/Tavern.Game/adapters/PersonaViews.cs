using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Tavern.Application;

namespace Tavern.Game;

public partial class TownScreen
{
    private readonly Queue<PersonaSceneView> pendingScenes = new();
    private PersonaPreview? replyPreview;
    private int historyIndex;

    private void DrawConversationActions(Control actions, Control summary, PersonaView resident)
    {
        var talk = ButtonFor(actions, "Talk · free", async () =>
            await StartConversation(resident.Talk), paper: true, disabled: !resident.CanTalk);
        talk.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        bool atCap = resident.Level == 5;
        var watch = ButtonFor(actions, atCap ? "At maximum" : "Spend 1 watch", async () =>
            await StartConversation(resident.Watch), paper: true,
            emphasized: resident.CanSpendWatch, disabled: !resident.CanSpendWatch);
        watch.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        watch.TooltipText = resident.CanSpendWatch
            ? $"Spend a watch together with {resident.Name} · Relationship level {resident.Level + 1}"
            : atCap ? resident.Benefit : "Unavailable this watch";
        string next = resident.CanSpendWatch ? $" · Next {resident.Level + 1}" : "";
        RowTitle(summary, $"Relationship · {resident.Level}/5{next}", true);
        Note(summary, (atCap ? "Active · " : "At level 5 · ") + resident.Benefit, true);
    }

    private static string SceneKind(PersonaSceneView scene) => scene.Type switch
    {
        "pair" => scene.Trigger == "friendship" ? "Friendship" : "Rivalry",
        "plot" => "A watch together",
        "minor" => "Small talk",
        _ => "Conversation"
    };

    private static string? SpeakerArt(string id) =>
        id == "keeper" ? "tavern_keeper" : Cast.GetValueOrDefault(id)?.Portrait;

    private async Task StartConversation(PersonaPreview? preview)
    {
        if (preview == null) return;
        if (preview.Choices.IsEmpty) await Submit(preview.Command());
        else Change(() => replyPreview = preview);
    }

    private void CancelReply() => Change(() => replyPreview = null);

    private void FinishReply()
    {
        // Only the answered exchange repeats an opening already seen on this stage.
        if (pendingScenes.TryPeek(out var scene) && scene.Id == replyPreview!.Id)
        {
            dialogueLine = replyPreview.Lines.Length;
            RefreshTownFrame(false);
            noticesButton.Hide();
        }
        else CloseDialogueStage();
        replyPreview = null;
    }

    private static IEnumerable<PersonaLineView> Speakers(IEnumerable<PersonaLineView> lines) =>
        lines.Where(line => !line.IsNarration).DistinctBy(line => line.Speaker);

    private Label ExchangeText(PersonaLineView line, bool paper)
    {
        var label = Text(line.Text, paper ? 21 : 24, paper ? Ink : Cream, !paper && !line.IsNarration);
        if (line.IsNarration) label.AddThemeFontOverride("font", fonts.Italic);
        return label;
    }

    private VBoxContainer DrawExchangeLine(IReadOnlyList<PersonaLineView> exchange, string title, int tick)
    {
        if (dialogueOverlay == null)
        {
            var speakers = Speakers(exchange).OrderByDescending(line => line.Speaker == "keeper").ToArray();
            panorama.Texture = Landscape(Place.Tavern, view.Time.Watch);
            RefreshTownFrame(false);
            noticesButton.Hide();
            OpenDialogueStage(SpeakerArt(speakers[0].Speaker), speakers[0].Name,
                SpeakerArt(speakers[1].Speaker), speakers[1].Name);
            dialogueLine = 0;
        }

        var lines = dialogueText!;
        Clear(lines);
        var line = exchange[dialogueLine];
        if (!line.IsNarration)
            lines.AddChild(Text($"{line.Name}    ·    {title}    ·    {Date(tick)}", 23, Gold, true));
        var speech = ExchangeText(line, paper: false);
        speech.SizeFlagsVertical = SizeFlags.ExpandFill;
        lines.AddChild(speech);
        return lines;
    }

    private void DrawReplyPreview(PersonaPreview preview)
    {
        bool watch = preview.Command() is SpendWatchTogether;
        var lines = DrawExchangeLine(preview.Lines, watch ? "A watch together" : "Conversation", view.Time.Tick);
        var row = new HBoxContainer();
        lines.AddChild(row);
        bool ready = dialogueLine == preview.Lines.Length - 1;
        if (ready)
        {
            var prompt = Text(watch ? "Reply as Elsbeth · 1 watch" : "Reply as Elsbeth · free", 21, Gold, true);
            prompt.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            row.AddChild(prompt);
        }
        else
        {
            var next = ButtonFor(row, "Continue", () => Change(() => dialogueLine++), emphasized: true);
            next.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            next.GrabFocus();
        }
        ButtonFor(row, "Cancel", CancelReply).CustomMinimumSize = new Vector2(115, 39);
        if (!ready) return;
        foreach (string reply in preview.Choices)
        {
            var answer = ButtonFor(lines, reply, async () =>
            {
                if (replyPreview == preview) await Submit(preview.Command(reply));
            });
            answer.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            answer.TextOverrunBehavior = TextServer.OverrunBehavior.NoTrimming;
        }
        lines.GetChildren().OfType<Button>().First().GrabFocus();
    }

    private void DrawPersonaScene(PersonaSceneView scene)
    {
        var lines = DrawExchangeLine(scene.Lines, SceneKind(scene), scene.Tick);
        bool last = dialogueLine == scene.Lines.Length - 1;
        if (last && scene.Effect.Length > 0) lines.AddChild(Text(scene.Effect, 20, Gold));
        string caption = !last ? "Continue" : pendingScenes.Count > 1 ? "Next conversation" : "End conversation";
        ButtonFor(lines, caption, () => Change(() =>
        {
            if (!last) dialogueLine++;
            else
            {
                pendingScenes.Dequeue();
                CloseDialogueStage();
            }
        }), emphasized: true).GrabFocus();
    }

    private void DrawConversationHistory()
    {
        var list = Flow(right);
        Heading(list, "Conversations", "Most recent first · Reading costs no time.");
        ButtonFor(list, "‹  Back to journal", () => ChooseRoom(Room.Journal));
        for (int i = view.SceneHistory.Length - 1; i >= 0; i--)
        {
            int index = i;
            var scene = view.SceneHistory[i];
            var names = Speakers(scene.Lines).Select(line => line.Name);
            string title = string.Join(" & ", names);
            var button = ButtonFor(list, $"{title}\n{Date(scene.Tick)} · {SceneKind(scene)}",
                () => Change(() => historyIndex = index), i == historyIndex);
            button.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            button.TooltipText = scene.Lines[0].Text;
        }

        var selected = view.SceneHistory[historyIndex];
        var sheet = Sheet(SceneKind(selected), Date(selected.Tick), close: false);
        foreach (var line in selected.Lines)
        {
            if (!line.IsNarration) RowTitle(sheet, line.Name, true);
            sheet.AddChild(ExchangeText(line, paper: true));
        }
        if (selected.Effect.Length > 0)
        {
            sheet.AddChild(new HSeparator());
            RowTitle(sheet, selected.Effect, true);
        }
    }
}
