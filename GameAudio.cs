using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Microsoft.UI.Dispatching;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace IWA;

internal sealed class GameAudio : IDisposable
{
    private const int ChannelCount = 2;
    private readonly DispatcherQueue _dispatcher;
    private readonly DispatcherQueueTimer _fadeTimer;
    private readonly Dictionary<MediaPlayer, Playback> _playing = [];
    private readonly Playback?[] _music = new Playback?[ChannelCount];
    private readonly Playback?[] _scenarioEffects = new Playback?[ChannelCount];
    private Playback? _effectBoosterSound;
    private AudioVolumes _volumes;
    private ExternalMusic? _externalMusic;
    private Task _externalTask = Task.CompletedTask;
    private readonly ScenarioAudioCache _materialCache = new();
    private readonly Dictionary<(string Path, bool Music), string?> _materialPaths = new();
    private string? _materialScenario;
    private SkinDefinition? _systemSkin;

    internal void SelectSystemSkin(InnSkin? skin) => _systemSkin = skin?.Available == true ? skin.Definition : null;

    internal async Task ApplyScenarioResponseAsync(JsonNode result, Func<string?, string?> assetPath,
        Action<string, string> status, string scenarioPath, bool archive,
        Func<JsonObject, CancellationToken, Task<JsonNode>> request, CancellationToken cancellation)
    {
        if (!string.Equals(_materialScenario, scenarioPath, StringComparison.OrdinalIgnoreCase))
        {
            _materialScenario = scenarioPath;
            _materialPaths.Clear();
        }
        Func<string?, string?> local = archive ? _ => null : assetPath;
        var requested = new List<(string Path, bool Music)>();
        // Key by the particular cue, not its authored filename. Owned and
        // scenario-local cards may request different bytes under the same name.
        var retained = new Dictionary<JsonNode, string?>();
        if (result["audio"] is JsonArray audio)
        {
            foreach (var item in audio.OfType<JsonObject>())
            {
                cancellation.ThrowIfCancellationRequested();
                if (item.ContainsKey("data_base64"))
                {
                    retained[item] = await _materialCache.StoreAsync(item["data_base64"]?.GetValue<string>(),
                        item["extension"]?.GetValue<string>(), cancellation);
                    continue;
                }
                if (item["path"]?.GetValue<string>() is { Length: > 0 } name)
                    requested.Add((name, item["kind"]?.GetValue<string>() == "bgm"));
            }
        }
        else
        {
            if (result["bgm"] is JsonArray { Count: > 0 } music && music.Last()?.GetValue<string>() is { Length: > 0 } bgm)
                requested.Add((bgm, true));
            if (result["sounds"] is JsonArray sounds)
                foreach (var item in sounds)
                    if (item?.GetValue<string>() is { Length: > 0 } name) requested.Add((name, false));
        }
        foreach (var key in requested.Distinct())
        {
            cancellation.ThrowIfCancellationRequested();
            if (_materialPaths.ContainsKey(key) || (key.Music && OriginalAudioFiles.IsReset(key.Path))) continue;
            string? resolved = null;
            try
            {
                // All new-engine lookups go through the same bounded, scoped
                // resolver. A refused or absent resource is not permission to
                // try a different file on the client's filesystem.
                var resource = await request(new JsonObject
                {
                    ["command"] = "scenario_material", ["path"] = key.Path,
                    ["kind"] = key.Music ? "music" : "sound"
                }, cancellation);
                string? extension = resource["extension"]?.GetValue<string>();
                // Only an engine-validated loose-file response may bypass the
                // bounded archive byte transfer. Gameplay cues cannot supply it.
                resolved = ScenarioAudioCache.EngineFile(resource["file_path"]?.GetValue<string>(), extension)
                    ?? await _materialCache.StoreAsync(resource["data_base64"]?.GetValue<string>(), extension, cancellation);
            }
            catch (EngineFailure error) when (error.Code == "engine.unknown_command")
            {
                // Compatibility only for old engines. AssetPath itself rejects
                // escapes and reparse points; archives never read neighbors.
                resolved = OriginalAudioFiles.ResolveScenario(key.Path, local, key.Music,
                    OriginalAudioFolder, BundledAudioDirectory);
            }
            catch (EngineFailure error)
            {
                Trace.TraceWarning("Scenario audio material could not load: {0}", error.Message);
            }
            // Remember a negative result too. Otherwise repeated missing files
            // would make an API request or silently fall through to another root.
            _materialPaths[key] = resolved;
        }
        ApplyResponse(result, status, retained);
    }

    internal MidiSoundFont SoundFont { get; set; }
    internal WindowsMidiDestination MidiDestination { get; set; }
    internal string? OriginalAudioFolder { get; set; }

    private static string BundledAudioDirectory => Path.Combine(AppContext.BaseDirectory, "ClassicAudio");

    internal GameAudio(DispatcherQueue dispatcher, AudioVolumes initialVolumes, string? soundFontPath,
        WindowsMidiDestination midiDestination)
    {
        _dispatcher = dispatcher;
        _volumes = initialVolumes;
        SoundFont = MidiSoundFont.Load(soundFontPath);
        MidiDestination = midiDestination;
        _fadeTimer = dispatcher.CreateTimer();
        _fadeTimer.Interval = TimeSpan.FromMilliseconds(15);
        _fadeTimer.Tick += (_, _) =>
        {
            bool fading = false;
            foreach (var playback in _playing.Values.ToArray())
            {
                if (playback.Fade is not { } fade) continue;
                double progress = Math.Min(1, Stopwatch.GetElapsedTime(fade.Start).TotalMilliseconds / fade.Duration);
                playback.Level = fade.From + (fade.To - fade.From) * progress;
                UpdateVolume(playback);
                if (progress < 1) fading = true;
                else if (fade.Stop) Remove(playback.Player);
                else playback.Fade = null;
            }
            if (!fading) _fadeTimer.Stop();
        };
    }

    internal void SetVolumes(AudioVolumes volumes)
    {
        _volumes = volumes;
        foreach (var playback in _playing.Values) UpdateVolume(playback);
        _externalMusic?.SetUserVolume(_volumes.Music / 100.0);
    }

    private void ApplyResponse(JsonNode result, Action<string, string> status, IReadOnlyDictionary<JsonNode, string?> retained)
    {
        if (result["audio"] is JsonArray audio)
        {
            foreach (var item in audio)
            {
                int channel = item?["channel"]?.GetValue<int>() ?? 0;
                if (item is null || channel < 0 || channel >= ChannelCount) continue;
                string? name = item["path"]?.GetValue<string>();
                double level = Math.Clamp(item["volume"]?.GetValue<int>() ?? 100, 0, 100) / 100.0;
                int fade = Math.Max(0, item["fadein"]?.GetValue<int>() ?? 0);
                bool hasRetained = retained.TryGetValue(item, out string? ownedPath);
                switch (item["kind"]?.GetValue<string>())
                {
                    case "bgm":
                        ApplyMusic(name, status, hasRetained ? ownedPath : ResolveScenarioAudio(name, music: true), channel, level,
                            item["loopcount"]?.GetValue<int>() ?? 0, fade);
                        break;
                    case "sound":
                        if ((hasRetained ? ownedPath : ResolveScenarioAudio(name, music: false)) is { } path)
                            PlayFile(path, _scenarioEffects, channel, level,
                                item["loopcount"]?.GetValue<int>() ?? 1, fade);
                        break;
                }
            }
            PlayLegacyEffects(result, includePaths: false);
        }
        else
        {
            PlayLegacyEffects(result, includePaths: true);
        }

        if (result["phase"]?.GetValue<string>() is ("game_over" or "battle_defeat") &&
            SystemAudioPath("DefOver.mid") is { } gameOver)
        {
            PlaySystemMusicPath(gameOver);
        }
        else if (result["audio"] is not JsonArray && result["bgm"] is JsonArray { Count: > 0 } music)
        {
            ApplyMusic(music.Last()?.GetValue<string>(), status,
                ResolveScenarioAudio(music.Last()?.GetValue<string>(), music: true));
        }
    }

    private void ApplyMusic(string? name, Action<string, string> status, string? path,
        int channel = 0, double level = 1, int loops = 0, int fade = 0)
    {
        if (_volumes.Music > 0 && path is null && !string.IsNullOrWhiteSpace(name) && !OriginalAudioFiles.IsReset(name))
            status("BGMのファイルが見つかりません。", "bgm:" + name);
        PlayFile(path, _music, channel, level, loops, fade, message => status(message, "bgm:" + name));
    }

    internal void PlaySystemMusic(string track)
    {
        _materialPaths.Clear();
        _materialScenario = null;
        PlaySystemMusicPath(SystemAudioPath(track + ".mid"));
        if (_externalTask.IsCompleted)
            _materialCache.ReleaseUnused(_playing.Values.Select(playback => playback.Path)
                .Append(_externalMusic?.Path).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase));
    }

    private void PlaySystemMusicPath(string? path)
    {
        foreach (var playback in _playing.Values.Where(p => p.Music && p != _music[0]).ToArray())
            Remove(playback.Player);
        PlayFile(path, _music, 0, 1, 0, 0);
    }

    internal void PlaySystemEffect(string effect)
    {
        if (_volumes.Effects <= 0) return;
        // The recovery cue belongs to the return animation, not to scenario material.
        bool finishAfterScenario = effect == "Harvest";
        void PlayCue(string path)
        {
            // Reboot starts each member recovery on the same sound channel.
            if (finishAfterScenario)
                foreach (var previous in _playing.Values.Where(p => p.FinishAfterScenario).ToArray())
                    Remove(previous.Player);
            PlayFile(path, finishAfterScenario: finishAfterScenario);
        }
        string? original = effect switch
        {
            "Click" => "システム・クリック.wav",
            "Screenshot" => "システム・スクリーンショット.wav",
            "Harvest" => "システム・収穫.ogg",
            _ => null
        };
        if (_systemSkin is { } skin)
        {
            string key = effect.ToLowerInvariant();
            string requested = skin.Sounds.TryGetValue(key, out string? authored) ? authored : original ?? effect + ".ogg";
            // An explicit empty value is deliberate silence.
            if (string.IsNullOrWhiteSpace(requested)) return;
            if (OriginalAudioFiles.ResolveSkin(requested, music: false, DataFolders.Current.Skins, skin.Id) is { } custom)
            { PlayCue(custom); return; }
        }
        string bundled = Path.Combine(BundledAudioDirectory, effect + ".ogg");
        string? path = File.Exists(bundled) ? bundled : OriginalAudioFiles.ResolveShared(
            original ?? effect + ".ogg", music: false, OriginalAudioFolder, BundledAudioDirectory);
        if (path is not null) PlayCue(path);
    }

    internal void PlayEffectBoosterWave(string? wavBase64)
    {
        // Reboot plays an EffectBooster WAV on normal scenario channel zero, replacing
        // its previous sound and without delaying the next authored instruction.
        const int maxWavBytes = 1024 * 1024;
        if (wavBase64 is null || wavBase64.Length is < 16 or > ((maxWavBytes + 2) / 3 * 4)) return;
        byte[] data;
        try { data = Convert.FromBase64String(wavBase64); }
        catch (FormatException) { return; }
        if (data.Length is < 12 or > maxWavBytes ||
            !data.AsSpan(0, 4).SequenceEqual("RIFF"u8) || !data.AsSpan(8, 4).SequenceEqual("WAVE"u8)) return;

        if (_scenarioEffects[0] is { } previous) Remove(previous.Player);
        if (_volumes.Effects <= 0) return;
        var playback = Start(() => OpenEmbedded(data), false, 1, 0, 1, null);
        _scenarioEffects[0] = _effectBoosterSound = playback;
    }

    internal void StopEffectBoosterSound()
    {
        if (_effectBoosterSound is { } playback) Remove(playback.Player);
    }

    private string? SystemAudioPath(string file) =>
        (_systemSkin is { } skin ? OriginalAudioFiles.ResolveSkin(file, music: true, DataFolders.Current.Skins, skin.Id) : null)
        ?? OriginalAudioFiles.ResolveShared(file, music: true, OriginalAudioFolder, BundledAudioDirectory);

    private string? ResolveScenarioAudio(string? file, bool music) =>
        file is not null && _materialPaths.TryGetValue((file, music), out string? material) ? material :
        null;

    private void PlayLegacyEffects(JsonNode result, bool includePaths)
    {
        var sounds = includePaths ? result["sounds"] as JsonArray : null;
        int count = sounds?.Count ?? 0;
        var embedded = (result["embedded_sounds"] as JsonArray ?? [])
            .ToLookup(effect => Math.Clamp(effect?["before_sound_index"]?.GetValue<int>() ?? count, 0, count));
        for (int i = 0; i <= count; i++)
        {
            foreach (var effect in embedded[i])
            {
                if (effect?["sound_bytes"] is not JsonArray bytes || bytes.Count == 0) continue;
                if (_volumes.Effects > 0) Start(() => OpenEmbedded(bytes), false, 1, 0, 1, null);
            }
            if (i < count && ResolveScenarioAudio(sounds![i]?.GetValue<string>(), music: false) is { } path)
                PlayFile(path);
        }
    }

    private void PlayFile(string? path, Playback?[]? channels = null, int channel = 0,
        double level = 1, int loops = 1, int fade = 0, Action<string>? status = null, bool allowExternal = true, bool finishAfterScenario = false)
    {
        bool music = channels == _music;
        loops = Math.Max(0, loops);
        bool primary = music && channel == 0;
        if (primary && _externalMusic is { } external)
        {
            if (external.Loops == loops && string.Equals(path, external.Path, StringComparison.OrdinalIgnoreCase))
            {
                external.SetLevel(level, fade);
                return;
            }
            StopExternal();
        }
        if (channels?[channel] is { } previous)
        {
            if (music && previous.LoopCount == loops &&
                string.Equals(path, previous.Path, StringComparison.OrdinalIgnoreCase))
            {
                if ((previous.Fade?.To ?? previous.Level) != level)
                    SetLevel(previous, level, fade);
                return;
            }
            channels[channel] = null;
            SetLevel(previous, 0, fade, stop: true);
        }
        if (path is null || (channels is null && _volumes.Effects == 0)) return;
        if (primary && allowExternal && fade == 0 && MidiDestination.Id is { } id && IsMidi(path))
        {
            StartExternal(id, path, level, loops, status);
            return;
        }

        var playback = Start(() => OpenFile(path, loops), music, level, fade, loops, status);
        if (playback is not null) playback.FinishAfterScenario = finishAfterScenario;
        if (channels is not null) channels[channel] = playback;
    }

    private void StartExternal(string id, string path, double level, int loops, Action<string>? status)
    {
        var playback = new ExternalMusic(path, loops, level, _volumes.Music / 100.0);
        _externalMusic = playback;
        // Stop and clean up channel notes before opening the same port for another file.
        var previous = _externalTask;
        _externalTask = Task.Run(async () =>
        {
            bool failed = false;
            try
            {
                await previous;
                playback.Cancellation.Token.ThrowIfCancellationRequested();
                await WindowsMidiOutput.PlayAsync(id, path, loops, playback.Gain, playback.Cancellation.Token);
            }
            catch (OperationCanceledException) when (playback.Cancellation.IsCancellationRequested) { }
            catch (Exception error) when (error is not OutOfMemoryException) { failed = true; }
            if (!_dispatcher.TryEnqueue(() =>
            {
                playback.Cancellation.Dispose();
                if (_externalMusic != playback) return;
                _externalMusic = null;
                if (failed)
                {
                    status?.Invoke(SoundFont.IsAvailable
                        ? "Windows MIDI出力を使用できないため、アプリ内音源で曲の最初から再生します。"
                        : "Windows MIDI出力を使用できません。音源を設定してください。");
                    PlayFile(path, _music, 0, playback.Level, loops, status: status, allowExternal: false);
                }
            })) playback.Cancellation.Dispose();
        });
    }

    private void StopExternal()
    {
        var current = _externalMusic;
        _externalMusic = null;
        current?.Cancellation.Cancel();
    }

    private Playback? Start(Func<Playback?> open, bool music, double level, int fade, int loops, Action<string>? status)
    {
        Playback? playback = null;
        void Failed(MediaPlayer player)
        {
            if (!_playing.ContainsKey(player)) return;
            Remove(player);
            status?.Invoke("BGMを再生できませんでした。");
        }
        try
        {
            playback = open();
            if (playback is null) return null;
            var player = playback.Player;
            playback.Music = music;
            playback.LoopCount = loops;
            playback.Level = fade > 0 ? 0 : level;
            _playing.Add(player, playback);
            player.MediaEnded += (sender, _) => _dispatcher.TryEnqueue(() => Ended(sender));
            player.MediaFailed += (sender, args) =>
            {
                Trace.TraceWarning("Media playback failed: {0}", args.ErrorMessage);
                _dispatcher.TryEnqueue(() => Failed(sender));
            };
            UpdateVolume(playback);
            player.Source = playback.Source;
            player.Play();
            if (fade > 0) SetLevel(playback, level, fade);
            return playback;
        }
        catch (Exception error) when (IsMediaError(error))
        {
            if (playback is not null) Remove(playback.Player);
            Trace.TraceWarning("Audio playback failed: {0}", error);
            status?.Invoke("BGMを再生できませんでした。");
            return null;
        }
    }

    private void UpdateVolume(Playback playback) =>
        playback.Player.Volume = playback.Level * (playback.Music ? _volumes.Music : _volumes.Effects) / 100.0;

    private void SetLevel(Playback playback, double target, int duration, bool stop = false)
    {
        if (duration == 0)
        {
            if (stop) Remove(playback.Player);
            else
            {
                playback.Fade = null;
                playback.Level = target;
                UpdateVolume(playback);
            }
            return;
        }
        playback.Fade = new(playback.Level, target, Stopwatch.GetTimestamp(), duration, stop);
        if (!_fadeTimer.IsRunning) _fadeTimer.Start();
    }

    private void Ended(MediaPlayer player)
    {
        if (!_playing.TryGetValue(player, out var playback)) return;
        if (playback.Fade?.Stop == true || playback.RemainingPlays <= 1)
        {
            Remove(player);
            return;
        }
        try
        {
            playback.RemainingPlays--;
            player.PlaybackSession.Position = TimeSpan.Zero;
            player.Play();
        }
        catch (Exception error) when (IsMediaError(error))
        {
            Trace.TraceWarning("Audio repeat failed: {0}", error);
            Remove(player);
        }
    }

    private Playback? OpenFile(string path, int loops)
    {
        if (IsMidi(path))
        {
            using var file = File.OpenRead(path);
            return MidiPlayback.Open(file, loops, SoundFont) is { } midi ? Open(midi, path: path) : null;
        }
        return Open(MediaSource.CreateFromUri(new Uri(path)), loops, path);
    }

    private static bool IsMidi(string path) => Path.GetExtension(path).ToLowerInvariant() is ".mid" or ".midi" or ".rmi";

    private Playback? OpenEmbedded(JsonArray bytes) =>
        OpenEmbedded(bytes.Select(value => value?.GetValue<byte>() ?? 0).ToArray());

    private Playback? OpenEmbedded(byte[] data)
    {
        if (data.AsSpan().StartsWith("MThd"u8) ||
            (data.AsSpan().StartsWith("RIFF"u8) && data.Length >= 12 && data.AsSpan(8, 4).SequenceEqual("RMID"u8)))
        {
            using var file = new MemoryStream(data, writable: false);
            return MidiPlayback.Open(file, 1, SoundFont) is { } midi ? Open(midi) : null;
        }
        var stream = new MemoryStream(data, writable: false).AsRandomAccessStream();
        try
        {
            return Open(MediaSource.CreateFromStream(stream, ""), stream: stream);
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    private static Playback Open(MediaSource source, int loops = 1, string? path = null, IDisposable? stream = null)
    {
        var player = new MediaPlayer();
        var playback = new Playback(player, source, stream, path) { RemainingPlays = loops };
        try
        {
            player.IsLoopingEnabled = loops == 0;
            player.CommandManager.IsEnabled = false;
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

    private void Remove(MediaPlayer player)
    {
        if (!_playing.Remove(player, out var playback)) return;
        if (ReferenceEquals(_effectBoosterSound, playback)) _effectBoosterSound = null;
        int music = Array.IndexOf(_music, playback);
        if (music >= 0) _music[music] = null;
        int effect = Array.IndexOf(_scenarioEffects, playback);
        if (effect >= 0) _scenarioEffects[effect] = null;
        playback.Dispose();
    }

    internal void StopEffects()
    {
        foreach (var playback in _playing.Values.Where(p => !p.Music).ToArray())
            Remove(playback.Player);
    }

    // Engine-owned large archive files remain alive until the adventure
    // connection closes. Release Windows media handles first so the engine
    // can delete its temporary cache on graceful process exit.
    internal async Task ReleaseScenarioAsync()
    {
        StopExternal();
        // Only the final local system recovery cue may finish in the inn.
        // All scenario media handles still close before the engine cache is deleted.
        foreach (var playback in _playing.Values.Where(p => !p.FinishAfterScenario).ToArray()) Remove(playback.Player);
        _materialPaths.Clear();
        _materialScenario = null;
        try { await _externalTask.WaitAsync(TimeSpan.FromSeconds(1)); }
        catch (TimeoutException) { }
        catch (Exception error) when (IsMediaError(error))
        {
            Trace.TraceWarning("MIDI cleanup failed: {0}", error.Message);
        }
        if (_externalTask.IsCompleted)
            _materialCache.ReleaseUnused(new HashSet<string>(StringComparer.OrdinalIgnoreCase));
    }

    public void Dispose()
    {
        StopExternal();
        // Give an open port time to send note cleanup before the last window closes.
        _externalTask.Wait(TimeSpan.FromMilliseconds(250));
        _fadeTimer.Stop();
        foreach (var player in _playing.Keys.ToArray()) Remove(player);
        _materialCache.Dispose();
    }

    private sealed record VolumeFade(double From, double To, long Start, int Duration, bool Stop);

    private sealed class ExternalMusic(string path, int loops, double level, double userVolume)
    {
        internal string Path { get; } = path;
        internal int Loops { get; } = loops;
        internal CancellationTokenSource Cancellation { get; } = new();
        private double _userVolume = userVolume;
        private ExternalFade _level = new(level, level, 0, 0);
        internal double Level => Volatile.Read(ref _level).To;
        internal void SetUserVolume(double value) => Volatile.Write(ref _userVolume, value);
        internal void SetLevel(double value, int fade) =>
            Volatile.Write(ref _level, new ExternalFade(CurrentLevel(), value, Stopwatch.GetTimestamp(), fade));
        internal double Gain() => CurrentLevel() * Volatile.Read(ref _userVolume);

        private double CurrentLevel()
        {
            var fade = Volatile.Read(ref _level);
            if (fade.Duration <= 0) return fade.To;
            double progress = Math.Min(1, Stopwatch.GetElapsedTime(fade.Start).TotalMilliseconds / fade.Duration);
            return fade.From + (fade.To - fade.From) * progress;
        }

        private sealed record ExternalFade(double From, double To, long Start, int Duration);
    }

    private sealed class Playback(MediaPlayer player, MediaSource source, IDisposable? stream, string? path) : IDisposable
    {
        internal MediaPlayer Player { get; } = player;
        internal MediaSource Source { get; } = source;
        internal string? Path { get; } = path;
        internal bool Music { get; set; }
        internal bool FinishAfterScenario { get; set; }
        internal int LoopCount { get; set; }
        internal int RemainingPlays { get; set; }
        internal double Level { get; set; }
        internal VolumeFade? Fade { get; set; }

        public void Dispose()
        {
            Player.Dispose();
            Source.Dispose();
            stream?.Dispose();
        }
    }
}
