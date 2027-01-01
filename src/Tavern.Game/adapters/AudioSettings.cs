using System;
using System.IO;
using System.Text.Json;
using Godot;

namespace Tavern.Game;

public partial class TownScreen
{
    private const string MusicBus = "Music";
    private const string EffectsBus = "Effects";
    private static string AudioPath => ProjectSettings.GlobalizePath("user://audio.json");

    private static void RestoreAudioLevels()
    {
        int musicLevel = 100, effectsLevel = 100;
        try
        {
            if (File.Exists(AudioPath))
            {
                using var file = JsonDocument.Parse(File.ReadAllBytes(AudioPath));
                var root = file.RootElement;
                int Read(string key) =>
                    root.ValueKind == JsonValueKind.Object && root.TryGetProperty(key, out var item) &&
                    item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out int level) && level is >= 0 and <= 100
                        ? level : 100;
                musicLevel = Read(MusicBus);
                effectsLevel = Read(EffectsBus);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            GD.PushWarning("Cannot read audio settings. Using the original mix.");
        }
        ApplyVolume(MusicBus, musicLevel);
        ApplyVolume(EffectsBus, effectsLevel);
    }

    private static void ApplyVolume(string bus, int percent)
    {
        int index = AudioServer.GetBusIndex(bus);
        AudioServer.SetBusMute(index, percent == 0);
        AudioServer.SetBusVolumeLinear(index, percent / 100f);
    }

    private static int Volume(string bus) =>
        Mathf.RoundToInt(AudioServer.GetBusVolumeLinear(AudioServer.GetBusIndex(bus)) * 100);

    private void ShowSettings()
    {
        void Back()
        {
            ShowMenu();
            settingsButton!.GrabFocus();
        }
        MenuPage("Settings", Back);
        var warning = Text("Changes apply now, but could not be saved on this device.", 18, SoftInk);
        warning.Hide();
        var first = VolumeSlider("Music", MusicBus, warning);
        VolumeSlider("Sound effects", EffectsBus, warning);
        menuBody!.AddChild(warning);
        Gap(menuBody);
        MenuChoice("Back", Back);
        first.GrabFocus();
    }

    private HSlider VolumeSlider(string caption, string bus, Label warning)
    {
        int percent = Volume(bus);
        var row = new HBoxContainer();
        menuBody!.AddChild(row);
        var name = Text(caption, 22, Ink, true);
        name.AutowrapMode = TextServer.AutowrapMode.Off;
        name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(name);
        var value = Text($"{percent}%", 22, Ink, align: HorizontalAlignment.Right);
        value.AutowrapMode = TextServer.AutowrapMode.Off;
        value.CustomMinimumSize = new Vector2(90, 0);
        row.AddChild(value);

        var slider = new HSlider
        {
            Name = bus + "Volume", MinValue = 0, MaxValue = 100, Step = 1, Value = percent,
            CustomMinimumSize = new Vector2(0, 34), FocusMode = FocusModeEnum.All
        };
        slider.AddThemeStyleboxOverride("slider", Frame(Wood, Ink, 1, 4));
        slider.AddThemeStyleboxOverride("grabber_area", Frame(Brass, Ink, 1, 4));
        slider.AddThemeStyleboxOverride("grabber_area_highlight", Frame(Gold, Ink, 1, 4));
        slider.AddThemeStyleboxOverride("focus", Frame(Colors.Transparent, Ink, 2, 4));
        slider.ValueChanged += amount =>
        {
            value.Text = $"{(int)amount}%";
            ApplyVolume(bus, (int)amount);
            try
            {
                var levels = new System.Collections.Generic.Dictionary<string, int>
                {
                    [MusicBus] = Volume(MusicBus), [EffectsBus] = Volume(EffectsBus)
                };
                File.WriteAllText(AudioPath, JsonSerializer.Serialize(levels));
                warning.Hide();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                warning.Show();
            }
        };
        menuBody.AddChild(slider);
        return slider;
    }
}
