using System.Collections.Generic;
using Godot;
using Tavern.Application;
using Tavern.Core.Simulation;

namespace Tavern.Game;

public partial class TownScreen
{
    private const float CrossfadeSeconds = 1.5f;
    private const float MusicLevel = 0.5f;

    private const string TitleTrack = "embers_on_the_flagstone";

    private enum Cue { Title, Town, Night, Tavern, Memorial, Library, Region, Departure, OldMansion, Ghost }

    private sealed class Voice(AudioStreamPlayer player)
    {
        public AudioStreamPlayer Player { get; } = player;
        public float Gain { get; set; }
    }

    private readonly Dictionary<Cue, Voice> music = new();
    private enum ExpeditionScore { None, Preparing, Departing }
    private ExpeditionScore expeditionScore;
    private Cue? noticeMusic;

    private Cue LocationMusic => place switch
    {
        Place.Memorial => Cue.Memorial,
        Place.Tavern when view.Activity == TownActivity.ExpeditionPreparation => Cue.Tavern,
        Place.Tavern when RegionalMapVisible => Cue.Region,
        Place.Tavern when ReadingLibrary => Cue.Library,
        Place.Tavern => Cue.Tavern,
        _ => view.Time.Watch == Watch.Night ? Cue.Night : Cue.Town
    };

    private void StartTitleMusic()
    {
        AddMusic(Cue.Title, TitleTrack);
        SetGain(Cue.Title, 1f);
    }

    private void StartMusic()
    {
        AddMusic(Cue.Town, "the_wind_blows_softly");
        AddMusic(Cue.Night, "midnight");
        AddMusic(Cue.Tavern, "lively_tavern");
        AddMusic(Cue.Memorial, "memories_of_the_hill");
        AddMusic(Cue.Library, "mystery");
        AddMusic(Cue.Region, "harbor_after_dusk");
        AddMusic(Cue.Departure, "the_adventure_begins");
        AddMusic(Cue.OldMansion, "old_mansion");
        AddMusic(Cue.Ghost, "ghost");
        UpdateExpeditionMusic(view.Activity);
        SetGain(expeditionScore == ExpeditionScore.Preparing ? Cue.Departure : LocationMusic, 1f);
    }

    private void AddMusic(Cue cue, string file)
    {
        var player = new AudioStreamPlayer
        {
            Name = $"{cue}Music", Bus = MusicBus, Stream = GD.Load<AudioStream>($"res://audio/{file}.ogg"), VolumeLinear = 0
        };
        AddChild(player);
        music.Add(cue, new Voice(player));
    }

    private void UpdateExpeditionMusic(TownActivity activity, bool dispatched = false)
    {
        bool preparing = activity == TownActivity.ExpeditionPreparation;
        if (!preparing && expeditionScore != ExpeditionScore.Preparing) return;
        // Change just this player's loop override. The current pass survives dispatch.
        music[Cue.Departure].Player.Set("parameters/looping", preparing);
        expeditionScore = preparing ? ExpeditionScore.Preparing :
            dispatched ? ExpeditionScore.Departing : ExpeditionScore.None;
    }

    private void PlayNoticeMusic(Cue cue)
    {
        if (expeditionScore == ExpeditionScore.Departing) expeditionScore = ExpeditionScore.None;
        noticeMusic = cue;
        var player = music[cue].Player;
        player.StreamPaused = false;
        player.Play();
    }

    public override void _Process(double delta)
    {
        if (music.Count == 0 || view == null) return;
        var target = noticeMusic ?? (expeditionScore == ExpeditionScore.Preparing ? Cue.Departure : LocationMusic);
        var departure = music[Cue.Departure];
        float timeLeft = departure.Player.Playing
            ? (float)departure.Player.Stream.GetLength() - departure.Player.GetPlaybackPosition() : 0f;
        if (expeditionScore == ExpeditionScore.Departing)
        {
            // Until the watch transition ends, the old view still shows the draft.
            if (view.Activity == TownActivity.ExpeditionPreparation) target = Cue.Library;
            if (target != Cue.Library)
                expeditionScore = ExpeditionScore.None;
            else if (timeLeft > CrossfadeSeconds)
                target = Cue.Departure;
            else if (view.Activity != TownActivity.ExpeditionPreparation)
                expeditionScore = ExpeditionScore.None;
        }

        // Rotate the current mix towards the target. Keeping the ratios of all
        // outgoing voices preserves power even when a third theme interrupts.
        float outgoingPower = 0f;
        foreach (var (cue, voice) in music)
            if (cue != target) outgoingPower += voice.Gain * voice.Gain;
        if (outgoingPower == 0f) return;
        float outgoing = Mathf.Sqrt(outgoingPower);
        float angle = Mathf.Atan2(outgoing, music[target].Gain);
        float remaining = Mathf.Max(0f, angle - Mathf.Pi * 0.5f * (float)delta / CrossfadeSeconds);
        // A late confirmation can leave less than a full fade before the file ends.
        if (target != Cue.Departure && departure.Gain > 0f && timeLeft < CrossfadeSeconds)
            remaining = timeLeft <= delta ? 0f : Mathf.Min(remaining, angle * (1f - (float)delta / timeLeft));
        float scale = Mathf.Sin(remaining) / outgoing;
        foreach (var (cue, voice) in music)
            SetGain(cue, cue == target ? Mathf.Cos(remaining) : voice.Gain * scale);
    }

    private void SetGain(Cue cue, float gain)
    {
        var voice = music[cue];
        if (voice.Gain == gain) return;
        voice.Gain = gain;
        var player = voice.Player;
        player.VolumeLinear = MusicLevel * gain;
        if (cue == Cue.Departure)
        {
            if (gain == 0f) player.Stop();
            else if (!player.Playing && expeditionScore == ExpeditionScore.Preparing) player.Play();
            return;
        }
        player.StreamPaused = gain == 0f;
        if (gain > 0f && !player.Playing) player.Play();
    }
}
