using Godot;

namespace Tavern.Game;

public partial class TownScreen
{
    private const float CrossfadeSeconds = 1.5f;
    private const float MusicLevel = 0.5f;

    private AudioStreamPlayer generalMusic = null!;
    private AudioStreamPlayer tavernMusic = null!;
    private float tavernMix;
    private float MusicTarget => place == Place.Tavern ? 1f : 0f;

    private void StartMusic()
    {
        generalMusic = MusicPlayer("GeneralMusic", "res://audio/general.ogg");
        tavernMusic = MusicPlayer("TavernMusic", "res://audio/tavern.ogg");
        tavernMix = MusicTarget;
        MixMusic();
    }

    private AudioStreamPlayer MusicPlayer(string name, string path)
    {
        var player = new AudioStreamPlayer { Name = name, Stream = GD.Load<AudioStream>(path) };
        AddChild(player);
        return player;
    }

    public override void _Process(double delta)
    {
        if (tavernMix == MusicTarget) return;
        tavernMix = Mathf.MoveToward(tavernMix, MusicTarget, (float)delta / CrossfadeSeconds);
        MixMusic();
    }

    private void MixMusic()
    {
        // Equal power in both directions, including a reversal halfway through a fade.
        SetMusicLevel(generalMusic, 1f - tavernMix);
        SetMusicLevel(tavernMusic, tavernMix);
    }

    private static void SetMusicLevel(AudioStreamPlayer player, float share)
    {
        player.VolumeLinear = MusicLevel * Mathf.Sin(share * Mathf.Pi / 2f);
        player.StreamPaused = share == 0f;
        if (share > 0f && !player.Playing) player.Play();
    }
}
