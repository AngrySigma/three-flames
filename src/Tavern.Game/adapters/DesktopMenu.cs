using System;
using System.IO;
using System.Threading.Tasks;
using Godot;
using Tavern.Application;

namespace Tavern.Game;

public partial class TownScreen
{
    private DesktopSaves? desktop;
    private bool closing;
    private Button? menuButton;
    private Button? settingsButton;
    private VBoxContainer? menuBody;
    private Action? menuBack;

    private static string SavedAt(DesktopSave save) =>
        $"{(save.Time is { } time ? Date(time.Tick) : "Unreadable")}   ·   {save.SavedLocal:dd MMM yyyy, HH:mm:ss}";

    private void MenuPage(string title, Action? back)
    {
        menuBody ??= OpenDecisionCard(556);
        Clear(menuBody);
        menuBack = back;
        menuBody.AddChild(Text(title, 40, Ink, true, HorizontalAlignment.Center));
        menuBody.AddChild(new HSeparator());
    }

    private Button MenuChoice(string caption, Action action, bool disabled = false, bool primary = false)
    {
        var button = ButtonFor(menuBody!, caption, action, emphasized: primary, disabled: disabled);
        button.Alignment = HorizontalAlignment.Center;
        button.CustomMinimumSize = new Vector2(0, 46);
        return button;
    }

    private void ResumeTown()
    {
        menuBody = null;
        menuBack = null;
        CloseDecision();
    }

    private void ShowMenu() => ShowMenu(null);

    private void ShowMenu(string? message)
    {
        bool title = view == null;
        MenuPage(title ? "The Three Flames" : "Game Menu", title ? null : ResumeTown);
        DesktopSave? current = null;
        string? error = null;
        try
        {
            desktop ??= new DesktopSaves(ProjectSettings.GlobalizePath("user://"));
            current = desktop.Current();
            error = current?.Error;
        }
        catch (Exception ex) when (SaveError(ex))
        {
            error = $"Cannot open the save folder. Close any other game window and check file access. {ex.Message}";
        }
        bool playable = current?.Time != null;
        if (playable) Note(menuBody!, $"Autosave   ·   {SavedAt(current!)}", true);
        if (error != null) Note(menuBody!, error, true);
        if (message != null) Note(menuBody!, message, true);

        Button first;
        if (title)
            first = MenuChoice("Continue", () => SwitchTown(() => desktop!.Continue()), !playable, true);
        else
        {
            first = MenuChoice("Resume", ResumeTown, primary: true);
            MenuChoice("Save Game", SaveTown);
            Note(menuBody!, "Saves the last committed state. Unconfirmed choices stay in this window.", true);
        }
        var start = MenuChoice("New Game", () => ChooseTown(current, null), error != null, title && !playable);
        MenuChoice("Load Game", () => BrowseSaves(current), error != null);
        var fallback = error != null ? MenuChoice("Retry", ShowMenu) : start;
        settingsButton = MenuChoice("Settings", ShowSettings);
        MenuChoice("Quit", QuitDesktop);
        (first.Disabled ? fallback : first).GrabFocus();
    }

    private async void QuitDesktop()
    {
        if (closing) return;
        closing = true;
        while (busy) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        busy = true;
        var tree = GetTree();
        bool playing = music.Count > 0;
        QueueFree();
        // Let the scene detach before shutting down the mixer. Fixed-frame
        // launches can run much faster than the audio thread.
        if (playing) await Task.Delay(200);
        tree.Quit();
    }

    private static bool SaveError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException;

    private async void SaveTown()
    {
        busy = true;
        string message;
        try
        {
            var copy = await desktop!.SaveSnapshotAsync(session);
            message = $"Saved a separate copy   ·   {SavedAt(copy)}";
        }
        catch (Exception ex) when (SaveError(ex))
        {
            message = $"Could not save a copy. {ex.Message}";
        }
        finally { busy = false; }
        if (IsInsideTree()) ShowMenu(message);
    }

    private void BrowseSaves(DesktopSave? current)
    {
        MenuPage("Load Game", ShowMenu);
        if (current != null) Note(menuBody!, $"Autosave   ·   {SavedAt(current)}", true);
        RowTitle(menuBody!, "Saved copies · newest first", true);
        var list = DecisionBody(menuBody!, 416, out _);
        try
        {
            var copies = desktop!.ListSnapshots();
            if (copies.Count == 0) Note(list, "No saved copies yet.", true);
            foreach (var copy in copies)
            {
                ButtonFor(list, SavedAt(copy), () => ChooseTown(current, copy), disabled: copy.Error != null);
                if (copy.Error != null) Note(list, copy.Error, true);
            }
        }
        catch (Exception ex) when (SaveError(ex))
        {
            Note(list, $"Cannot read saved games. {ex.Message}", true);
        }
        MenuChoice("Back", ShowMenu).GrabFocus();
    }

    private void ChooseTown(DesktopSave? current, DesktopSave? copy)
    {
        void Switch() => SwitchTown(() => copy == null
            ? desktop!.NewGame(current != null)
            : desktop!.LoadSnapshot(copy.Id, current != null));
        if (current == null)
        {
            Switch();
            return;
        }

        void Cancel()
        {
            if (copy == null) ShowMenu();
            else BrowseSaves(current);
        }
        MenuPage(copy == null ? "Start a new game?" : "Load this game?", Cancel);
        Note(menuBody!, $"Current town   ·   {SavedAt(current)}", true);
        if (copy != null) Note(menuBody!, $"Selected copy   ·   {SavedAt(copy)}", true);
        Note(menuBody!, "This replaces the active town. Its last autosave will be kept as a separate copy in Load Game. Unconfirmed choices will be lost.", true);
        MenuChoice(copy == null ? "Start New Game" : "Load Selected Game", Switch, primary: true);
        MenuChoice("Cancel", Cancel).GrabFocus();
    }

    private void SwitchTown(Func<GameSession> open)
    {
        GameSession active;
        try { active = open(); }
        catch (Exception ex) when (SaveError(ex))
        {
            ShowMenu($"Could not open the town. {ex.Message}");
            return;
        }

        // Rebuild every draft, overlay and audio player. Only the save lock follows us.
        var next = GD.Load<PackedScene>("res://scenes/Town.tscn").Instantiate<TownScreen>();
        next.desktop = desktop;
        next.session = active;
        desktop = null;
        var tree = GetTree();
        bool main = tree.CurrentScene == this;
        var parent = GetParent();
        parent.RemoveChild(this);
        parent.AddChild(next);
        if (main) tree.CurrentScene = next;
        QueueFree();
    }
}
