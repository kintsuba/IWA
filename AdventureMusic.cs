using System.Runtime.InteropServices;
using System.Text;
using Microsoft.UI.Dispatching;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace IWA;

internal sealed class AdventureMusic : IDisposable
{
    private readonly string _alias = "iwa" + Guid.NewGuid().ToString("N");
    private readonly DispatcherQueueTimer _midiTimer;
    private readonly DispatcherQueue _dispatcher;
    private readonly Action _failed;
    private MediaPlayer? _player;
    private bool _midiOpen;
    private string? _path;

    internal AdventureMusic(DispatcherQueue dispatcher, Action failed)
    {
        _dispatcher = dispatcher;
        _failed = failed;
        _midiTimer = dispatcher.CreateTimer();
        _midiTimer.Interval = TimeSpan.FromMilliseconds(500);
        _midiTimer.Tick += (_, _) => ContinueMidi();
    }

    internal void Play(string? path)
    {
        if (string.Equals(path, _path, StringComparison.OrdinalIgnoreCase)) return;
        Dispose();
        if (path is null) return;
        _path = path;
        try
        {
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".mid":
                case ".midi":
                    SendMidi($"open \"{path}\" type sequencer alias {_alias}");
                    _midiOpen = true;
                    SendMidi($"play {_alias} from 0");
                    // MCI sequencers don't implement the repeat option used by wave audio.
                    _midiTimer.Start();
                    break;
                case ".wav":
                case ".mp3":
                case ".ogg":
                case ".flac":
                case ".m4a":
                case ".wma":
                    _player = new MediaPlayer { IsLoopingEnabled = true };
                    _player.MediaFailed += (sender, _) => _dispatcher.TryEnqueue(() =>
                    {
                        if (ReferenceEquals(sender, _player)) ReportFailure();
                    });
                    _player.Source = MediaSource.CreateFromUri(new Uri(path));
                    _player.Play();
                    break;
                default:
                    ReportFailure();
                    break;
            }
        }
        catch (Exception error) when (error is IOException or COMException) { ReportFailure(); }
    }

    private void ContinueMidi()
    {
        try
        {
            var state = new StringBuilder(32);
            SendMidi($"status {_alias} mode", state);
            if (state.ToString() == "stopped") SendMidi($"play {_alias} from 0");
        }
        catch (IOException) { ReportFailure(); }
    }

    private void ReportFailure()
    {
        Dispose();
        _failed();
    }

    public void Dispose()
    {
        _path = null;
        _midiTimer.Stop();
        if (_midiOpen)
        {
            _ = mciSendString($"close {_alias}", null, 0, IntPtr.Zero);
            _midiOpen = false;
        }
        _player?.Dispose();
        _player = null;
    }

    private static void SendMidi(string command, StringBuilder? output = null)
    {
        int error = mciSendString(command, output, output?.Capacity ?? 0, IntPtr.Zero);
        if (error != 0) throw new IOException($"MIDI playback failed ({error}).");
    }

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    private static extern int mciSendString(string command, StringBuilder? output, int length, IntPtr callback);
}
