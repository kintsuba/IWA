using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Microsoft.UI.Dispatching;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace IWA;

internal sealed class GameAudio(DispatcherQueue dispatcher, AudioVolumes initialVolumes) : IDisposable
{
    private readonly Dictionary<MediaPlayer, Playback> _effects = [];
    private Playback? _music;
    private string? _musicPath;

    private AudioVolumes Volumes { get; set; } = initialVolumes;

    internal void SetVolumes(AudioVolumes volumes)
    {
        Volumes = volumes;
        if (_music is { } music) music.Player.Volume = volumes.Music / 100.0;
        foreach (var effect in _effects.Values) effect.Player.Volume = volumes.Effects / 100.0;
    }

    internal void ApplyMusic(JsonNode result, Func<string?, string?> assetPath, Action<string> status)
    {
        if (result["phase"]?.GetValue<string>() is ("game_over" or "battle_defeat") &&
            SystemAudioPath("DefOver.mid") is { } gameOver)
        {
            PlayMusic(gameOver, status);
            return;
        }
        if (result["bgm"] is not JsonArray { Count: > 0 } music) return;
        var name = music.Last()?.GetValue<string>();
        var file = name?.Replace('\\', '/');
        var defaultTrack = file?.StartsWith("Bgm/", StringComparison.OrdinalIgnoreCase) == true ? file[4..] : file;
        var path = assetPath(name) ?? (defaultTrack?.ToUpperInvariant() switch
        {
            "DEFOPEN.MID" => SystemAudioPath("DefOpen.mid"),
            "DEFINN.MID" => SystemAudioPath("DefInn.mid"),
            "DEFBATTLE.MID" => SystemAudioPath("DefBattle.mid"),
            "DEFOVER.MID" => SystemAudioPath("DefOver.mid"),
            _ => null
        });
        if (path is null && !string.IsNullOrWhiteSpace(name) &&
            !string.Equals(Path.GetFileNameWithoutExtension(name), "DefReset", StringComparison.OrdinalIgnoreCase))
            status("BGMのファイルが見つかりません。");
        PlayMusic(path, status);
    }

    internal void PlaySystemMusic(string track) => PlayMusic(SystemAudioPath(track + ".mid"), null);

    internal void PlaySystemEffect(string effect)
    {
        if (SystemAudioPath(effect + ".ogg") is { } path)
            PlayEffect(() => OpenFile(path, false, Volumes.Effects, RemoveEffect));
    }

    private static string? SystemAudioPath(string file)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "ClassicAudio", file);
        return File.Exists(path) ? path : null;
    }

    private void PlayMusic(string? path, Action<string>? status)
    {
        if (string.Equals(path, _musicPath, StringComparison.OrdinalIgnoreCase)) return;
        StopMusic();
        if (path is null) return;
        try
        {
            _music = OpenFile(path, true, Volumes.Music, sender =>
            {
                if (_music?.Player != sender) return;
                StopMusic();
                status?.Invoke("BGMを再生できませんでした。");
            });
            _music?.Player.Play();
            _musicPath = _music is null ? null : path;
        }
        catch (Exception error) when (IsMediaError(error))
        {
            StopMusic();
            System.Diagnostics.Trace.TraceWarning("BGM playback failed for {0}: {1}", path, error);
            status?.Invoke("BGMを再生できませんでした。");
        }
    }

    internal void PlayEffects(JsonNode result, Func<string?, string?> assetPath)
    {
        var sounds = result["sounds"] as JsonArray;
        int count = sounds?.Count ?? 0;
        var embedded = (result["embedded_sounds"] as JsonArray ?? [])
            .ToLookup(effect => Math.Clamp(effect?["before_sound_index"]?.GetValue<int>() ?? count, 0, count));
        for (int i = 0; i <= count; i++)
        {
            foreach (var effect in embedded[i])
            {
                if (effect?["sound_bytes"] is not JsonArray bytes || bytes.Count == 0) continue;
                PlayEffect(() => OpenEmbedded(bytes, Volumes.Effects));
            }
            if (i == count) break;
            if (assetPath(sounds![i]?.GetValue<string>()) is { } path)
                PlayEffect(() => OpenFile(path, false, Volumes.Effects, RemoveEffect));
        }
    }

    private void PlayEffect(Func<Playback?> open)
    {
        if (Volumes.Effects == 0) return;
        Playback? effect = null;
        try
        {
            effect = open();
            if (effect is null) return;
            var player = effect.Player;
            _effects.Add(player, effect);
            player.MediaEnded += (sender, _) => dispatcher.TryEnqueue(() => RemoveEffect(sender));
            player.Play();
        }
        catch (Exception error) when (IsMediaError(error))
        {
            if (effect is not null) RemoveEffect(effect.Player);
            System.Diagnostics.Trace.TraceWarning("Sound effect playback failed: {0}", error);
        }
    }

    private Playback? OpenFile(string path, bool loop, int volume, Action<MediaPlayer> failed)
    {
        string extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension is ".mid" or ".midi" or ".rmi")
        {
            using var file = File.OpenRead(path);
            return MidiPlayback.Open(file, loop) is { } midi ? Open(midi, false, volume, failed) : null;
        }
        return Open(MediaSource.CreateFromUri(new Uri(path)), loop, volume, failed);
    }

    private Playback? OpenEmbedded(JsonArray bytes, int volume)
    {
        byte[] data = bytes.Select(value => value?.GetValue<byte>() ?? 0).ToArray();
        if (data.AsSpan().StartsWith("MThd"u8) ||
            (data.AsSpan().StartsWith("RIFF"u8) && data.Length >= 12 && data.AsSpan(8, 4).SequenceEqual("RMID"u8)))
        {
            using var file = new MemoryStream(data, writable: false);
            return MidiPlayback.Open(file, false) is { } midi ? Open(midi, false, volume, RemoveEffect) : null;
        }
        var stream = new MemoryStream(data, writable: false).AsRandomAccessStream();
        try
        {
            return Open(MediaSource.CreateFromStream(stream, ""), false, volume, RemoveEffect, stream);
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    private Playback Open(MediaSource source, bool loop, int volume, Action<MediaPlayer> failed, IDisposable? stream = null)
    {
        var player = new MediaPlayer();
        var playback = new Playback(player, source, stream);
        try
        {
            player.Volume = volume / 100.0;
            player.IsLoopingEnabled = loop;
            player.CommandManager.IsEnabled = false;
            player.MediaFailed += (sender, args) =>
            {
                System.Diagnostics.Trace.TraceWarning("Media playback failed: {0}", args.ErrorMessage);
                dispatcher.TryEnqueue(() => failed(sender));
            };
            player.Source = source;
            return playback;
        }
        catch
        {
            playback.Dispose();
            throw;
        }
    }

    private static bool IsMediaError(Exception error) =>
        error is IOException or InvalidDataException or UnauthorizedAccessException or COMException or
        ArgumentException or FormatException or OverflowException or NotSupportedException;

    private void RemoveEffect(MediaPlayer player)
    {
        if (_effects.Remove(player, out var effect)) effect.Dispose();
    }

    private void StopMusic()
    {
        var music = _music;
        _music = null;
        _musicPath = null;
        music?.Dispose();
    }

    internal void StopEffects()
    {
        foreach (var effect in _effects.Values) effect.Dispose();
        _effects.Clear();
    }

    public void Dispose()
    {
        StopMusic();
        StopEffects();
    }

    private sealed record Playback(MediaPlayer Player, MediaSource Source, IDisposable? Stream) : IDisposable
    {
        public void Dispose()
        {
            Player.Dispose();
            Source.Dispose();
            Stream?.Dispose();
        }
    }
}
