using System.Collections.Generic;
using System.Linq;
using Godot;
using Tavern.Application;

namespace Tavern.Game;

public partial class TownScreen
{
    private readonly Queue<PersonaSceneView> pendingScenes = new();
    private int historyIndex;

    private void DrawConversationActions(Control actions, Control summary, PersonaView resident)
    {
        int tick = view.Time.Tick;
        var talk = ButtonFor(actions, "Talk · free", async () =>
            await Submit(new TalkTo(tick, resident.MemberId)), paper: true, disabled: !resident.CanTalk);
        talk.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        bool atCap = resident.Level == 5;
        var watch = ButtonFor(actions, atCap ? "At maximum" : "Spend 1 watch", async () =>
            await Submit(new SpendWatchTogether(tick, resident.MemberId)), paper: true,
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

    private void DrawPersonaScene(PersonaSceneView scene)
    {
        if (dialogueOverlay == null)
        {
            var speakers = scene.Lines.DistinctBy(line => line.Speaker)
                .OrderByDescending(line => line.Speaker == "keeper").ToArray();
            panorama.Texture = Landscape(Place.Tavern, view.Time.Watch);
            RefreshTownFrame(false);
            noticesButton.Hide();
            OpenDialogueStage(SpeakerArt(speakers[0].Speaker), speakers[0].Name,
                SpeakerArt(speakers[1].Speaker), speakers[1].Name);
            dialogueLine = 0;
        }

        var lines = dialogueText!;
        Clear(lines);
        var line = scene.Lines[dialogueLine];
        lines.AddChild(Text($"{line.Name}    ·    {SceneKind(scene)}    ·    {Date(scene.Tick)}", 23, Gold, true));
        var speech = Text(line.Text, 24, Cream, true);
        speech.SizeFlagsVertical = SizeFlags.ExpandFill;
        lines.AddChild(speech);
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
            var names = scene.Lines.DistinctBy(line => line.Speaker).Select(line => line.Name);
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
            RowTitle(sheet, line.Name, true);
            sheet.AddChild(Text(line.Text, 21, Ink));
        }
        if (selected.Effect.Length > 0)
        {
            sheet.AddChild(new HSeparator());
            RowTitle(sheet, selected.Effect, true);
        }
    }
}
