using MeltySynth;
using Microsoft.Win32;
using System.Diagnostics;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Devices.Enumeration;
using Windows.Devices.Midi;

namespace IWA;

internal sealed record WindowsMidiDestination(string? Id, string Label)
{
    public override string ToString() => Label;
    internal static WindowsMidiDestination Internal { get; } = new(null, "アプリ内音源");
}

internal static class WindowsMidiOutput
{
    // These are Microsoft's markers for service-mode routing of the MIDI 1.0 API.
    // Read only: installing or changing the mode is always a user decision.
    internal static bool IsServiceMode
    {
        get
        {
            if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 26200)) return false;
            try
            {
                using var drivers = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Drivers32");
                return drivers?.GetValue("MidisrvTransferComplete") is 1 &&
                    string.Equals(drivers.GetValue("midi1") as string, "wdmaud2.drv", StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception error) when (error is not OutOfMemoryException) { return false; }
        }
    }

    private static bool IsServicePort(DeviceInformation device) =>
        // The old in-box software wavetable remains on wdmaud.drv in service mode.
        !device.Name.Contains("Microsoft GS Wavetable", StringComparison.OrdinalIgnoreCase);

    internal static async Task<WindowsMidiDestination[]> ListAsync()
    {
        if (!IsServiceMode) return [];
        var devices = await DeviceInformation.FindAllAsync(MidiOutPort.GetDeviceSelector());
        return devices.Where(IsServicePort)
            .GroupBy(device => device.Name, StringComparer.CurrentCultureIgnoreCase)
            .SelectMany(group => group.Select((device, index) => new WindowsMidiDestination(device.Id,
                group.Count() == 1 ? device.Name : $"{device.Name}（{index + 1}）")))
            .OrderBy(destination => destination.Label, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    internal static async Task PlayAsync(string id, string path, int loops, Func<double> volume, CancellationToken cancellation)
    {
        if (!IsServiceMode) throw new InvalidOperationException("Windows MIDI Services is not active.");
        var destinations = await ListAsync().WaitAsync(cancellation);
        if (!destinations.Any(destination => destination.Id == id))
            throw new InvalidOperationException("The selected Windows MIDI output is unavailable.");
        cancellation.ThrowIfCancellationRequested();
        using var midiStream = File.OpenRead(path);
        var midi = MidiPlayback.ReadMidi(midiStream);
        var port = await MidiOutPort.FromIdAsync(id).AsTask(cancellation);
        if (port is null) throw new InvalidOperationException("The selected Windows MIDI output could not be opened.");
        using var lifetime = new PortLifetime(port);
        cancellation.ThrowIfCancellationRequested();
        await PlaySequenceAsync(midi, loops, volume, (status, first, second) =>
        {
            byte[] message = (status & 0xF0) is 0xC0 or 0xD0
                ? [(byte)status, (byte)first] : [(byte)status, (byte)first, (byte)second];
            port.SendBuffer(message.AsBuffer());
        }, cancellation);
    }

    internal static async Task PlaySequenceAsync(MidiFile midi, int loops, Func<double> volume,
        Action<int, int, int> send, CancellationToken cancellation)
    {
        if (midi.Length <= TimeSpan.Zero) return;
        var sequence = new MidiFileSequencer(new Synthesizer(MidiSoundFont.Default.ResolvedBank, MidiSoundFont.SampleRate));
        var output = new MidiChannelOutput(send);
        sequence.OnSendMessage = (_, channel, command, first, second) => output.Send(channel, command, first, second);
        float[] left = new float[512], right = new float[512];
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(4));
        try
        {
            for (int play = 0; loops == 0 || play < loops; play++)
            {
                sequence.Play(midi, false);
                long clock = Stopwatch.GetTimestamp();
                long rendered = 0;
                do
                {
                    cancellation.ThrowIfCancellationRequested();
                    output.SetVolume(volume());
                    // Use elapsed time, not timer ticks, so scheduler jitter does not accumulate tempo drift.
                    long target = (long)(Stopwatch.GetElapsedTime(clock).TotalSeconds * MidiSoundFont.SampleRate) + 128;
                    while (rendered < target && !sequence.EndOfSequence)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        int count = (int)Math.Min(left.Length, target - rendered);
                        sequence.Render(left.AsSpan(0, count), right.AsSpan(0, count));
                        rendered += count;
                    }
                } while (!sequence.EndOfSequence && await timer.WaitForNextTickAsync(cancellation));
                output.Silence();
            }
        }
        finally { output.Silence(); }
    }

    private sealed class PortLifetime(IMidiOutPort port) : IDisposable
    {
        public void Dispose() => (port as IDisposable)?.Dispose();
    }
}

// MIDI channel volume is not a Windows audio-session volume; retain each file's
// CC7 and scale it for the optional physical/virtual destination.
internal sealed class MidiChannelOutput(Action<int, int, int> send)
{
    private readonly bool[] _used = new bool[16];
    private readonly int[] _channelVolume = Enumerable.Repeat(100, 16).ToArray();
    private double _volume = 1;

    internal void SetVolume(double volume)
    {
        if (_volume == volume) return;
        _volume = volume;
        for (int channel = 0; channel < _used.Length; channel++)
        {
            if (!_used[channel]) continue;
            SendVolume(channel);
            if (volume == 0) ReleaseNotes(channel);
        }
    }

    internal void Send(int channel, int command, int first, int second)
    {
        // Never forward SysEx or other system commands from a scenario to external gear.
        if (channel is < 0 or > 15 || command is < 0x80 or > 0xE0) return;
        if (_volume == 0 && command == 0x90 && second > 0) return;
        if (!_used[channel])
        {
            _used[channel] = true;
            SendVolume(channel);
        }
        if (command == 0xB0 && first == 7)
        {
            _channelVolume[channel] = second;
            SendVolume(channel);
        }
        else
        {
            send(command | channel, first, second);
            if (command == 0xB0 && first == 121) SendVolume(channel);
        }
    }

    private void SendVolume(int channel) =>
        send(0xB0 | channel, 7, (int)Math.Round(_channelVolume[channel] * _volume));

    internal void Silence()
    {
        for (int channel = 0; channel < _used.Length; channel++)
        {
            if (!_used[channel]) continue;
            _used[channel] = false;
            _channelVolume[channel] = 100;
            try
            {
                ReleaseNotes(channel);
            }
            catch (Exception error) when (error is not OutOfMemoryException) { /* unplugged */ }
        }
    }

    private void ReleaseNotes(int channel)
    {
        send(0xB0 | channel, 64, 0);  // sustain off
        send(0xB0 | channel, 123, 0); // all notes off
        send(0xB0 | channel, 120, 0); // all sound off
    }
}
