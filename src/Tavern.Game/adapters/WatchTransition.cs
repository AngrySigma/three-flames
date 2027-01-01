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
    private bool boardFading;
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

    // Godot fades a stopped player through the next mixer block. If a cue
    // overruns its slot, leave 25 ms for that fade before the next recording.
    private static AudioStreamWav AfterStop(AudioStreamWav source)
    {
        var copy = (AudioStreamWav)source.Duplicate();
        int frameBytes = (source.Stereo ? 2 : 1) * (source.Format == AudioStreamWav.FormatEnum.Format16Bits ? 2 : 1);
        var pcm = source.Data;
        var guarded = new byte[pcm.Length + source.MixRate / 40 * frameBytes];
        pcm.CopyTo(guarded, guarded.Length - pcm.Length);
        copy.Data = guarded;
        copy.ResourceName = source.ResourcePath.GetFile().GetBaseName();
        return copy;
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

        // The shader and dust use the original chalk timeline. Only slow it after the wipe starts.
        const float wipeStart = 0.20f, chalkSpeed = 0.5f;
        const float finish = wipeStart + (0.92f - wipeStart) / chalkSpeed;

        AudioStreamPlayer Sound(string effect, bool afterStop = false)
        {
            var sound = watchSounds[effect];
            var player = new AudioStreamPlayer
            {
                Name = effect + "Sound", Bus = EffectsBus, Stream = afterStop ? AfterStop((AudioStreamWav)sound) : sound
            };
            overlay.AddChild(player);
            player.Play();
            return player;
        }

        var action = Sound(key, boardFading);
        AudioStreamPlayer? wipe = null, write = null;
        try
        {
            for (float t = 0; t < finish; t += (float)GetProcessDeltaTime())
            {
                float chalkTime = t < wipeStart ? t : wipeStart + (t - wipeStart) * chalkSpeed;
                // Action recordings last at most 450 ms. Stop any remaining playback
                // before either board cue, even if a single frame crosses both starts.
                bool stopping = false;
                if (wipe == null && t >= 0.47f)
                {
                    stopping = action.Playing;
                    action.Stop();
                    wipe = Sound("wipe", stopping);
                }
                if (write == null && chalkTime >= 0.52f)
                {
                    dateLabel.Text = Date(next.Tick).Replace(" · ", "\n");
                    write = Sound("write", stopping);
                }
                chalk.SetShaderParameter("clock_size", dateLabel.Size);
                chalk.SetShaderParameter("elapsed", chalkTime);
                if (incoming != null) incoming.Modulate = new Color(1, 1, 1, Mathf.SmoothStep(0.08f, 0.94f, t));
                MoveVignette(vignette, key, t);
                ScatterChalk(dust, chalkTime, dawn);
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (!IsInsideTree()) return;
            }
        }
        finally
        {
            boardFading = wipe?.Playing == true || write?.Playing == true;
            action.Stop();
            wipe?.Stop();
            write?.Stop();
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
