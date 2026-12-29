using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using Tavern.Application;
using Tavern.Core.Simulation;

namespace Tavern.Game;

public partial class TownScreen
{
    private readonly Dictionary<string, Texture2D> watchPaintings = new();
    private readonly Dictionary<string, AudioStream> watchSounds = new();
    private ShaderMaterial chalk = null!;

    private Texture2D Landscape(Place location, Watch watch)
    {
        bool tavern = location == Place.Tavern;
        return Picture(watch switch
        {
            Watch.Morning => tavern ? "tavern" : "sterzing",
            Watch.Afternoon => tavern ? "tavern" : "sterzing",
            Watch.Evening => tavern ? "tavern-night" : "sterzing-night",
            _ => tavern ? "tavern-night" : "sterzing-night"
        });
    }

    private void PrepareWatchEffects()
    {
        // Avoid first-use decoding in the middle of a watch.
        foreach (var location in new[] { Place.City, Place.Tavern })
            foreach (var watch in System.Enum.GetValues<Watch>()) Landscape(location, watch);
        foreach (string key in new[] { "inn", "rumours", "hire", "prepare", "visit", "pass", "wipe", "write" })
        {
            watchSounds[key] = GD.Load<AudioStream>($"res://audio/watch/{key}.wav");
            if (key is not ("wipe" or "write"))
                watchPaintings[key] = GD.Load<Texture2D>($"res://art/watch/{key}.png");
        }
        chalk = new ShaderMaterial { Shader = GD.Load<Shader>("res://art/watch/chalk.gdshader") };
    }

    private async Task AnimateWatch(TownCommand command, TownClock next)
    {
        string key = command switch
        {
            RunInn => "inn",
            GatherRumours => "rumours",
            FinishRecruitment => "hire",
            Dispatch or SearchExpedition or FinishExpeditionPreparation => "prepare",
            FinishTownVisit => "visit",
            _ => "pass"
        };
        var overlay = new Control { Name = "WatchTransition", ZIndex = ReadoutLayer + 3 };
        Full(this, overlay);
        var vignette = new Control
        {
            Name = key, Size = new Vector2(260, 230), PivotOffset = new Vector2(130, 195),
            TextureFilter = TextureFilterEnum.LinearWithMipmaps
        };
        overlay.AddChild(vignette);
        var shadow = DisplayTexture(watchPaintings[key]);
        shadow.Modulate = new Color(0.1f, 0.055f, 0.02f, 0.45f);
        Full(vignette, shadow);
        shadow.Position = new Vector2(3, 5);
        Full(vignette, DisplayTexture(watchPaintings[key]));

        var nextArt = Landscape(place, next.Watch);
        TextureRect? incoming = null;
        if (nextArt != panorama.Texture)
        {
            incoming = DisplayTexture(nextArt, cover: true);
            Full(panorama, incoming);
        }

        bool dawn = next.DayIndex != view.Time.DayIndex;
        chalk.SetShaderParameter("dawn", dawn);
        dateLabel.Material = chalk;
        var dust = new ColorRect[16];
        for (int i = 0; i < dust.Length; ++i)
        {
            var fleck = new ColorRect { Color = Cream, Size = new Vector2(1 + i % 3, 1 + i % 2) };
            overlay.AddChild(fleck);
            dust[i] = fleck;
        }

        void Sound(string effect)
        {
            var player = new AudioStreamPlayer { Name = effect + "Sound", Stream = watchSounds[effect] };
            overlay.AddChild(player);
            player.Play();
        }

        Sound(key);
        bool wiping = false, writing = false;
        try
        {
            for (float t = 0; t < 1f; t += (float)GetProcessDeltaTime())
            {
                if (!wiping && t >= 0.20f)
                {
                    wiping = true;
                    Sound("wipe");
                }
                if (!writing && t >= 0.52f)
                {
                    writing = true;
                    dateLabel.Text = Date(next.Tick).Replace(" · ", "\n");
                    Sound("write");
                }
                chalk.SetShaderParameter("clock_size", dateLabel.Size);
                chalk.SetShaderParameter("elapsed", t);
                if (incoming != null) incoming.Modulate = new Color(1, 1, 1, Mathf.SmoothStep(0.08f, 0.94f, t));
                MoveVignette(vignette, key, t);
                ScatterChalk(dust, t, dawn);
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (!IsInsideTree()) return;
            }
        }
        finally
        {
            dateLabel.Material = null;
            panorama.Texture = nextArt;
            incoming?.QueueFree();
            RemoveChild(overlay);
            overlay.QueueFree();
        }
    }

    private void MoveVignette(Control vignette, string key, float t)
    {
        // A short fall followed by a much smaller parabolic rebound.
        float drop = Mathf.Min(t / 0.18f, 1);
        float rebound = Mathf.Clamp((t - 0.18f) / 0.2f, 0, 1);
        float lift = 22 * (1 - drop * drop) + (key == "inn" ? 9 : 3) * 4 * rebound * (1 - rebound);
        float sway = Mathf.Sin(15 * t) * Mathf.Exp(-4 * t);
        vignette.Position = (Size - vignette.Size) / 2 - new Vector2(0, lift);
        vignette.Rotation = key switch
        {
            "inn" => 0.035f * sway,
            "pass" => 0.08f * sway,
            "rumours" => 0,
            _ => -0.05f * sway
        };
        vignette.Modulate = new Color(1, 1, 1, Mathf.SmoothStep(0, 0.12f, t) * (1 - Mathf.SmoothStep(0.78f, 1, t)));
    }

    private void ScatterChalk(ColorRect[] dust, float t, bool dawn)
    {
        for (int i = 0; i < dust.Length; ++i)
        {
            float age = (t - 0.24f - i * 0.013f) / 0.22f;
            dust[i].Visible = age is > 0 and < 1;
            if (!dust[i].Visible) continue;
            float x = i * 5 - 39 + age * (i % 5 - 2) * 4;
            float y = (dawn && i % 2 == 0 ? -12 : 7) + i * 7 % 11 + 12 * age * age;
            dust[i].Position = dateLabel.GetGlobalRect().GetCenter() + new Vector2(x, y);
            dust[i].Modulate = new Color(1, 1, 1, 0.75f * (1 - age));
        }
    }
}
